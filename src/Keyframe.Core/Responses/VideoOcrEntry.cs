namespace Keyframe.Core.Responses
{
    using System.Collections.Generic;

    /// <summary>
    /// Text that stayed on screen over consecutive sampled frames.
    /// </summary>
    public class VideoOcrEntry
    {
        /// <summary>
        /// Time of the first sampled frame that shows the text, in milliseconds.
        /// </summary>
        public long StartMs { get; set; } = 0;

        /// <summary>
        /// Time of the first later sample that does not show it, or the end of the video, in milliseconds.
        /// </summary>
        public long EndMs { get; set; } = 0;

        /// <summary>
        /// All text on screen, one line per row.
        /// </summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>
        /// Mean line confidence, 0 to 100, from the clearest frame.
        /// </summary>
        public double? Confidence { get; set; } = null;

        /// <summary>
        /// Lines from the clearest frame, in reading order. Never null.
        /// </summary>
        public List<OcrLine> Lines { get; set; } = new List<OcrLine>();
    }
}
