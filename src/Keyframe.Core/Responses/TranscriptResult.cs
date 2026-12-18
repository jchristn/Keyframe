namespace Keyframe.Core.Responses
{
    using System.Collections.Generic;
    using Keyframe.Core.Enums;

    /// <summary>
    /// Transcript of a media audio track.
    /// </summary>
    public class TranscriptResult
    {
        /// <summary>
        /// Detected or requested language.
        /// </summary>
        public string? Language { get; set; } = null;

        /// <summary>
        /// Full transcript text.
        /// </summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>
        /// Timed segments in order. Never null.
        /// </summary>
        public List<TranscriptSegmentResult> Segments { get; set; } = new List<TranscriptSegmentResult>();

        /// <summary>
        /// Where the transcript came from.
        /// </summary>
        public TranscriptSourceEnum Source { get; set; } = TranscriptSourceEnum.SpeechToText;

        /// <summary>
        /// The subtitle track used, when Source is SubtitleTrack.
        /// </summary>
        public SubtitleTrackInfo? SubtitleTrack { get; set; } = null;

        /// <summary>
        /// Where speaker labels can be compared with each other. Null when no segment has a label.
        /// </summary>
        public SpeakerScopeEnum? SpeakerScope { get; set; } = null;
    }
}
