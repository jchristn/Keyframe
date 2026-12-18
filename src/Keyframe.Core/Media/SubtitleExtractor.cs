namespace Keyframe.Core.Media
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Threading.Tasks;
    using Keyframe.Core.Enums;
    using Keyframe.Core.Exceptions;
    using Keyframe.Core.Responses;

    /// <summary>
    /// Reads embedded text subtitle tracks as timed segments with ffmpeg.
    /// Thread safety: safe for concurrent use.
    /// </summary>
    public class SubtitleExtractor
    {
        #region Public-Members

        /// <summary>
        /// Maximum segments kept per track. Default 50000. Minimum 1, maximum 1000000.
        /// </summary>
        public int MaxSegments
        {
            get
            {
                return _MaxSegments;
            }
            set
            {
                _MaxSegments = Math.Clamp(value, 1, 1000000);
            }
        }

        #endregion

        #region Private-Members

        private static readonly HashSet<string> _TextCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "subrip", "srt", "ass", "ssa", "mov_text", "webvtt", "text", "microdvd", "subviewer", "subviewer1", "sami", "realtext",
            "stl", "jacosub", "mpl2", "pjs", "vplayer", "eia_608", "hdmv_text_subtitle"
        };

        private static readonly HashSet<string> _ImageCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "hdmv_pgs_subtitle", "dvd_subtitle", "dvb_subtitle", "xsub"
        };

        private static readonly Regex _Cue = new Regex(
            "^\\s*(\\d+):(\\d{2}):(\\d{2})[,.](\\d{3})\\s*-->\\s*(\\d+):(\\d{2}):(\\d{2})[,.](\\d{3})",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex _Markup = new Regex("</?[A-Za-z][^<>]{0,200}>|\\{\\\\[^{}]{0,200}\\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex _Spaces = new Regex("[ \\t]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Dictionary<string, string> _BibliographicCodes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "alb", "sq" }, { "arm", "hy" }, { "baq", "eu" }, { "bur", "my" }, { "chi", "zh" }, { "cze", "cs" }, { "dut", "nl" },
            { "fre", "fr" }, { "geo", "ka" }, { "ger", "de" }, { "gre", "el" }, { "ice", "is" }, { "mac", "mk" }, { "may", "ms" },
            { "per", "fa" }, { "rum", "ro" }, { "slo", "sk" }, { "wel", "cy" }
        };

        private static readonly Lazy<Dictionary<string, string>> _IsoCodes = new Lazy<Dictionary<string, string>>(BuildIsoCodes);
        private readonly FfmpegRunner _Runner;
        private int _MaxSegments = 50000;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate the extractor.
        /// </summary>
        /// <param name="runner">ffmpeg runner.</param>
        /// <exception cref="ArgumentNullException">Thrown when runner is null.</exception>
        public SubtitleExtractor(FfmpegRunner runner)
        {
            ArgumentNullException.ThrowIfNull(runner);
            _Runner = runner;
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Whether a subtitle codec stores text that can be extracted.
        /// </summary>
        /// <param name="codec">ffmpeg codec name.</param>
        /// <returns>True for text codecs.</returns>
        public static bool IsTextCodec(string? codec)
        {
            return codec != null && _TextCodecs.Contains(codec);
        }

        /// <summary>
        /// Extract every track. Tracks that cannot be read are returned with a reason instead of throwing.
        /// </summary>
        /// <param name="path">Media path.</param>
        /// <param name="tracks">Tracks from the prober.</param>
        /// <param name="workspace">Workspace for temporary files.</param>
        /// <param name="maxParallel">Maximum concurrent ffmpeg processes.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>One result per track, in track order.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
        /// <exception cref="OperationCanceledException">Thrown when canceled.</exception>
        public async Task<List<SubtitleTrackResult>> ExtractAllAsync(string path, List<SubtitleTrackInfo> tracks, MediaWorkspace workspace, int maxParallel, CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(tracks);
            using (SemaphoreSlim gate = new SemaphoreSlim(Math.Max(1, maxParallel)))
            {
                List<Task<SubtitleTrackResult>> tasks = tracks.Select(track => Task.Run(async () =>
                {
                    await gate.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        return await ExtractAsync(path, track, workspace, token).ConfigureAwait(false);
                    }
                    finally
                    {
                        gate.Release();
                    }
                }, token)).ToList();

                SubtitleTrackResult[] results = await Task.WhenAll(tasks).ConfigureAwait(false);
                return results.ToList();
            }
        }

        /// <summary>
        /// Extract one track.
        /// </summary>
        /// <param name="path">Media path.</param>
        /// <param name="track">Track from the prober.</param>
        /// <param name="workspace">Workspace for temporary files.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Result. Extracted is false, with a reason, when the track is not text or cannot be read.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
        /// <exception cref="OperationCanceledException">Thrown when canceled.</exception>
        public async Task<SubtitleTrackResult> ExtractAsync(string path, SubtitleTrackInfo track, MediaWorkspace workspace, CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(path)) throw new ArgumentNullException(nameof(path));
            ArgumentNullException.ThrowIfNull(track);
            ArgumentNullException.ThrowIfNull(workspace);

            SubtitleTrackResult result = new SubtitleTrackResult { Track = track };
            if (!track.TextBased)
            {
                result.Reason = track.Codec != null && _ImageCodecs.Contains(track.Codec) ? SubtitleSkipReasonEnum.ImageBased : SubtitleSkipReasonEnum.UnsupportedCodec;
                return result;
            }

            string output = workspace.PathFor("subtitle_" + track.Index.ToString(CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N") + ".srt");
            try
            {
                await _Runner.RunFfmpegCheckedAsync(
                    "subtitle_extract",
                    new[]
                    {
                        "-y", "-hide_banner", "-nostats", "-loglevel", "error", "-i", path,
                        "-map", "0:" + track.StreamIndex.ToString(CultureInfo.InvariantCulture),
                        "-c:s", "subrip", "-f", "srt", output
                    },
                    token).ConfigureAwait(false);
                string text = await File.ReadAllTextAsync(output, Encoding.UTF8, token).ConfigureAwait(false);
                result.Segments = ParseSrt(text, _MaxSegments);
                result.Extracted = true;
            }
            catch (MediaProcessingException)
            {
                result.Reason = SubtitleSkipReasonEnum.ExtractionFailed;
            }
            catch (IOException)
            {
                result.Reason = SubtitleSkipReasonEnum.ExtractionFailed;
            }

            return result;
        }

        /// <summary>
        /// Parse SubRip text into segments. Markup is removed and cues without text are dropped.
        /// </summary>
        /// <param name="text">SubRip text.</param>
        /// <param name="maxSegments">Maximum segments returned.</param>
        /// <returns>Segments in time order.</returns>
        public static List<TranscriptSegmentResult> ParseSrt(string? text, int maxSegments = 50000)
        {
            List<TranscriptSegmentResult> segments = new List<TranscriptSegmentResult>();
            if (String.IsNullOrWhiteSpace(text)) return segments;

            string[] lines = text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            TranscriptSegmentResult? current = null;
            List<string> body = new List<string>();

            for (int i = 0; i < lines.Length; i++)
            {
                Match match = _Cue.Match(lines[i]);
                if (!match.Success)
                {
                    body.Add(lines[i]);
                    continue;
                }

                // The line before a timing line is the next cue's number, not text of this cue.
                if (body.Count > 0 && Int32.TryParse(body[body.Count - 1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int _)) body.RemoveAt(body.Count - 1);
                Flush(segments, current, body, maxSegments);
                long start = ToMs(match, 1);
                long end = ToMs(match, 5);
                current = new TranscriptSegmentResult { StartMs = start, EndMs = Math.Max(start, end) };
                body.Clear();
            }

            Flush(segments, current, body, maxSegments);
            return segments.OrderBy(s => s.StartMs).ToList();
        }

        /// <summary>
        /// Tracks suitable as a transcript, best first: text based, not forced, and in the requested language when one is
        /// given. Commentary tracks come last and the default track comes first.
        /// </summary>
        /// <param name="tracks">Tracks from the prober.</param>
        /// <param name="language">Requested language such as "en" or "pt-BR", or null.</param>
        /// <returns>Suitable tracks. Empty when there are none.</returns>
        /// <exception cref="ArgumentNullException">Thrown when tracks is null.</exception>
        public static List<SubtitleTrackInfo> RankForTranscript(List<SubtitleTrackInfo> tracks, string? language)
        {
            ArgumentNullException.ThrowIfNull(tracks);
            string? wanted = NormalizeLanguage(language);
            return tracks
                .Where(t => t.TextBased && !t.Forced && (wanted == null || NormalizeLanguage(t.Language) == wanted))
                .OrderBy(t => t.Title != null && t.Title.Contains("comment", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenBy(t => t.Default ? 0 : 1)
                .ThenBy(t => t.Index)
                .ToList();
        }

        /// <summary>
        /// Reduce a language tag to a two-letter code when one exists, so "eng", "en", and "en-US" compare equal.
        /// </summary>
        /// <param name="language">Language tag.</param>
        /// <returns>Lowercase code, or null when the tag is empty or "und".</returns>
        public static string? NormalizeLanguage(string? language)
        {
            if (String.IsNullOrWhiteSpace(language)) return null;
            string primary = language.Trim().Split('-', '_')[0].ToLowerInvariant();
            if (primary.Length < 1 || primary == "und") return null;
            if (_BibliographicCodes.TryGetValue(primary, out string? mapped)) return mapped;
            return _IsoCodes.Value.TryGetValue(primary, out string? code) ? code : primary;
        }

        #endregion

        #region Private-Methods

        private static void Flush(List<TranscriptSegmentResult> segments, TranscriptSegmentResult? segment, List<string> body, int maxSegments)
        {
            if (segment == null || segments.Count >= maxSegments) return;
            IEnumerable<string> cleaned = body
                .Select(l => _Spaces.Replace(_Markup.Replace(l, String.Empty).Replace("\\h", " "), " ").Trim())
                .Where(l => l.Length > 0);
            segment.Text = String.Join("\n", cleaned);
            if (segment.Text.Length > 0) segments.Add(segment);
        }

        private static long ToMs(Match match, int group)
        {
            long hours = Int64.Parse(match.Groups[group].Value.Length > 6 ? "0" : match.Groups[group].Value, CultureInfo.InvariantCulture);
            long minutes = Int64.Parse(match.Groups[group + 1].Value, CultureInfo.InvariantCulture);
            long seconds = Int64.Parse(match.Groups[group + 2].Value, CultureInfo.InvariantCulture);
            long millis = Int64.Parse(match.Groups[group + 3].Value, CultureInfo.InvariantCulture);
            return ((hours * 60 + minutes) * 60 + seconds) * 1000 + millis;
        }

        private static Dictionary<string, string> BuildIsoCodes()
        {
            Dictionary<string, string> codes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (CultureInfo culture in CultureInfo.GetCultures(CultureTypes.NeutralCultures))
            {
                string two = culture.TwoLetterISOLanguageName;
                string three = culture.ThreeLetterISOLanguageName;
                if (two.Length == 2 && three.Length == 3 && !codes.ContainsKey(three)) codes[three] = two;
            }

            return codes;
        }

        #endregion
    }
}
