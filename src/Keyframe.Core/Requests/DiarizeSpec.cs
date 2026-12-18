namespace Keyframe.Core.Requests
{
    /// <summary>
    /// Speaker labeling options.
    /// </summary>
    public class DiarizeSpec
    {
        /// <summary>
        /// Whether to ask the transcription endpoint for speaker labels. Endpoints that cannot label speakers return a
        /// transcript without labels and a warning. Default false.
        /// </summary>
        public bool Enable { get; set; } = false;
    }
}
