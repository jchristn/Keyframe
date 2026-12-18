namespace Keyframe.Core.Media
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Keyframe.Core.Exceptions;
    using Keyframe.Core.Helpers;
    using Keyframe.Core.Requests;
    using Keyframe.Core.Responses;
    using Keyframe.Core.Settings;

    /// <summary>
    /// Recognizes text in images and in frames sampled from video.
    /// Thread safety: safe for concurrent use.
    /// </summary>
    public class TextRecognizer
    {
        #region Public-Members

        /// <summary>
        /// Images whose longest edge is below this many pixels are doubled in size before recognition, because Tesseract
        /// misses small text. Default 1200. Minimum 0 (never), maximum 4096.
        /// </summary>
        public int UpscaleBelow
        {
            get
            {
                return _UpscaleBelow;
            }
            set
            {
                _UpscaleBelow = Math.Clamp(value, 0, 4096);
            }
        }

        #endregion

        #region Private-Members

        private readonly FfmpegRunner _Ffmpeg;
        private readonly TesseractRunner _Tesseract;
        private int _UpscaleBelow = 1200;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="ffmpeg">ffmpeg runner.</param>
        /// <param name="tesseract">Tesseract runner.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public TextRecognizer(FfmpegRunner ffmpeg, TesseractRunner tesseract)
        {
            ArgumentNullException.ThrowIfNull(ffmpeg);
            ArgumentNullException.ThrowIfNull(tesseract);
            _Ffmpeg = ffmpeg;
            _Tesseract = tesseract;
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Recognize text in an image.
        /// </summary>
        /// <param name="path">Image path (original bytes).</param>
        /// <param name="width">Stored width in pixels.</param>
        /// <param name="height">Stored height in pixels.</param>
        /// <param name="orientation">EXIF orientation to apply, or null to leave rotation to ffmpeg.</param>
        /// <param name="spec">OCR options.</param>
        /// <param name="workspace">Workspace for temporary files.</param>
        /// <param name="settings">Media settings.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Result with boxes in pixels of the upright image.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
        /// <exception cref="MediaProcessingException">Thrown when ffmpeg or tesseract fails, or a language is not installed.</exception>
        /// <exception cref="OperationCanceledException">Thrown when canceled.</exception>
        public async Task<OcrResult> RecognizeImageAsync(string path, int width, int height, int? orientation, OcrSpec spec, MediaWorkspace workspace, MediaSettings settings, CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(path)) throw new ArgumentNullException(nameof(path));
            ArgumentNullException.ThrowIfNull(spec);
            ArgumentNullException.ThrowIfNull(workspace);
            ArgumentNullException.ThrowIfNull(settings);

            List<string> languages = await ResolveLanguagesAsync(spec, settings, token).ConfigureAwait(false);
            string prepared = workspace.PathFor("ocr.jpg");
            List<string> args = new List<string> { "-y", "-hide_banner", "-nostats", "-loglevel", "error" };
            if (orientation.HasValue) args.Add("-noautorotate");
            args.AddRange(new[] { "-i", path, "-frames:v", "1", "-vf", ImageNormalizer.OrientationFilter(orientation) + ScaleFilter(settings.OcrMaxEdge, Math.Max(width, height)) });
            args.AddRange(_OutputArguments);
            args.Add(prepared);
            await _Ffmpeg.RunFfmpegCheckedAsync("ocr_prepare", args, token).ConfigureAwait(false);

            NormalizedImage image = await ImageNormalizer.ReadAsync(prepared, null, token).ConfigureAwait(false);
            List<OcrLine> lines = await _Tesseract.RecognizeAsync(prepared, languages, spec.MinConfidence, settings.OcrTimeoutMs, token).ConfigureAwait(false);

            // Boxes are reported against the upright original, whatever size was recognized.
            bool swapped = (image.Width > image.Height) != (width > height) && image.Width != image.Height;
            int uprightWidth = width < 1 ? image.Width : swapped ? height : width;
            int uprightHeight = height < 1 ? image.Height : swapped ? width : height;
            Rescale(lines, image.Width, image.Height, uprightWidth, uprightHeight);

            return new OcrResult
            {
                Engine = await _Tesseract.GetVersionAsync(token).ConfigureAwait(false),
                Languages = languages,
                Width = uprightWidth,
                Height = uprightHeight,
                Text = JoinText(lines),
                Confidence = MeanConfidence(lines),
                Lines = lines
            };
        }

        /// <summary>
        /// Recognize on-screen text in a video by sampling frames on an interval, and merge consecutive frames that show
        /// the same text.
        /// </summary>
        /// <param name="path">Video path.</param>
        /// <param name="durationMs">Video duration in milliseconds.</param>
        /// <param name="longestEdge">Longest edge of the video in pixels, or 0 when unknown.</param>
        /// <param name="spec">OCR options.</param>
        /// <param name="workspace">Workspace for temporary files.</param>
        /// <param name="settings">Media settings.</param>
        /// <param name="progress">Optional callback with completed and total frames.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
        /// <exception cref="MediaProcessingException">Thrown when ffmpeg or tesseract fails, or a language is not installed.</exception>
        /// <exception cref="OperationCanceledException">Thrown when canceled.</exception>
        public async Task<VideoOcrResult> RecognizeVideoAsync(string path, long durationMs, int longestEdge, OcrSpec spec, MediaWorkspace workspace, MediaSettings settings, Action<int, int>? progress = null, CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(path)) throw new ArgumentNullException(nameof(path));
            ArgumentNullException.ThrowIfNull(spec);
            ArgumentNullException.ThrowIfNull(workspace);
            ArgumentNullException.ThrowIfNull(settings);

            List<string> languages = await ResolveLanguagesAsync(spec, settings, token).ConfigureAwait(false);
            long interval = EffectiveIntervalMs(durationMs, spec);
            string directory = workspace.CreateSubdirectory("ocr");

            // fps with round=up repeats the frame on screen at each tick, so sparse and variable-rate video is sampled by
            // what a viewer sees at that moment, and output frame n is the picture at n * interval.
            string filter = "fps=fps=1000/" + interval.ToString(CultureInfo.InvariantCulture) + ":start_time=0:round=up," + ScaleFilter(settings.OcrMaxEdge, longestEdge);
            List<string> args = new List<string>
            {
                "-y", "-hide_banner", "-nostats", "-loglevel", "error", "-i", path, "-an", "-sn", "-dn",
                "-vf", filter, "-frames:v", spec.MaxFrames.ToString(CultureInfo.InvariantCulture)
            };
            args.AddRange(_OutputArguments);
            args.Add(Path.Combine(directory, "ocr_%06d.jpg"));
            await _Ffmpeg.RunFfmpegCheckedAsync("ocr_sample", args, token).ConfigureAwait(false);

            List<string> files = Directory.GetFiles(directory, "ocr_*.jpg").OrderBy(f => f, StringComparer.Ordinal).ToList();
            List<OcrLine>[] frames = new List<OcrLine>[files.Count];
            string[] hashes = new string[files.Count];
            for (int i = 0; i < files.Count; i++) hashes[i] = await HashHelper.Sha256HexFileAsync(files[i], token).ConfigureAwait(false);

            // A frame identical to the one before it has the same text; recognize each run of identical frames once.
            List<int> distinct = Enumerable.Range(0, files.Count).Where(i => i == 0 || hashes[i] != hashes[i - 1]).ToList();
            int completed = 0;
            using (SemaphoreSlim gate = new SemaphoreSlim(Math.Max(1, settings.MaxParallelOcr)))
            using (CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                List<Task> tasks = distinct.Select(index => Task.Run(async () =>
                {
                    await gate.WaitAsync(stop.Token).ConfigureAwait(false);
                    try
                    {
                        frames[index] = await _Tesseract.RecognizeAsync(files[index], languages, spec.MinConfidence, settings.OcrTimeoutMs, stop.Token).ConfigureAwait(false);
                        int done = Interlocked.Increment(ref completed);
                        progress?.Invoke(done, distinct.Count);
                    }
                    catch (MediaProcessingException)
                    {
                        // One failure fails the function, so do not spend time on the remaining frames.
                        stop.Cancel();
                        throw;
                    }
                    finally
                    {
                        gate.Release();
                    }
                }, stop.Token)).ToList();

                try
                {
                    await Task.WhenAll(tasks).ConfigureAwait(false);
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    Exception? failure = tasks.Where(t => t.IsFaulted).Select(t => t.Exception!.InnerException).FirstOrDefault(e => e is MediaProcessingException);
                    if (failure != null) throw new MediaProcessingException(failure.Message, failure);
                    throw;
                }
            }

            for (int i = 1; i < frames.Length; i++)
            {
                if (frames[i] == null) frames[i] = frames[i - 1];
            }

            VideoOcrResult result = new VideoOcrResult
            {
                Engine = await _Tesseract.GetVersionAsync(token).ConfigureAwait(false),
                Languages = languages,
                FramesSampled = files.Count,
                SampleIntervalMs = interval
            };

            if (files.Count > 0)
            {
                NormalizedImage first = await ImageNormalizer.ReadAsync(files[0], 0, token).ConfigureAwait(false);
                int edge = Math.Max(first.Width, first.Height);
                double factor = longestEdge > 0 && edge > 0 ? (double)longestEdge / edge : 1.0;
                result.Width = (int)Math.Round(first.Width * factor);
                result.Height = (int)Math.Round(first.Height * factor);
                foreach (List<OcrLine> lines in frames.Distinct()) Rescale(lines, first.Width, first.Height, result.Width, result.Height);
            }

            result.Entries = Collapse(frames, interval, durationMs);
            return result;
        }

        /// <summary>
        /// Interval between samples after applying the frame cap.
        /// </summary>
        /// <param name="durationMs">Video duration in milliseconds.</param>
        /// <param name="spec">OCR options.</param>
        /// <returns>Interval in milliseconds, never below SampleIntervalMs.</returns>
        /// <exception cref="ArgumentNullException">Thrown when spec is null.</exception>
        public static long EffectiveIntervalMs(long durationMs, OcrSpec spec)
        {
            ArgumentNullException.ThrowIfNull(spec);
            long needed = (Math.Max(1L, durationMs) + spec.MaxFrames - 1) / spec.MaxFrames;
            return Math.Max(spec.SampleIntervalMs, needed);
        }

        /// <summary>
        /// Merge consecutive frames that show the same text. Frames without text end an entry.
        /// </summary>
        /// <param name="frames">Lines per sampled frame, in time order.</param>
        /// <param name="intervalMs">Milliseconds between samples.</param>
        /// <param name="durationMs">Video duration in milliseconds.</param>
        /// <returns>Entries in time order.</returns>
        /// <exception cref="ArgumentNullException">Thrown when frames is null.</exception>
        public static List<VideoOcrEntry> Collapse(IReadOnlyList<List<OcrLine>> frames, long intervalMs, long durationMs)
        {
            ArgumentNullException.ThrowIfNull(frames);
            List<VideoOcrEntry> entries = new List<VideoOcrEntry>();
            VideoOcrEntry? current = null;

            for (int i = 0; i < frames.Count; i++)
            {
                long start = Math.Min(i * intervalMs, durationMs);
                long end = Math.Min(start + intervalMs, durationMs);
                List<OcrLine> lines = frames[i];
                if (lines.Count < 1)
                {
                    current = null;
                    continue;
                }

                string text = JoinText(lines);
                double? confidence = MeanConfidence(lines);
                if (current != null && SameText(current.Text, text))
                {
                    current.EndMs = end;
                    if (confidence > current.Confidence)
                    {
                        current.Text = text;
                        current.Lines = lines;
                        current.Confidence = confidence;
                    }

                    continue;
                }

                current = new VideoOcrEntry { StartMs = start, EndMs = end, Text = text, Confidence = confidence, Lines = lines };
                entries.Add(current);
            }

            return entries;
        }

        /// <summary>
        /// Whether two recognized texts are the same apart from case, spacing, and recognition noise. Noise means a one
        /// character difference in a word of four or more letters, in at most one word in ten. Numbers must match exactly.
        /// </summary>
        /// <param name="a">First text.</param>
        /// <param name="b">Second text.</param>
        /// <returns>True when they count as the same text.</returns>
        public static bool SameText(string a, string b)
        {
            string[] left = Words(a);
            string[] right = Words(b);
            if (left.Length != right.Length) return false;

            int noisy = 0;
            for (int i = 0; i < left.Length; i++)
            {
                if (left[i] == right[i]) continue;
                if (left[i].Length < 4 || right[i].Length < 4 || left[i].Any(Char.IsDigit) || right[i].Any(Char.IsDigit) || !WithinOneEdit(left[i], right[i])) return false;
                noisy++;
            }

            return noisy <= left.Length / 10;
        }

        /// <summary>
        /// Render recognized text for a prompt: each entry that overlaps a time window, with its time range.
        /// </summary>
        /// <param name="ocr">Video result.</param>
        /// <param name="startMs">Window start in milliseconds.</param>
        /// <param name="endMs">Window end in milliseconds.</param>
        /// <param name="formatTime">Formats a time in milliseconds.</param>
        /// <returns>Text, or null when nothing overlaps.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
        public static string? Render(VideoOcrResult ocr, long startMs, long endMs, Func<long, string> formatTime)
        {
            ArgumentNullException.ThrowIfNull(ocr);
            ArgumentNullException.ThrowIfNull(formatTime);
            StringBuilder sb = new StringBuilder();
            foreach (VideoOcrEntry entry in ocr.Entries.Where(e => e.EndMs > startMs && e.StartMs < endMs))
            {
                sb.Append('[').Append(formatTime(entry.StartMs)).Append(" to ").Append(formatTime(entry.EndMs)).Append("] ")
                  .Append(entry.Text.Replace("\n", " / ")).Append('\n');
            }

            return sb.Length > 0 ? sb.ToString().TrimEnd() : null;
        }

        #endregion

        #region Private-Methods

        private static readonly string[] _OutputArguments = new[] { "-map_metadata", "-1", "-q:v", "2", "-f", "image2", "-c:v", "mjpeg" };

        private async Task<List<string>> ResolveLanguagesAsync(OcrSpec spec, MediaSettings settings, CancellationToken token)
        {
            List<string> languages = spec.Languages.Count > 0
                ? spec.Languages.Select(l => l.Trim()).Distinct(StringComparer.Ordinal).ToList()
                : settings.OcrLanguage.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

            List<string> installed = await _Tesseract.GetLanguagesAsync(token).ConfigureAwait(false);
            List<string> missing = languages.Where(l => !installed.Contains(l, StringComparer.Ordinal)).ToList();
            if (missing.Count > 0)
                throw new MediaProcessingException("OCR language not installed: " + String.Join(", ", missing) + ". Installed: " + String.Join(", ", installed) + ".");
            return languages;
        }

        private string ScaleFilter(int maxEdge, int longestEdge)
        {
            string edge = Math.Clamp(maxEdge, 256, 16384).ToString(CultureInfo.InvariantCulture);
            string factor = longestEdge > 0 && longestEdge < _UpscaleBelow ? "2" : "1";
            return "scale='min(iw*" + factor + "," + edge + ")':'min(ih*" + factor + "," + edge + ")':force_original_aspect_ratio=decrease:flags=lanczos,format=yuvj420p,sidedata=mode=delete";
        }

        private static void Rescale(List<OcrLine> lines, int fromWidth, int fromHeight, int toWidth, int toHeight)
        {
            if (fromWidth < 1 || fromHeight < 1 || (fromWidth == toWidth && fromHeight == toHeight)) return;
            double x = (double)toWidth / fromWidth;
            double y = (double)toHeight / fromHeight;
            foreach (OcrLine line in lines)
            {
                line.Box = new OcrBox
                {
                    X = (int)Math.Round(line.Box.X * x),
                    Y = (int)Math.Round(line.Box.Y * y),
                    Width = (int)Math.Round(line.Box.Width * x),
                    Height = (int)Math.Round(line.Box.Height * y)
                };
            }
        }

        private static string JoinText(List<OcrLine> lines)
        {
            return String.Join("\n", lines.Select(l => l.Text));
        }

        private static double? MeanConfidence(List<OcrLine> lines)
        {
            return lines.Count > 0 ? Math.Round(lines.Average(l => l.Confidence), 1) : null;
        }

        private static string[] Words(string text)
        {
            return (text ?? String.Empty).ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        }

        private static bool WithinOneEdit(string a, string b)
        {
            if (Math.Abs(a.Length - b.Length) > 1) return false;
            int prefix = 0;
            while (prefix < a.Length && prefix < b.Length && a[prefix] == b[prefix]) prefix++;
            int suffix = 0;
            while (suffix < a.Length - prefix && suffix < b.Length - prefix && a[a.Length - 1 - suffix] == b[b.Length - 1 - suffix]) suffix++;
            return a.Length - prefix - suffix <= 1 && b.Length - prefix - suffix <= 1;
        }

        #endregion
    }
}
