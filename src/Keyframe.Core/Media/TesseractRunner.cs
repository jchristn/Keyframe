namespace Keyframe.Core.Media
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Keyframe.Core.Exceptions;
    using Keyframe.Core.Observability;
    using Keyframe.Core.Responses;

    /// <summary>
    /// Runs the Tesseract OCR engine as a child process with a timeout and cancellation, the way ffmpeg is run.
    /// Thread safety: safe for concurrent use; each call starts its own process, limited to one thread.
    /// </summary>
    public class TesseractRunner
    {
        #region Public-Members

        /// <summary>
        /// Path or command name for tesseract.
        /// </summary>
        public string TesseractPath { get; }

        #endregion

        #region Private-Members

        private const int MaxStandardErrorCharacters = 65536;
        private static readonly Dictionary<string, string> _Environment = new Dictionary<string, string> { { "OMP_THREAD_LIMIT", "1" } };
        private readonly SemaphoreSlim _DiscoveryLock = new SemaphoreSlim(1, 1);
        private string? _Version = null;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate the runner.
        /// </summary>
        /// <param name="tesseractPath">tesseract path or command name.</param>
        /// <exception cref="ArgumentNullException">Thrown when tesseractPath is null or empty.</exception>
        public TesseractRunner(string tesseractPath = "tesseract")
        {
            if (String.IsNullOrWhiteSpace(tesseractPath)) throw new ArgumentNullException(nameof(tesseractPath));
            TesseractPath = tesseractPath;
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Engine name and version, for example "tesseract 5.3.4", or null when tesseract is not available.
        /// </summary>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Version or null.</returns>
        /// <exception cref="OperationCanceledException">Thrown when canceled.</exception>
        public async Task<string?> GetVersionAsync(CancellationToken token = default)
        {
            if (_Version != null) return _Version;
            await _DiscoveryLock.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (_Version != null) return _Version;
                FfmpegResult result = await RunAsync("version", new[] { "--version" }, 30000, token).ConfigureAwait(false);
                if (result.ExitCode != 0) return null;
                string[] lines = (result.StandardOutput + "\n" + result.StandardError).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                _Version = lines.Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("tesseract", StringComparison.OrdinalIgnoreCase));
                return _Version;
            }
            catch (MediaProcessingException)
            {
                return null;
            }
            finally
            {
                _DiscoveryLock.Release();
            }
        }

        /// <summary>
        /// Language codes installed on this server.
        /// </summary>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Language codes.</returns>
        /// <exception cref="MediaProcessingException">Thrown when tesseract cannot be started or fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when canceled.</exception>
        public async Task<List<string>> GetLanguagesAsync(CancellationToken token = default)
        {
            FfmpegResult result = await RunAsync("languages", new[] { "--list-langs" }, 30000, token).ConfigureAwait(false);
            if (result.ExitCode != 0)
                throw new MediaProcessingException("tesseract could not list its languages: " + FfmpegRunner.LastLines(result.StandardError, 3));

            // The first line is a heading; some versions write the list to standard error.
            string text = String.IsNullOrWhiteSpace(result.StandardOutput) ? result.StandardError : result.StandardOutput;
            return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        }

        /// <summary>
        /// Recognize text in an image file.
        /// </summary>
        /// <param name="imagePath">Image path.</param>
        /// <param name="languages">Installed language codes.</param>
        /// <param name="minConfidence">Lowest word confidence kept, 0 to 100.</param>
        /// <param name="timeoutMs">Timeout in milliseconds.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Lines in reading order, with boxes in pixels of the image file.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
        /// <exception cref="MediaProcessingException">Thrown when tesseract cannot be started, fails, or times out.</exception>
        /// <exception cref="OperationCanceledException">Thrown when canceled.</exception>
        public async Task<List<OcrLine>> RecognizeAsync(string imagePath, List<string> languages, double minConfidence, int timeoutMs, CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(imagePath)) throw new ArgumentNullException(nameof(imagePath));
            ArgumentNullException.ThrowIfNull(languages);

            FfmpegResult result = await RunAsync(
                "recognize",
                new[] { imagePath, "stdout", "-l", String.Join("+", languages), "--psm", "3", "-c", "tessedit_create_tsv=1" },
                timeoutMs,
                token).ConfigureAwait(false);
            if (result.ExitCode != 0)
                throw new MediaProcessingException("tesseract failed with exit code " + result.ExitCode + ": " + FfmpegRunner.LastLines(result.StandardError, 3));
            return ParseTsv(result.StandardOutput, minConfidence);
        }

        /// <summary>
        /// Parse Tesseract TSV output into lines.
        /// </summary>
        /// <param name="tsv">TSV text.</param>
        /// <param name="minConfidence">Lowest word confidence kept, 0 to 100.</param>
        /// <returns>Lines in reading order. Rows that cannot be read are skipped.</returns>
        public static List<OcrLine> ParseTsv(string? tsv, double minConfidence)
        {
            List<OcrLine> lines = new List<OcrLine>();
            if (String.IsNullOrEmpty(tsv)) return lines;

            string? currentKey = null;
            OcrLine? line = null;
            int words = 0;

            // Columns: level, page, block, paragraph, line, word, left, top, width, height, confidence, text. Level 5 is a word.
            foreach (string row in tsv.Split('\n'))
            {
                string[] cells = row.TrimEnd('\r').Split('\t');
                if (cells.Length < 12 || cells[0] != "5") continue;
                string text = cells[11].Trim();
                if (text.Length < 1) continue;
                if (!Double.TryParse(cells[10], NumberStyles.Float, CultureInfo.InvariantCulture, out double confidence) || confidence < 0 || confidence < minConfidence) continue;
                if (!Int32.TryParse(cells[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out int left)
                    || !Int32.TryParse(cells[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out int top)
                    || !Int32.TryParse(cells[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out int width)
                    || !Int32.TryParse(cells[9], NumberStyles.Integer, CultureInfo.InvariantCulture, out int height)) continue;

                string key = cells[1] + "/" + cells[2] + "/" + cells[3] + "/" + cells[4];
                if (line == null || key != currentKey)
                {
                    currentKey = key;
                    words = 0;
                    line = new OcrLine { Box = new OcrBox { X = left, Y = top, Width = width, Height = height } };
                    lines.Add(line);
                }

                int right = Math.Max(line.Box.X + line.Box.Width, left + width);
                int bottom = Math.Max(line.Box.Y + line.Box.Height, top + height);
                line.Box.X = Math.Min(line.Box.X, left);
                line.Box.Y = Math.Min(line.Box.Y, top);
                line.Box.Width = right - line.Box.X;
                line.Box.Height = bottom - line.Box.Y;
                line.Text = words == 0 ? text : line.Text + " " + text;
                line.Confidence = (line.Confidence * words + confidence) / (words + 1);
                words++;
            }

            foreach (OcrLine l in lines) l.Confidence = Math.Round(l.Confidence, 1);
            return lines;
        }

        #endregion

        #region Private-Methods

        private Task<FfmpegResult> RunAsync(string operation, string[] arguments, int timeoutMs, CancellationToken token)
        {
            return FfmpegRunner.RunToolAsync(TesseractPath, "tesseract", operation, arguments, _Environment, timeoutMs, MaxStandardErrorCharacters, KeyframeMetrics.RecordOcr, token);
        }

        #endregion
    }
}
