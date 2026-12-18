namespace Keyframe.Core.Inference.Polyvox
{
    using System.Text.Json.Serialization;

    /// <summary>
    /// One segment of a Polyvox transcript. Times are in seconds.
    /// </summary>
    public class PolyvoxSegment
    {
        /// <summary>
        /// Start in seconds.
        /// </summary>
        [JsonPropertyName("start")]
        public double Start { get; set; } = 0;

        /// <summary>
        /// End in seconds.
        /// </summary>
        [JsonPropertyName("end")]
        public double End { get; set; } = 0;

        /// <summary>
        /// Text.
        /// </summary>
        [JsonPropertyName("text")]
        public string? Text { get; set; } = null;

        /// <summary>
        /// Speaker label, or "UNKNOWN".
        /// </summary>
        [JsonPropertyName("speaker")]
        public string? Speaker { get; set; } = null;
    }
}
