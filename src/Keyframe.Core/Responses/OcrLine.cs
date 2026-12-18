namespace Keyframe.Core.Responses
{
    /// <summary>
    /// One line of recognized text.
    /// </summary>
    public class OcrLine
    {
        /// <summary>
        /// Text.
        /// </summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>
        /// Mean word confidence, 0 to 100.
        /// </summary>
        public double Confidence { get; set; } = 0;

        /// <summary>
        /// Bounding box.
        /// </summary>
        public OcrBox Box { get; set; } = new OcrBox();
    }
}
