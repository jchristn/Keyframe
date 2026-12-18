namespace Keyframe.Core.Media
{
    using System.Collections.Generic;
    using System.Text.Json.Serialization;

    /// <summary>
    /// One chapter from ffprobe JSON output.
    /// </summary>
    public class FfprobeChapter
    {
        /// <summary>
        /// Start in seconds.
        /// </summary>
        [JsonPropertyName("start_time")]
        public string? StartTime { get; set; } = null;

        /// <summary>
        /// End in seconds.
        /// </summary>
        [JsonPropertyName("end_time")]
        public string? EndTime { get; set; } = null;

        /// <summary>
        /// Chapter tags, for example the title.
        /// </summary>
        [JsonPropertyName("tags")]
        public Dictionary<string, string>? Tags { get; set; } = null;
    }
}
