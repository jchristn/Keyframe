namespace Keyframe.Core.Inference
{
    using System.Threading;
    using System.Threading.Tasks;
    using Keyframe.Core.Enums;

    /// <summary>
    /// A speech-to-text endpoint. Implementations report failures in the response rather than throwing, except for cancellation.
    /// </summary>
    public interface ITranscriptionClient
    {
        /// <summary>
        /// Endpoint name from settings.
        /// </summary>
        string EndpointName { get; }

        /// <summary>
        /// Provider.
        /// </summary>
        ProviderTypeEnum Provider { get; }

        /// <summary>
        /// Default model.
        /// </summary>
        string? Model { get; }

        /// <summary>
        /// Whether the provider can label speakers.
        /// </summary>
        bool SupportsDiarization { get; }

        /// <summary>
        /// Longest audio one request may carry, in seconds, or null when there is no known limit.
        /// </summary>
        int? MaxAudioSeconds { get; }

        /// <summary>
        /// Largest upload one request may carry, in bytes, or null when there is no known limit.
        /// </summary>
        long? MaxUploadBytes { get; }

        /// <summary>
        /// Transcribe audio.
        /// </summary>
        /// <param name="request">Request.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Response.</returns>
        Task<TranscriptionResponse> TranscribeAsync(TranscriptionRequest request, CancellationToken token = default);
    }
}
