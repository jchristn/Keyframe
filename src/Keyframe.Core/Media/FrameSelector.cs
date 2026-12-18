namespace Keyframe.Core.Media
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Keyframe.Core.Exceptions;

    /// <summary>
    /// Chooses sharp, well-exposed, distinct frames from a time range. Candidates are decoded once at low resolution and
    /// scored with fixed arithmetic, so the same video and options always give the same frames. No model is involved.
    /// Thread safety: safe for concurrent use.
    /// </summary>
    public class FrameSelector
    {
        #region Public-Members

        /// <summary>
        /// Luma standard deviation below which a frame counts as blank (black, white, or one flat color). Default 6.
        /// Minimum 0, maximum 64.
        /// </summary>
        public double BlankContrast
        {
            get
            {
                return _BlankContrast;
            }
            set
            {
                _BlankContrast = Math.Clamp(value, 0.0, 64.0);
            }
        }

        /// <summary>
        /// Mean luma difference, 0 to 255, below which two frames count as nearly identical, unless one area of the picture
        /// changed clearly. Default 3. Minimum 0, maximum 255.
        /// </summary>
        public double DistinctDifference
        {
            get
            {
                return _DistinctDifference;
            }
            set
            {
                _DistinctDifference = Math.Clamp(value, 0.0, 255.0);
            }
        }

        #endregion

        #region Private-Members

        private const int Width = 480;
        private const int Height = 270;
        private const int GridColumns = 16;
        private const int GridRows = 9;
        private const double LocalChange = 25.0;

        private readonly FfmpegRunner _Runner;
        private double _BlankContrast = 6.0;
        private double _DistinctDifference = 3.0;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate the selector.
        /// </summary>
        /// <param name="runner">ffmpeg runner.</param>
        /// <exception cref="ArgumentNullException">Thrown when runner is null.</exception>
        public FrameSelector(FfmpegRunner runner)
        {
            ArgumentNullException.ThrowIfNull(runner);
            _Runner = runner;
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Choose frames for several ranges, in parallel.
        /// </summary>
        /// <param name="path">Video path.</param>
        /// <param name="ranges">Ranges.</param>
        /// <param name="count">Frames wanted per range.</param>
        /// <param name="candidatesPerFrame">Candidates scored per wanted frame.</param>
        /// <param name="maxTimestampMs">Largest timestamp allowed.</param>
        /// <param name="workspace">Workspace for temporary files.</param>
        /// <param name="maxParallel">Maximum concurrent ffmpeg processes.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Ascending timestamps for each range, at least one per range.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
        /// <exception cref="MediaProcessingException">Thrown when ffmpeg fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when canceled.</exception>
        public async Task<List<List<long>>> SelectAsync(
            string path,
            List<SceneBoundary> ranges,
            int count,
            int candidatesPerFrame,
            long maxTimestampMs,
            MediaWorkspace workspace,
            int maxParallel,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(path)) throw new ArgumentNullException(nameof(path));
            ArgumentNullException.ThrowIfNull(ranges);
            ArgumentNullException.ThrowIfNull(workspace);

            string directory = workspace.CreateSubdirectory("candidates");
            using (SemaphoreSlim gate = new SemaphoreSlim(Math.Max(1, maxParallel)))
            {
                List<Task<List<long>>> tasks = ranges.Select((range, index) => Task.Run(async () =>
                {
                    await gate.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        string file = Path.Combine(directory, "range_" + index.ToString(CultureInfo.InvariantCulture) + ".gray");
                        List<FrameScore> scores = await ScoreAsync(path, range, count * candidatesPerFrame, maxTimestampMs, file, token).ConfigureAwait(false);
                        List<long> chosen = Choose(scores, range.StartMs, range.EndMs, count);
                        return chosen.Count > 0 ? chosen : FrameSampler.Evenly(range.StartMs, range.EndMs, 1, maxTimestampMs);
                    }
                    finally
                    {
                        gate.Release();
                    }
                }, token)).ToList();

                List<long>[] results = await Task.WhenAll(tasks).ConfigureAwait(false);
                return results.ToList();
            }
        }

        /// <summary>
        /// Choose frames from scored candidates: the best usable candidate of each equal time slot first, then the best of
        /// the rest, skipping frames that look like one already chosen. Ties go to the earlier frame.
        /// </summary>
        /// <param name="candidates">Candidates.</param>
        /// <param name="startMs">Range start in milliseconds.</param>
        /// <param name="endMs">Range end in milliseconds.</param>
        /// <param name="count">Frames wanted.</param>
        /// <returns>Ascending timestamps. One frame when every candidate is blank; empty only when there are no candidates.</returns>
        /// <exception cref="ArgumentNullException">Thrown when candidates is null.</exception>
        public List<long> Choose(IReadOnlyList<FrameScore> candidates, long startMs, long endMs, int count)
        {
            ArgumentNullException.ThrowIfNull(candidates);
            if (candidates.Count < 1 || count < 1) return new List<long>();

            List<FrameScore> usable = candidates.Where(c => c.Contrast >= _BlankContrast).OrderBy(c => c.TimestampMs).ToList();
            if (usable.Count < 1)
                return new List<long> { candidates.OrderByDescending(c => c.Contrast).ThenBy(c => c.TimestampMs).First().TimestampMs };

            double sharpest = Math.Max(usable.Max(c => c.Sharpness), 1e-9);
            List<FrameScore> ranked = usable.OrderByDescending(c => c.Sharpness / sharpest * Exposure(c.Brightness)).ThenBy(c => c.TimestampMs).ToList();
            double slot = Math.Max(1.0, (double)(endMs - startMs) / count);

            List<FrameScore> order = ranked
                .GroupBy(c => Math.Clamp((int)((c.TimestampMs - startMs) / slot), 0, count - 1))
                .OrderBy(g => g.Key)
                .Select(g => g.First())
                .ToList();
            order.AddRange(ranked.Where(c => !order.Contains(c)).ToList());

            List<FrameScore> chosen = new List<FrameScore>();
            foreach (FrameScore candidate in order)
            {
                if (chosen.Count >= count) break;
                if (chosen.All(c => AreDistinct(c, candidate))) chosen.Add(candidate);
            }

            return chosen.Select(c => c.TimestampMs).Distinct().OrderBy(t => t).ToList();
        }

        /// <summary>
        /// Measure one 8-bit luma frame.
        /// </summary>
        /// <param name="luma">Buffer holding the frame.</param>
        /// <param name="offset">Offset of the first pixel.</param>
        /// <param name="width">Width in pixels. Minimum 16.</param>
        /// <param name="height">Height in pixels. Minimum 9.</param>
        /// <param name="timestampMs">Frame time in milliseconds.</param>
        /// <returns>Measurements.</returns>
        /// <exception cref="ArgumentNullException">Thrown when luma is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the buffer is too small or the frame is too small to measure.</exception>
        public static FrameScore Measure(byte[] luma, int offset, int width, int height, long timestampMs)
        {
            ArgumentNullException.ThrowIfNull(luma);
            if (width < GridColumns || height < GridRows) throw new ArgumentOutOfRangeException(nameof(width), "The frame is too small to measure.");
            if (offset < 0 || (long)offset + (long)width * height > luma.Length) throw new ArgumentOutOfRangeException(nameof(offset), "The buffer does not hold a whole frame.");

            double sum = 0;
            double squares = 0;
            double edgeSum = 0;
            double edgeSquares = 0;
            double[] grid = new double[GridColumns * GridRows];
            int[] cells = new int[grid.Length];

            for (int y = 0; y < height; y++)
            {
                int row = offset + y * width;
                int gridRow = y * GridRows / height * GridColumns;
                for (int x = 0; x < width; x++)
                {
                    int value = luma[row + x];
                    sum += value;
                    squares += value * value;
                    int cell = gridRow + x * GridColumns / width;
                    grid[cell] += value;
                    cells[cell]++;

                    if (x == 0 || y == 0 || x == width - 1 || y == height - 1) continue;
                    int edge = 4 * value - luma[row + x - 1] - luma[row + x + 1] - luma[row + x - width] - luma[row + x + width];
                    edgeSum += edge;
                    edgeSquares += edge * edge;
                }
            }

            double pixels = (double)width * height;
            double inner = (double)(width - 2) * (height - 2);
            double mean = sum / pixels;
            double edgeMean = edgeSum / inner;
            for (int i = 0; i < grid.Length; i++) grid[i] /= cells[i];

            return new FrameScore
            {
                TimestampMs = timestampMs,
                Brightness = mean,
                Contrast = Math.Sqrt(Math.Max(0, squares / pixels - mean * mean)),
                Sharpness = Math.Max(0, edgeSquares / inner - edgeMean * edgeMean),
                Grid = grid
            };
        }

        #endregion

        #region Private-Methods

        private async Task<List<FrameScore>> ScoreAsync(string path, SceneBoundary range, int candidates, long maxTimestampMs, string file, CancellationToken token)
        {
            List<FrameScore> scores = new List<FrameScore>();
            long end = Math.Min(range.EndMs, maxTimestampMs + 1);
            if (end <= range.StartMs) return scores;

            // Candidates sit at the centers of equal bins, which keeps them off the cuts at both ends.
            double seconds = (end - range.StartMs) / 1000.0;
            string step = (seconds / candidates).ToString("0.000000", CultureInfo.InvariantCulture);
            string filter = "select='gt(floor(t/" + step + "-0.5),if(isnan(prev_t),-1,floor(prev_t/" + step + "-0.5)))',scale=" +
                Width.ToString(CultureInfo.InvariantCulture) + ":" + Height.ToString(CultureInfo.InvariantCulture) + ":flags=area,format=gray,showinfo";

            FfmpegResult result = await _Runner.RunFfmpegCheckedAsync(
                "frame_score",
                new[]
                {
                    "-y", "-hide_banner", "-nostats", "-loglevel", "info",
                    "-ss", (range.StartMs / 1000.0).ToString("0.000", CultureInfo.InvariantCulture),
                    "-t", seconds.ToString("0.000", CultureInfo.InvariantCulture),
                    "-i", path, "-an", "-sn", "-dn", "-vf", filter, "-fps_mode", "passthrough", "-f", "rawvideo", file
                },
                token).ConfigureAwait(false);

            if (!File.Exists(file)) return scores;
            List<long> times = SceneDetector.ParseTimes(result.StandardError);
            byte[] data = await File.ReadAllBytesAsync(file, token).ConfigureAwait(false);
            File.Delete(file);

            int frame = Width * Height;
            int count = Math.Min(times.Count, data.Length / frame);
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                long timestamp = Math.Min(range.StartMs + times[i], maxTimestampMs);
                scores.Add(Measure(data, i * frame, Width, Height, timestamp));
            }

            return scores;
        }

        private bool AreDistinct(FrameScore a, FrameScore b)
        {
            double total = 0;
            double largest = 0;
            for (int i = 0; i < a.Grid.Length; i++)
            {
                double difference = Math.Abs(a.Grid[i] - b.Grid[i]);
                total += difference;
                largest = Math.Max(largest, difference);
            }

            return total / Math.Max(1, a.Grid.Length) >= _DistinctDifference || largest >= LocalChange;
        }

        private static double Exposure(double brightness)
        {
            if (brightness < 40.0) return 0.2 + 0.8 * brightness / 40.0;
            if (brightness > 215.0) return 0.2 + 0.8 * (255.0 - brightness) / 40.0;
            return 1.0;
        }

        #endregion
    }
}
