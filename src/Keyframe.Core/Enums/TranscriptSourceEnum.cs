namespace Keyframe.Core.Enums
{
    /// <summary>
    /// Where transcript text came from.
    /// </summary>
    public enum TranscriptSourceEnum
    {
        /// <summary>
        /// A transcription endpoint listened to the audio.
        /// </summary>
        SpeechToText,

        /// <summary>
        /// A subtitle track embedded in the media.
        /// </summary>
        SubtitleTrack
    }
}
