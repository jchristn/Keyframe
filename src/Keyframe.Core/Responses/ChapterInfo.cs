namespace Keyframe.Core.Responses
{
    /// <summary>
    /// A chapter stored in the media container.
    /// </summary>
    public class ChapterInfo
    {
        /// <summary>
        /// Zero-based position.
        /// </summary>
        public int Index { get; set; } = 0;

        /// <summary>
        /// Title, when present.
        /// </summary>
        public string? Title { get; set; } = null;

        /// <summary>
        /// Start in milliseconds.
        /// </summary>
        public long StartMs { get; set; } = 0;

        /// <summary>
        /// End in milliseconds.
        /// </summary>
        public long EndMs { get; set; } = 0;
    }
}
