namespace Keyframe.Core.Media
{
    /// <summary>
    /// Deterministic quality measurements of one candidate frame.
    /// </summary>
    public class FrameScore
    {
        /// <summary>
        /// Frame time in milliseconds from the start of the video.
        /// </summary>
        public long TimestampMs { get; set; } = 0;

        /// <summary>
        /// Variance of the Laplacian of the luma plane. Higher is sharper.
        /// </summary>
        public double Sharpness { get; set; } = 0;

        /// <summary>
        /// Mean luma, 0 to 255.
        /// </summary>
        public double Brightness { get; set; } = 0;

        /// <summary>
        /// Standard deviation of luma. Near zero for blank frames.
        /// </summary>
        public double Contrast { get; set; } = 0;

        /// <summary>
        /// Mean luma of each cell of a coarse grid, used to compare frames.
        /// </summary>
        public double[] Grid { get; set; } = System.Array.Empty<double>();
    }
}
