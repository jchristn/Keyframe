namespace Keyframe.Core.Requests
{
    /// <summary>
    /// Extraction of embedded subtitle tracks.
    /// </summary>
    public class SubtitlesSpec
    {
        /// <summary>
        /// Whether to extract every text subtitle track as timed segments. Image-based tracks are listed but not extracted.
        /// Default false.
        /// </summary>
        public bool Enable { get; set; } = false;
    }
}
