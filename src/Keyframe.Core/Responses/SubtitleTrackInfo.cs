namespace Keyframe.Core.Responses
{
    /// <summary>
    /// A subtitle track stored in the media container.
    /// </summary>
    public class SubtitleTrackInfo
    {
        /// <summary>
        /// Zero-based position among subtitle tracks.
        /// </summary>
        public int Index { get; set; } = 0;

        /// <summary>
        /// Stream index in the container.
        /// </summary>
        public int StreamIndex { get; set; } = 0;

        /// <summary>
        /// Codec name, for example "subrip" or "hdmv_pgs_subtitle".
        /// </summary>
        public string? Codec { get; set; } = null;

        /// <summary>
        /// Language tag as stored, for example "eng".
        /// </summary>
        public string? Language { get; set; } = null;

        /// <summary>
        /// Title, when present.
        /// </summary>
        public string? Title { get; set; } = null;

        /// <summary>
        /// Whether the track is marked default.
        /// </summary>
        public bool Default { get; set; } = false;

        /// <summary>
        /// Whether the track is marked forced (usually only foreign-language lines).
        /// </summary>
        public bool Forced { get; set; } = false;

        /// <summary>
        /// Whether the track stores text that can be extracted.
        /// </summary>
        public bool TextBased { get; set; } = false;
    }
}
