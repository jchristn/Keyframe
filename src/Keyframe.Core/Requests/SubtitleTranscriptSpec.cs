namespace Keyframe.Core.Requests
{
    /// <summary>
    /// Use of an embedded subtitle track as the transcript.
    /// </summary>
    public class SubtitleTranscriptSpec
    {
        /// <summary>
        /// Whether to use a suitable text subtitle track instead of speech-to-text. A track is suitable when it is not
        /// forced, matches Transcribe.Language when that is set, and has text. Without one, speech-to-text runs. Default false.
        /// </summary>
        public bool Enable { get; set; } = false;
    }
}
