namespace Keyframe.Core.Responses
{
    using System.Collections.Generic;

    /// <summary>
    /// Text recognized on screen in a video.
    /// </summary>
    public class VideoOcrResult
    {
        /// <summary>
        /// Engine and version.
        /// </summary>
        public string? Engine { get; set; } = null;

        /// <summary>
        /// Languages used. Never null.
        /// </summary>
        public List<string> Languages { get; set; } = new List<string>();

        /// <summary>
        /// Width in pixels of the frames that boxes refer to.
        /// </summary>
        public int Width { get; set; } = 0;

        /// <summary>
        /// Height in pixels of the frames that boxes refer to.
        /// </summary>
        public int Height { get; set; } = 0;

        /// <summary>
        /// Frames examined.
        /// </summary>
        public int FramesSampled { get; set; } = 0;

        /// <summary>
        /// Milliseconds between samples actually used. StartMs and EndMs are accurate to about this much.
        /// </summary>
        public long SampleIntervalMs { get; set; } = 0;

        /// <summary>
        /// On-screen text in time order. Never null.
        /// </summary>
        public List<VideoOcrEntry> Entries { get; set; } = new List<VideoOcrEntry>();
    }
}
