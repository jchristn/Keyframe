namespace Keyframe.Core.Media
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Keyframe.Core.Exceptions;
    using Keyframe.Core.Helpers;

    /// <summary>
    /// Re-encodes images (or single video frames) as size-capped JPEG for models and thumbnails.
    /// Thread safety: safe for concurrent use.
    /// </summary>
    public class ImageNormalizer
    {
        #region Private-Members

        private readonly FfmpegRunner _Runner;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate the normalizer.
        /// </summary>
        /// <param name="runner">ffmpeg runner.</param>
        /// <exception cref="ArgumentNullException">Thrown when runner is null.</exception>
        public ImageNormalizer(FfmpegRunner runner)
        {
            ArgumentNullException.ThrowIfNull(runner);
            _Runner = runner;
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Encode the first frame of an image file as JPEG with the longest edge capped.
        /// </summary>
        /// <param name="inputPath">Input image path.</param>
        /// <param name="outputPath">Output JPEG path.</param>
        /// <param name="maxEdge">Longest edge in pixels. Smaller images are not upscaled.</param>
        /// <param name="quality">ffmpeg JPEG quality scale (1 best, 31 worst).</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Normalized image.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a path is null or empty.</exception>
        /// <exception cref="MediaProcessingException">Thrown when ffmpeg fails.</exception>
        public Task<NormalizedImage> NormalizeAsync(string inputPath, string outputPath, int maxEdge, int quality, CancellationToken token = default)
        {
            return NormalizeAsync(inputPath, outputPath, maxEdge, quality, null, token);
        }

        /// <summary>
        /// Encode the first frame of an image file as JPEG with the longest edge capped, turned upright. Embedded
        /// metadata is not copied to the output.
        /// </summary>
        /// <param name="inputPath">Input image path.</param>
        /// <param name="outputPath">Output JPEG path.</param>
        /// <param name="maxEdge">Longest edge in pixels. Smaller images are not upscaled.</param>
        /// <param name="quality">ffmpeg JPEG quality scale (1 best, 31 worst).</param>
        /// <param name="orientation">EXIF orientation to apply, 1 to 8. Null leaves rotation to ffmpeg, whose support varies by version and format.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Normalized image.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a path is null or empty.</exception>
        /// <exception cref="MediaProcessingException">Thrown when ffmpeg fails.</exception>
        public async Task<NormalizedImage> NormalizeAsync(string inputPath, string outputPath, int maxEdge, int quality, int? orientation, CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(inputPath)) throw new ArgumentNullException(nameof(inputPath));
            if (String.IsNullOrEmpty(outputPath)) throw new ArgumentNullException(nameof(outputPath));

            List<string> args = new List<string> { "-y", "-hide_banner", "-nostats", "-loglevel", "error" };
            if (orientation.HasValue) args.Add("-noautorotate");
            args.Add("-i");
            args.Add(inputPath);
            List<string> encode = EncodeArguments(maxEdge, quality);
            int filter = encode.IndexOf("-vf") + 1;
            encode[filter] = OrientationFilter(orientation) + encode[filter] + ",sidedata=mode=delete";
            args.AddRange(encode);
            args.Add("-map_metadata");
            args.Add("-1");
            args.Add(outputPath);

            await _Runner.RunFfmpegCheckedAsync("normalize", args, token).ConfigureAwait(false);
            return await ReadAsync(outputPath, null, token).ConfigureAwait(false);
        }

        /// <summary>
        /// ffmpeg filters, with a trailing comma, that turn an image with an EXIF orientation upright.
        /// </summary>
        /// <param name="orientation">EXIF orientation, 1 to 8, or null.</param>
        /// <returns>Filter prefix. Empty when nothing has to change.</returns>
        public static string OrientationFilter(int? orientation)
        {
            switch (orientation)
            {
                case 2: return "hflip,";
                case 3: return "hflip,vflip,";
                case 4: return "vflip,";
                case 5: return "transpose=0,";
                case 6: return "transpose=1,";
                case 7: return "transpose=3,";
                case 8: return "transpose=2,";
                default: return String.Empty;
            }
        }

        /// <summary>
        /// Arguments that encode one frame as size-capped JPEG. Shared with frame extraction.
        /// </summary>
        /// <param name="maxEdge">Longest edge in pixels.</param>
        /// <param name="quality">ffmpeg JPEG quality scale.</param>
        /// <returns>Arguments.</returns>
        public static List<string> EncodeArguments(int maxEdge, int quality)
        {
            int edge = Math.Clamp(maxEdge, 16, 16384);
            int q = Math.Clamp(quality, 1, 31);
            string e = edge.ToString(CultureInfo.InvariantCulture);
            return new List<string>
            {
                "-frames:v", "1",
                "-vf", "scale='min(iw," + e + ")':'min(ih," + e + ")':force_original_aspect_ratio=decrease,format=yuvj420p",
                "-q:v", q.ToString(CultureInfo.InvariantCulture),
                "-f", "image2",
                "-c:v", "mjpeg"
            };
        }

        /// <summary>
        /// Read an encoded JPEG into a normalized image.
        /// </summary>
        /// <param name="path">JPEG path.</param>
        /// <param name="timestampMs">Frame timestamp, when the image came from a video.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Normalized image.</returns>
        /// <exception cref="MediaProcessingException">Thrown when the file is missing or empty.</exception>
        public static async Task<NormalizedImage> ReadAsync(string path, long? timestampMs, CancellationToken token = default)
        {
            if (!File.Exists(path)) throw new MediaProcessingException("ffmpeg did not produce '" + System.IO.Path.GetFileName(path) + "'.");
            byte[] data = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
            if (data.Length < 1) throw new MediaProcessingException("ffmpeg produced an empty image '" + System.IO.Path.GetFileName(path) + "'.");

            JpegDimensions.TryRead(data, out int width, out int height);
            return new NormalizedImage
            {
                Path = path,
                Data = data,
                MediaType = "image/jpeg",
                Width = width,
                Height = height,
                Sha256 = HashHelper.Sha256Hex(data),
                TimestampMs = timestampMs
            };
        }

        #endregion
    }
}
