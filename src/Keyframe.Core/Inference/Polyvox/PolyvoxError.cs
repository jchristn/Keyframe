namespace Keyframe.Core.Inference.Polyvox
{
    using System.Text.Json.Serialization;

    /// <summary>
    /// Body of a failed Polyvox response.
    /// </summary>
    public class PolyvoxError
    {
        /// <summary>
        /// Error.
        /// </summary>
        [JsonPropertyName("error")]
        public string? Error { get; set; } = null;

        /// <summary>
        /// Detail.
        /// </summary>
        [JsonPropertyName("detail")]
        public string? Detail { get; set; } = null;
    }
}
