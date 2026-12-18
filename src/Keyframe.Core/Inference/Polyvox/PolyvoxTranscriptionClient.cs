namespace Keyframe.Core.Inference.Polyvox
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Linq;
    using System.Net.Http;
    using System.Net.Http.Headers;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;
    using Keyframe.Core.Enums;
    using Keyframe.Core.Settings;

    /// <summary>
    /// Transcription client for a Polyvox server: POST /transcribe with a multipart upload and optional speaker labels.
    /// The model and language are chosen by the Polyvox server, so request overrides are reported as ignored.
    /// Thread safety: safe for concurrent use.
    /// </summary>
    public class PolyvoxTranscriptionClient : ITranscriptionClient, IDisposable
    {
        #region Public-Members

        /// <summary>
        /// Longest audio a default Polyvox server accepts, in seconds (its MAX_DURATION).
        /// </summary>
        public const int DefaultMaxAudioSeconds = 7200;

        /// <summary>
        /// Largest upload a default Polyvox server accepts, in bytes (its MAX_UPLOAD_BYTES).
        /// </summary>
        public const long DefaultMaxUploadBytes = 536870912L;

        /// <inheritdoc />
        public string EndpointName
        {
            get
            {
                return _Endpoint.Name;
            }
        }

        /// <inheritdoc />
        public ProviderTypeEnum Provider
        {
            get
            {
                return ProviderTypeEnum.Polyvox;
            }
        }

        /// <inheritdoc />
        public string? Model
        {
            get
            {
                return _Endpoint.Model;
            }
        }

        /// <inheritdoc />
        public bool SupportsDiarization
        {
            get
            {
                return true;
            }
        }

        /// <inheritdoc />
        public int? MaxAudioSeconds
        {
            get
            {
                return _Endpoint.MaxAudioSeconds ?? DefaultMaxAudioSeconds;
            }
        }

        /// <inheritdoc />
        public long? MaxUploadBytes
        {
            get
            {
                return _Endpoint.MaxUploadBytes ?? DefaultMaxUploadBytes;
            }
        }

        #endregion

        #region Private-Members

        private readonly EndpointSettings _Endpoint;
        private readonly Uri _Url;
        private readonly HttpClient _Http;
        private bool _Disposed = false;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="endpoint">Endpoint settings. Endpoint is the server's base URL; ApiKey is its API_TOKEN, when set.</param>
        /// <exception cref="ArgumentNullException">Thrown when endpoint is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the endpoint URL is missing or not http or https.</exception>
        public PolyvoxTranscriptionClient(EndpointSettings endpoint)
        {
            ArgumentNullException.ThrowIfNull(endpoint);
            if (String.IsNullOrWhiteSpace(endpoint.Endpoint)
                || !Uri.TryCreate(endpoint.Endpoint.Trim().TrimEnd('/') + "/transcribe", UriKind.Absolute, out Uri? url)
                || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
                throw new ArgumentException("Endpoint '" + endpoint.Name + "' (Polyvox) requires an http or https Endpoint URL.");

            _Endpoint = endpoint;
            _Url = url;

            // The gated wrapper applies the endpoint timeout to each call.
            _Http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        }

        #endregion

        #region Public-Methods

        /// <inheritdoc />
        public async Task<TranscriptionResponse> TranscribeAsync(TranscriptionRequest request, CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            token.ThrowIfCancellationRequested();

            TranscriptionResponse result = new TranscriptionResponse { Provider = ProviderTypeEnum.Polyvox, Model = _Endpoint.Model };
            List<string> ignored = new List<string>();
            if (!String.IsNullOrWhiteSpace(request.Model)) ignored.Add("Model");
            if (!String.IsNullOrWhiteSpace(request.Language)) ignored.Add("Language");
            if (!String.IsNullOrWhiteSpace(request.Prompt)) ignored.Add("Prompt");
            if (ignored.Count > 0)
                result.Warnings.Add("Endpoint '" + _Endpoint.Name + "' (Polyvox) does not take " + String.Join(", ", ignored) + "; the server's own configuration was used.");

            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                using (HttpRequestMessage message = new HttpRequestMessage(HttpMethod.Post, _Url))
                using (MultipartFormDataContent form = new MultipartFormDataContent())
                {
                    ByteArrayContent file = new ByteArrayContent(request.Audio);
                    file.Headers.ContentType = MediaTypeHeaderValue.Parse(request.MediaType);
                    form.Add(file, "file", request.FileName);
                    form.Add(new StringContent("json"), "format");
                    form.Add(new StringContent(request.Diarize ? "true" : "false"), "diarization");
                    form.Add(new StringContent("false"), "include_audio");
                    message.Content = form;
                    if (!String.IsNullOrWhiteSpace(_Endpoint.ApiKey)) message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _Endpoint.ApiKey.Trim());

                    using (HttpResponseMessage response = await _Http.SendAsync(message, token).ConfigureAwait(false))
                    {
                        result.StatusCode = (int)response.StatusCode;
                        string body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                        if (!response.IsSuccessStatusCode)
                        {
                            result.Error = "Polyvox returned HTTP " + result.StatusCode + Describe(body);
                            // 503 means busy or cooling down. A 504 already spent the server's whole deadline.
                            result.Retryable = result.StatusCode == 429 || result.StatusCode == 500 || result.StatusCode == 502 || result.StatusCode == 503;
                        }
                        else
                        {
                            Fill(result, JsonSerializer.Deserialize<PolyvoxTranscript>(body));
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (HttpRequestException ex)
            {
                result.Error = "Unable to reach Polyvox: " + ex.Message;
                result.Retryable = true;
            }
            catch (JsonException)
            {
                result.Success = false;
                result.Error = "Polyvox returned a response that is not a valid transcript.";
            }
            catch (FormatException ex)
            {
                result.Error = "Request rejected before sending: " + ex.Message;
            }

            result.DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 3);
            return result;
        }

        /// <summary>
        /// Dispose.
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        #endregion

        #region Protected-Methods

        /// <summary>
        /// Dispose pattern implementation.
        /// </summary>
        /// <param name="disposing">True when called from Dispose.</param>
        protected virtual void Dispose(bool disposing)
        {
            if (_Disposed) return;
            if (disposing) _Http.Dispose();
            _Disposed = true;
        }

        #endregion

        #region Private-Methods

        private static void Fill(TranscriptionResponse result, PolyvoxTranscript? transcript)
        {
            if (transcript == null || transcript.Segments == null)
            {
                result.Error = "Polyvox returned a response that is not a valid transcript.";
                return;
            }

            result.Success = true;
            result.Language = String.IsNullOrWhiteSpace(transcript.Language) ? null : transcript.Language;
            if (!String.IsNullOrWhiteSpace(transcript.Metadata?.AsrModel)) result.Model = transcript.Metadata.AsrModel;

            foreach (PolyvoxSegment segment in transcript.Segments)
            {
                if (segment == null || String.IsNullOrWhiteSpace(segment.Text)) continue;
                long start = ToMs(segment.Start);
                result.Segments.Add(new TranscriptionSegment
                {
                    StartMs = start,
                    EndMs = Math.Max(start, ToMs(segment.End)),
                    Text = segment.Text.Trim(),
                    Speaker = NormalizeSpeaker(segment.Speaker)
                });
            }

            result.Text = String.Join(" ", result.Segments.Select(s => s.Text));
        }

        private static string? NormalizeSpeaker(string? speaker)
        {
            if (String.IsNullOrWhiteSpace(speaker)) return null;
            string label = speaker.Trim();
            return String.Equals(label, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? null : label;
        }

        private static long ToMs(double seconds)
        {
            return Double.IsFinite(seconds) ? (long)Math.Round(Math.Clamp(seconds, 0.0, 1e9) * 1000.0) : 0;
        }

        private static string Describe(string body)
        {
            try
            {
                PolyvoxError? error = JsonSerializer.Deserialize<PolyvoxError>(body);
                string text = String.Join(": ", new[] { error?.Error, error?.Detail }.Where(s => !String.IsNullOrWhiteSpace(s)));
                if (text.Length > 500) text = text.Substring(0, 500);
                return text.Length > 0 ? ": " + text : ".";
            }
            catch (JsonException)
            {
                return ".";
            }
        }

        #endregion
    }
}
