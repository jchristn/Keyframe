namespace Keyframe.Core.Analysis
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Keyframe.Core.Enums;
    using Keyframe.Core.Exceptions;
    using Keyframe.Core.Inference;
    using Keyframe.Core.Media;
    using Keyframe.Core.Requests;
    using Keyframe.Core.Responses;
    using Keyframe.Core.Settings;

    /// <summary>
    /// Produces the transcript for video and audio analysis: from an embedded subtitle track when the request allows it
    /// and one is suitable, otherwise from speech-to-text. The result always says which.
    /// Thread safety: safe for concurrent use.
    /// </summary>
    public class TranscriptProvider
    {
        #region Private-Members

        private readonly SubtitleExtractor _Subtitles;
        private readonly TranscriptionRunner _Transcription;
        private readonly InferenceClientFactory _Clients;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="subtitles">Subtitle extractor.</param>
        /// <param name="transcription">Transcription runner.</param>
        /// <param name="clients">Client factory.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public TranscriptProvider(SubtitleExtractor subtitles, TranscriptionRunner transcription, InferenceClientFactory clients)
        {
            ArgumentNullException.ThrowIfNull(subtitles);
            ArgumentNullException.ThrowIfNull(transcription);
            ArgumentNullException.ThrowIfNull(clients);
            _Subtitles = subtitles;
            _Transcription = transcription;
            _Clients = clients;
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Resolve the speech-to-text client a request needs. When a subtitle track may supply the transcript and the request
        /// names no endpoint, a missing default endpoint is allowed, because speech-to-text may never run.
        /// </summary>
        /// <param name="spec">Transcription options.</param>
        /// <returns>Client, or null when transcription is off or no endpoint is configured.</returns>
        /// <exception cref="ArgumentNullException">Thrown when spec is null.</exception>
        /// <exception cref="EndpointNotFoundException">Thrown when the endpoint is unavailable.</exception>
        /// <exception cref="InferenceException">Thrown when the endpoint is misconfigured.</exception>
        public ITranscriptionClient? ResolveClient(TranscribeSpec spec)
        {
            ArgumentNullException.ThrowIfNull(spec);
            if (!spec.Enable) return null;
            try
            {
                return _Clients.GetTranscriptionClient(_Clients.ResolveTranscriptionEndpoint(spec.Endpoint));
            }
            catch (EndpointNotFoundException) when (spec.Subtitles.Enable && String.IsNullOrWhiteSpace(spec.Endpoint))
            {
                return null;
            }
        }

        /// <summary>
        /// Produce the transcript.
        /// </summary>
        /// <param name="client">Speech-to-text client, or null when none is configured.</param>
        /// <param name="path">Media path.</param>
        /// <param name="properties">Probed media properties, including subtitle tracks and duration.</param>
        /// <param name="spec">Transcription options.</param>
        /// <param name="extracted">Subtitle tracks already extracted for this request, or null.</param>
        /// <param name="workspace">Workspace.</param>
        /// <param name="settings">Current settings.</param>
        /// <param name="context">Analysis context.</param>
        /// <param name="progressStart">Overall progress percent at the start.</param>
        /// <param name="progressEnd">Overall progress percent at the end.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Transcript, or null when there is nothing to transcribe or no way to do it.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
        /// <exception cref="MediaProcessingException">Thrown when ffmpeg fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when canceled.</exception>
        public async Task<TranscriptResult?> GetAsync(
            ITranscriptionClient? client,
            string path,
            MediaProperties properties,
            TranscribeSpec spec,
            List<SubtitleTrackResult>? extracted,
            MediaWorkspace workspace,
            KeyframeSettings settings,
            AnalysisContext context,
            double progressStart,
            double progressEnd,
            CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(properties);
            ArgumentNullException.ThrowIfNull(spec);
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(context);

            if (spec.Subtitles.Enable)
            {
                TranscriptResult? fromTrack = await FromSubtitlesAsync(path, properties, spec, extracted, workspace, context, token).ConfigureAwait(false);
                if (fromTrack != null)
                {
                    if (spec.Diarize.Enable) context.AddWarning("The transcript came from a subtitle track, so it has no speaker labels.");
                    return fromTrack;
                }

                if (properties.HasAudio && client != null) context.AddWarning("No suitable subtitle track was found; the transcript comes from speech-to-text.");
            }

            if (!properties.HasAudio)
            {
                context.AddWarning("Transcription skipped: the " + context.MediaKindLabel + " has no audio stream.");
                return null;
            }

            if (client == null)
            {
                context.AddError("Transcribe: no suitable subtitle track was found and no transcription endpoint is configured.");
                return null;
            }

            context.TranscriptionEndpoint = client.EndpointName;
            context.TranscriptionModel = spec.Model ?? client.Model;
            return await _Transcription.TranscribeAsync(client, path, properties.DurationMs ?? 0, spec, workspace, settings, context, progressStart, progressEnd, token).ConfigureAwait(false);
        }

        #endregion

        #region Private-Methods

        private async Task<TranscriptResult?> FromSubtitlesAsync(string path, MediaProperties properties, TranscribeSpec spec, List<SubtitleTrackResult>? extracted, MediaWorkspace workspace, AnalysisContext context, CancellationToken token)
        {
            foreach (SubtitleTrackInfo track in SubtitleExtractor.RankForTranscript(properties.SubtitleTracks, spec.Language))
            {
                SubtitleTrackResult? result = extracted?.FirstOrDefault(r => r.Track.Index == track.Index);
                if (result == null)
                {
                    using (StageTimer stage = context.BeginStage(AnalysisStageEnum.Subtitles))
                    {
                        result = await _Subtitles.ExtractAsync(path, track, workspace, token).ConfigureAwait(false);
                        if (!result.Extracted) stage.Fail("subtitle track could not be read");
                    }
                }

                if (result.Segments.Count < 1) continue;
                return new TranscriptResult
                {
                    Source = TranscriptSourceEnum.SubtitleTrack,
                    SubtitleTrack = track,
                    Language = track.Language ?? spec.Language,
                    Segments = result.Segments,
                    Text = String.Join(" ", result.Segments.Select(s => s.Text.Replace('\n', ' ')))
                };
            }

            return null;
        }

        #endregion
    }
}
