namespace Keyframe.Core.Responses
{
    using System.Collections.Generic;

    /// <summary>
    /// Result of a video analysis.
    /// </summary>
    public class VideoAnalysisResponse : AnalysisResponse
    {
        /// <summary>
        /// Transcript, when transcription ran.
        /// </summary>
        public TranscriptResult? Transcript { get; set; } = null;

        /// <summary>
        /// Scenes, when scene breakdown ran. Never null.
        /// </summary>
        public List<SceneResult> Scenes { get; set; } = new List<SceneResult>();

        /// <summary>
        /// Whether scene calls heard the scene audio, present whenever scenes are enabled.
        /// </summary>
        public ListeningInfo? Listening { get; set; } = null;

        /// <summary>
        /// Text recognized on screen, when Functions.Ocr.Enable is true and recognition succeeded.
        /// </summary>
        public VideoOcrResult? Ocr { get; set; } = null;

        /// <summary>
        /// Every subtitle track with its text, when Functions.Subtitles.Enable is true. Image-based tracks are listed without text.
        /// </summary>
        public List<SubtitleTrackResult>? Subtitles { get; set; } = null;
    }
}
