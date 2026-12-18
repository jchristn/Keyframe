namespace Keyframe.Core.Requests
{
    /// <summary>
    /// Speech-to-text options for video and audio.
    /// </summary>
    public class TranscribeSpec
    {
        #region Public-Members

        /// <summary>
        /// Whether to transcribe the audio track. Default false.
        /// </summary>
        public bool Enable { get; set; } = false;

        /// <summary>
        /// Transcription endpoint name. Null uses the default transcription endpoint.
        /// </summary>
        public string? Endpoint { get; set; } = null;

        /// <summary>
        /// Model override.
        /// </summary>
        public string? Model { get; set; } = null;

        /// <summary>
        /// Spoken language as an ISO-639-1 code. Null lets the model detect it.
        /// </summary>
        public string? Language { get; set; } = null;

        /// <summary>
        /// Optional prompt to guide spelling of names and terms.
        /// </summary>
        public string? Prompt { get; set; } = null;

        /// <summary>
        /// Use a suitable embedded subtitle track instead of speech-to-text. Never null. Off by default.
        /// </summary>
        public SubtitleTranscriptSpec Subtitles
        {
            get
            {
                return _Subtitles;
            }
            set
            {
                _Subtitles = value ?? new SubtitleTranscriptSpec();
            }
        }

        /// <summary>
        /// Speaker labels, for transcription endpoints that support them. Never null. Off by default.
        /// </summary>
        public DiarizeSpec Diarize
        {
            get
            {
                return _Diarize;
            }
            set
            {
                _Diarize = value ?? new DiarizeSpec();
            }
        }

        #endregion

        #region Private-Members

        private SubtitleTranscriptSpec _Subtitles = new SubtitleTranscriptSpec();
        private DiarizeSpec _Diarize = new DiarizeSpec();

        #endregion
    }
}
