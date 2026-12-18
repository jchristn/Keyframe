namespace Keyframe.Core.Responses
{
    /// <summary>
    /// Result of an image analysis.
    /// </summary>
    public class ImageAnalysisResponse : AnalysisResponse
    {
        /// <summary>
        /// Recognized text, when Functions.Ocr.Enable is true and recognition succeeded.
        /// </summary>
        public OcrResult? Ocr { get; set; } = null;
    }
}
