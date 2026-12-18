namespace Keyframe.Core.Responses
{
    /// <summary>
    /// A rectangle in pixels, measured from the top left of the upright image or frame.
    /// </summary>
    public class OcrBox
    {
        /// <summary>
        /// Left edge.
        /// </summary>
        public int X { get; set; } = 0;

        /// <summary>
        /// Top edge.
        /// </summary>
        public int Y { get; set; } = 0;

        /// <summary>
        /// Width.
        /// </summary>
        public int Width { get; set; } = 0;

        /// <summary>
        /// Height.
        /// </summary>
        public int Height { get; set; } = 0;
    }
}
