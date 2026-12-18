namespace Keyframe.Core.Inference.Polyvox
{
    using System.Collections.Generic;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Body of a successful Polyvox POST /transcribe response with format=json.
    /// </summary>
    public class PolyvoxTranscript
    {
        /// <summary>
        /// Segments.
        /// </summary>
        [JsonPropertyName("segments")]
        public List<PolyvoxSegment>? Segments { get; set; } = null;

        /// <summary>
        /// Language.
        /// </summary>
        [JsonPropertyName("language")]
        public string? Language { get; set; } = null;

        /// <summary>
        /// Metadata.
        /// </summary>
        [JsonPropertyName("metadata")]
        public PolyvoxMetadata? Metadata { get; set; } = null;
    }
}
