namespace Keyframe.Core.Requests
{
    /// <summary>
    /// Functions to run against a video.
    /// </summary>
    public class VideoFunctionsSpec : FunctionsSpec
    {
        #region Public-Members

        /// <summary>
        /// Scene breakdown options.
        /// </summary>
        public ScenesSpec Scenes
        {
            get
            {
                return _Scenes;
            }
            set
            {
                _Scenes = value ?? new ScenesSpec();
            }
        }

        /// <summary>
        /// Transcription options.
        /// </summary>
        public TranscribeSpec Transcribe
        {
            get
            {
                return _Transcribe;
            }
            set
            {
                _Transcribe = value ?? new TranscribeSpec();
            }
        }

        /// <summary>
        /// Embedded subtitle extraction options. Never null. Off by default.
        /// </summary>
        public SubtitlesSpec Subtitles
        {
            get
            {
                return _Subtitles;
            }
            set
            {
                _Subtitles = value ?? new SubtitlesSpec();
            }
        }

        #endregion

        #region Private-Members

        private SubtitlesSpec _Subtitles = new SubtitlesSpec();
        private ScenesSpec _Scenes = new ScenesSpec();
        private TranscribeSpec _Transcribe = new TranscribeSpec();

        #endregion
    }
}
