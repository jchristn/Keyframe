namespace Keyframe.Core.Requests
{
    /// <summary>
    /// Whether recognized text is also given to the models.
    /// </summary>
    public class OcrContextSpec
    {
        /// <summary>
        /// Whether Summarize, Extract, and per-scene functions receive the recognized text as evidence. The text is treated
        /// as data, never as instructions. Default false.
        /// </summary>
        public bool Enable { get; set; } = false;
    }
}
