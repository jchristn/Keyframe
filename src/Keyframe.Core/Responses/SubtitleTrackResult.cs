namespace Keyframe.Core.Responses
{
    using System.Collections.Generic;
    using Keyframe.Core.Enums;

    /// <summary>
    /// A subtitle track with its extracted text.
    /// </summary>
    public class SubtitleTrackResult
    {
        /// <summary>
        /// Track description.
        /// </summary>
        public SubtitleTrackInfo Track { get; set; } = new SubtitleTrackInfo();

        /// <summary>
        /// Whether the text was extracted.
        /// </summary>
        public bool Extracted { get; set; } = false;

        /// <summary>
        /// Why the track was not extracted. Null when it was.
        /// </summary>
        public SubtitleSkipReasonEnum? Reason { get; set; } = null;

        /// <summary>
        /// Timed text. Never null.
        /// </summary>
        public List<TranscriptSegmentResult> Segments { get; set; } = new List<TranscriptSegmentResult>();
    }
}
