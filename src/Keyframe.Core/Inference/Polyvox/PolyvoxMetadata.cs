namespace Keyframe.Core.Inference.Polyvox
{
    using System.Text.Json.Serialization;

    /// <summary>
    /// The parts of Polyvox transcript metadata that Keyframe uses.
    /// </summary>
    public class PolyvoxMetadata
    {
        /// <summary>
        /// Speech model that served the request.
        /// </summary>
        [JsonPropertyName("asr_model")]
        public string? AsrModel { get; set; } = null;
    }
}
