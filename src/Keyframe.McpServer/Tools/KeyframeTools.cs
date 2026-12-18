namespace Keyframe.McpServer.Tools
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Diagnostics.Metrics;
    using System.Threading;
    using System.Threading.Tasks;
    using Keyframe.McpServer.Tools.Inputs;
    using Keyframe.Sdk;
    using Keyframe.Sdk.Enums;
    using Keyframe.Sdk.Requests;
    using Keyframe.Sdk.Responses;
    using Keyframe.Sdk.Serialization;
    using Voltaic.Core;
    using Voltaic.Mcp;

    /// <summary>
    /// The Keyframe MCP tools. Every tool calls the Keyframe REST server through Keyframe.Sdk, so MCP and REST
    /// behave identically. Results are returned as pretty JSON text. Failures surface as tool errors
    /// (isError: true) whose text names the HTTP status and Keyframe error.
    /// </summary>
    public class KeyframeTools
    {
        #region Public-Members

        /// <summary>
        /// Meter name for MCP tool metrics.
        /// </summary>
        public const string MeterName = "Keyframe.Mcp";

        /// <summary>
        /// Tool names, in registration order.
        /// </summary>
        public static readonly string[] ToolNames = new string[]
        {
            "keyframe_health", "keyframe_probe", "keyframe_image_analyze", "keyframe_video_analyze", "keyframe_audio_analyze",
            "keyframe_segment", "keyframe_job_get", "keyframe_job_result", "keyframe_job_list", "keyframe_job_cancel",
            "keyframe_endpoints_list", "keyframe_analytics_summary", "keyframe_analytics_list"
        };

        #endregion

        #region Private-Members

        private static readonly Meter _Meter = new Meter(MeterName);
        private static readonly Counter<long> _Calls = _Meter.CreateCounter<long>("keyframe.mcp.tool.calls", "{call}", "MCP tool calls.");
        private static readonly Histogram<double> _Duration = _Meter.CreateHistogram<double>("keyframe.mcp.tool.duration", "s", "MCP tool call duration.");

        private readonly Func<KeyframeClient> _Resolve;
        private readonly Action<string>? _Log;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="client">Keyframe SDK client used for every call.</param>
        /// <param name="log">Optional debug logger.</param>
        /// <exception cref="ArgumentNullException">Thrown when client is null.</exception>
        public KeyframeTools(KeyframeClient client, Action<string>? log = null)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));
            _Resolve = () => client;
            _Log = log;
        }

        /// <summary>
        /// Instantiate with a per-call client resolver, so each tool call uses the calling client's own Keyframe key.
        /// </summary>
        /// <param name="resolve">Returns the Keyframe SDK client for the current caller.</param>
        /// <param name="log">Optional debug logger.</param>
        /// <exception cref="ArgumentNullException">Thrown when resolve is null.</exception>
        public KeyframeTools(Func<KeyframeClient> resolve, Action<string>? log = null)
        {
            _Resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));
            _Log = log;
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Register every tool.
        /// </summary>
        /// <param name="register">Registration delegate for one transport.</param>
        /// <exception cref="ArgumentNullException">Thrown when register is null.</exception>
        public void RegisterAll(RegisterToolDelegate register)
        {
            if (register == null) throw new ArgumentNullException(nameof(register));

            register("keyframe_health",
                "Keyframe server health: version, uptime, ffmpeg availability, database, job counts, and model endpoint health. Call first to confirm the server is reachable.",
                new { type = "object", properties = new { } },
                (args, token) => Run("keyframe_health", async () => (object)await _Resolve().Health.GetAsync(token).ConfigureAwait(false)));

            register("keyframe_probe",
                "Deterministic media properties (kind, dimensions, duration, frame rate, codecs, audio, tags, chapters, subtitle tracks, and for images EXIF, IPTC, and XMP metadata). No model calls. Supply Url (preferred) or base64 Data.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        Url = new { type = "string", description = "Public HTTP or HTTPS URL of the image or video." },
                        Data = new { type = "string", description = "Base64 media bytes. Avoid large payloads on MCP transports." }
                    }
                },
                (args, token) => Run("keyframe_probe", async () =>
                {
                    ProbeInput input = Parse<ProbeInput>(args);
                    if (String.IsNullOrWhiteSpace(input.Url) && String.IsNullOrWhiteSpace(input.Data)) throw new McpToolException("Supply Url or Data.");
                    return await _Resolve().Probe.ProbeAsync(new MediaSource { Url = input.Url, Data = input.Data }, token).ConfigureAwait(false);
                }));

            register("keyframe_image_analyze",
                "Summarize an image and extract typed fields. Fields have a Key, a Type (Boolean, String, Integer, Number, Enum, StringList, Object), and a Prompt; "
                + "Enum fields need Options. Results come back keyed by the summary key and field keys, with per-field validity, media properties, and telemetry (timings, model calls, tokens). "
                + "Context items (strings or {Label, Text}) are applied to every question. With neither Summarize, Fields, nor Ocr, a default summary is produced. "
                + "Ocr reads text with a real OCR engine, not a model, and returns lines with confidence and bounding boxes.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        Image = MediaSchema("The image."),
                        Context = ContextSchema(),
                        Summarize = SummarizeSchema(),
                        Fields = FieldsSchema(),
                        Mode = new { type = "string", @enum = new[] { "Combined", "PerField" }, description = "Combined (one call, default) or PerField (one call per field)." },
                        Ocr = OcrSchema(false),
                        Model = ModelSchema()
                    },
                    required = new[] { "Image" }
                },
                (args, token) => Run("keyframe_image_analyze", async () =>
                {
                    ImageAnalyzeInput input = Parse<ImageAnalyzeInput>(args);
                    ImageAnalysisRequest request = new ImageAnalysisRequest
                    {
                        Image = input.Image,
                        Context = input.Context,
                        Model = input.Model
                    };

                    if (input.Ocr != null) request.Functions.Ocr = input.Ocr;
                    ApplyFunctions(request.Functions.Summarize, request.Functions.Extract, input.Summarize, input.Fields, input.Mode, !request.Functions.Ocr.Enable);
                    return await _Resolve().Image.AnalyzeAsync(request, token).ConfigureAwait(false);
                }));

            register("keyframe_video_analyze",
                "Analyze a video: scene breakdown with per-scene summaries and fields, a transcript (optionally with speaker labels, or from embedded subtitles), on-screen text (Ocr), and whole-video summary and fields. Starts a background job and returns it "
                + "(poll keyframe_job_get, then keyframe_job_result). Set Wait to true for short videos to get the result directly. Context and Fields work as in keyframe_image_analyze.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        Video = MediaSchema("The video."),
                        Context = ContextSchema(),
                        Summarize = SummarizeSchema(),
                        Fields = FieldsSchema(),
                        Mode = new { type = "string", @enum = new[] { "Combined", "PerField" } },
                        Scenes = new
                        {
                            type = "object",
                            description = "Scene breakdown. Boundaries come from ffmpeg; models describe scenes.",
                            properties = new
                            {
                                Enable = new { type = "boolean" },
                                FramesPerScene = new { type = "integer", description = "1 to 10, default 3." },
                                Summarize = SummarizeSchema(),
                                Extract = new { type = "object", properties = new { Enable = new { type = "boolean" }, Fields = FieldsSchema() } },
                                Audio = new
                                {
                                    type = "object",
                                    description = "Scene audio, on by default: each scene call also hears that scene's audio when the vision endpoint accepts audio "
                                        + "(Gemini, OpenAiCompatible). Otherwise scenes use frames and transcript and the result's Listening says why. Never an error.",
                                    properties = new
                                    {
                                        Enable = new { type = "boolean", description = "Default true." },
                                        Rendition = RenditionSchema()
                                    }
                                }
                            }
                        },
                        Transcribe = new
                        {
                            type = "object",
                            properties = new
                            {
                                Enable = new { type = "boolean" },
                                Language = new { type = "string", description = "ISO 639-1 code; omit to detect." },
                                Subtitles = ToggleSchema("Use a suitable embedded subtitle track instead of speech-to-text. The result's Transcript.Source says which was used."),
                                Diarize = ToggleSchema("Label speakers, when the transcription endpoint supports it.")
                            }
                        },
                        Ocr = OcrSchema(true),
                        Subtitles = ToggleSchema("Extract every embedded text subtitle track as timed segments. Image-based tracks are only listed."),
                        FrameSelection = new
                        {
                            type = "object",
                            description = "How frames are chosen for the models.",
                            properties = new
                            {
                                Mode = new { type = "string", @enum = new[] { "Even", "Quality" }, description = "Even (default), or Quality to keep sharp, well-exposed, distinct frames." },
                                CandidatesPerFrame = new { type = "integer", description = "Quality only: candidates scored per frame, 2 to 20, default 5." }
                            }
                        },
                        Model = ModelSchema(),
                        TextModel = ModelSchema(),
                        Wait = new { type = "boolean", description = "Wait for the result. Default false." },
                        WaitTimeoutMs = new { type = "integer", description = "Wait timeout, default 120000." }
                    },
                    required = new[] { "Video" }
                },
                (args, token) => Run("keyframe_video_analyze", async () =>
                {
                    VideoAnalyzeInput input = Parse<VideoAnalyzeInput>(args);
                    VideoAnalysisRequest request = new VideoAnalysisRequest
                    {
                        Video = input.Video,
                        Context = input.Context,
                        Model = input.Model,
                        TextModel = input.TextModel,
                        Wait = input.Wait
                    };

                    if (input.WaitTimeoutMs != null) request.WaitTimeoutMs = input.WaitTimeoutMs.Value;
                    if (input.Scenes != null) request.Functions.Scenes = input.Scenes;
                    if (input.Transcribe != null) request.Functions.Transcribe = input.Transcribe;
                    if (input.Ocr != null) request.Functions.Ocr = input.Ocr;
                    if (input.Subtitles != null) request.Functions.Subtitles = input.Subtitles;
                    if (input.FrameSelection != null) request.FrameSelection = input.FrameSelection;
                    bool otherWork = request.Functions.Scenes.Enable || request.Functions.Transcribe.Enable || request.Functions.Ocr.Enable || request.Functions.Subtitles.Enable;
                    ApplyFunctions(request.Functions.Summarize, request.Functions.Extract, input.Summarize, input.Fields, input.Mode, !otherWork);

                    VideoSubmitResult submitted = await _Resolve().Video.AnalyzeAsync(request, token).ConfigureAwait(false);
                    if (submitted.Result != null) return submitted.Result;
                    return (object?)submitted.Job ?? new { submitted.JobId, submitted.StatusCode };
                }));

            register("keyframe_audio_analyze",
                "Analyze an audio file (mp3, wav, flac, m4a or aac, ogg or opus, webm audio) or the audio track of a video. By default a listening model hears the audio itself "
                + "(Listen), with a transcript as a hint, so it can answer how the recording sounds (live or studio, instruments, mood), and deterministic Measurements "
                + "(loudness, levels, silence, stereo width) are added with no model calls. Without a usable audio-capable endpoint the analysis falls back to the transcript. "
                + "Read Listening.Listened (and Listening.Mode, Reason) in the result before trusting an answer about how the audio sounds: false means it came from the transcript only, "
                + "and Mode Excerpts means only parts were heard. Defaults: Transcribe, Summarize, Listen, and Measure on; Extract and Sections off (supply Fields to extract). "
                + "Starts a background job and returns it (poll keyframe_job_get, then keyframe_job_result). Set Wait to true for short recordings to get the result directly. "
                + "Context and Fields work as in keyframe_image_analyze.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        Audio = MediaSchema("The audio, or a video whose audio track is used."),
                        Context = ContextSchema(),
                        Summarize = SummarizeSchema(),
                        Fields = FieldsSchema(),
                        Mode = new { type = "string", @enum = new[] { "Combined", "PerField" } },
                        Listen = new
                        {
                            type = "object",
                            description = "Listening, on by default. Summarize and Fields need Transcribe or Listen.",
                            properties = new
                            {
                                Enable = new { type = "boolean", description = "Default true. False gives transcript-only analysis." },
                                Model = ModelSchema(),
                                Rendition = RenditionSchema(),
                                SampleClips = new { type = "integer", description = "Excerpts heard when the recording is too long to hear whole, 1 to 32, default 4." },
                                ClipSeconds = new { type = "integer", description = "Seconds per excerpt, 5 to 300, default 30." }
                            }
                        },
                        Measure = new
                        {
                            type = "object",
                            description = "Loudness, levels, silence, and stereo width measured with ffmpeg; no model calls.",
                            properties = new { Enable = new { type = "boolean", description = "Default true." } }
                        },
                        Sections = new
                        {
                            type = "object",
                            description = "Split the recording at silences and summarize or extract per section. With TextModel set, the whole-recording results are reduced from the sections.",
                            properties = new
                            {
                                Enable = new { type = "boolean", description = "Default false." },
                                Detection = new
                                {
                                    type = "object",
                                    properties = new
                                    {
                                        SilenceDb = new { type = "number", description = "-90 to -10, default -40." },
                                        MinSilenceMs = new { type = "integer", description = "100 to 30000, default 1500." },
                                        MinSectionMs = new { type = "integer", description = "0 to 600000, default 20000." },
                                        MaxSectionMs = new { type = "integer", description = "10000 to 3600000, default 600000." },
                                        MaxSections = new { type = "integer", description = "1 to 1000, default 100." }
                                    }
                                },
                                Summarize = SummarizeSchema(),
                                Extract = new { type = "object", properties = new { Enable = new { type = "boolean" }, Fields = FieldsSchema() } }
                            }
                        },
                        Transcribe = new
                        {
                            type = "object",
                            description = "Transcription runs by default. Summarize and Fields need Transcribe or Listen.",
                            properties = new
                            {
                                Enable = new { type = "boolean" },
                                Language = new { type = "string", description = "ISO 639-1 code; omit to detect." },
                                Prompt = new { type = "string", description = "Optional vocabulary or spelling hints for the transcription model." },
                                Subtitles = ToggleSchema("Use a suitable embedded subtitle track instead of speech-to-text. The result's Transcript.Source says which was used."),
                                Diarize = ToggleSchema("Label speakers, when the transcription endpoint supports it.")
                            }
                        },
                        TranscriptionModel = ModelSchema(),
                        TextModel = ModelSchema(),
                        Wait = new { type = "boolean", description = "Wait for the result. Default false." },
                        WaitTimeoutMs = new { type = "integer", description = "Wait timeout, default 120000." }
                    },
                    required = new[] { "Audio" }
                },
                (args, token) => Run("keyframe_audio_analyze", async () =>
                {
                    AudioAnalyzeInput input = Parse<AudioAnalyzeInput>(args);
                    AudioAnalysisRequest request = new AudioAnalysisRequest
                    {
                        Audio = input.Audio,
                        Context = input.Context,
                        TranscriptionModel = input.TranscriptionModel,
                        TextModel = input.TextModel,
                        Wait = input.Wait
                    };

                    if (input.WaitTimeoutMs != null) request.WaitTimeoutMs = input.WaitTimeoutMs.Value;
                    if (input.Transcribe != null) request.Functions.Transcribe = input.Transcribe;
                    if (input.Listen != null) request.Listen = input.Listen;
                    if (input.Measure != null) request.Functions.Measure = input.Measure;
                    if (input.Sections != null) request.Functions.Sections = input.Sections;
                    ApplyFunctions(request.Functions.Summarize, request.Functions.Extract, input.Summarize, input.Fields, input.Mode, true);

                    AudioSubmitResult submitted = await _Resolve().Audio.AnalyzeAsync(request, token).ConfigureAwait(false);
                    if (submitted.Result != null) return submitted.Result;
                    return (object?)submitted.Job ?? new { submitted.JobId, submitted.StatusCode };
                }));

            register("keyframe_segment",
                "Cut a time range out of a video or audio source and return it as JSON with the media in base64 Data: a video clip (Output Video: mp4 default or webm), "
                + "an audio clip (Output Audio: mp3 default, wav, flac, m4a, or ogg), or one still frame at StartMs (Output Frame: jpg default or png). Use StartMs and EndMs "
                + "from Scenes or Transcript.Segments of an analysis result. The source is resolved again from Url or Data. EndMs past the end is clamped. "
                + "Keep ranges short and use MaxEdge on MCP transports, since the base64 payload grows with the clip.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        Source = MediaSchema("The source video or audio."),
                        StartMs = new { type = "integer", description = "Start in milliseconds, 0 or more. For Frame output, the frame time." },
                        EndMs = new { type = "integer", description = "End in milliseconds. Required for Video and Audio output and must exceed StartMs; ignored for Frame." },
                        Output = new { type = "string", @enum = new[] { "Video", "Audio", "Frame" }, description = "Default Video." },
                        Format = new { type = "string", description = "Video: mp4 or webm. Audio: mp3, wav, flac, m4a, or ogg. Frame: jpg or png. Omit for the default." },
                        MaxEdge = new { type = "integer", description = "Optional long-edge cap in pixels for video and frame output, 16 to 4096." }
                    },
                    required = new[] { "Source", "StartMs" }
                },
                (args, token) => Run("keyframe_segment", async () =>
                {
                    SegmentInput input = Parse<SegmentInput>(args);
                    if (input.Source == null) throw new McpToolException("Source is required.");
                    if (input.StartMs == null) throw new McpToolException("StartMs is required.");
                    SegmentRequest request = new SegmentRequest
                    {
                        Source = input.Source,
                        StartMs = input.StartMs.Value,
                        EndMs = input.EndMs,
                        Output = input.Output ?? SegmentOutputEnum.Video,
                        Format = input.Format,
                        MaxEdge = input.MaxEdge
                    };

                    return await _Resolve().Segments.GetSegmentJsonAsync(request, token).ConfigureAwait(false);
                }));

            register("keyframe_job_get",
                "Status and progress of a video or audio job: Status (Queued, Running, Succeeded, Failed, Canceled, Interrupted), Progress {Stage, Completed, Total, Percent}, and Error.",
                JobIdSchema(),
                (args, token) => Run("keyframe_job_get", async () => (object)await _Resolve().Jobs.GetAsync(RequireJobId(args), token).ConfigureAwait(false)));

            register("keyframe_job_result",
                "The full result of a succeeded video or audio job: Results, Fields, Transcript, Properties, and Telemetry, plus Scenes for video. Fails with 409 until the job has succeeded.",
                JobIdSchema(),
                (args, token) => Run("keyframe_job_result", async () =>
                {
                    string jobId = RequireJobId(args);
                    JobResponse job = await _Resolve().Jobs.GetAsync(jobId, token).ConfigureAwait(false);
                    if (job.MediaKind == MediaKindEnum.Audio) return await _Resolve().Jobs.GetAudioResultAsync(jobId, token).ConfigureAwait(false);
                    return await _Resolve().Jobs.GetResultAsync(jobId, token).ConfigureAwait(false);
                }));

            register("keyframe_job_list",
                "List jobs, newest first.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        Status = new { type = "string", @enum = Enum.GetNames(typeof(JobStatusEnum)) },
                        PageNumber = new { type = "integer", description = "From 1, default 1." },
                        PageSize = new { type = "integer", description = "1 to 100, default 25." }
                    }
                },
                (args, token) => Run("keyframe_job_list", async () =>
                {
                    JobListInput input = Parse<JobListInput>(args);
                    JobFilter filter = new JobFilter
                    {
                        PageNumber = Math.Max(1, input.PageNumber ?? 1),
                        PageSize = Math.Clamp(input.PageSize ?? 25, 1, 100)
                    };

                    if (!String.IsNullOrWhiteSpace(input.Status))
                    {
                        JobStatusEnum status;
                        if (!Enum.TryParse<JobStatusEnum>(input.Status, true, out status)) throw new McpToolException("Unknown Status '" + input.Status + "'.");
                        filter.Status = status;
                    }

                    return await _Resolve().Jobs.ListAsync(filter, token).ConfigureAwait(false);
                }));

            register("keyframe_job_cancel",
                "Cancel a queued or running video or audio job. Fails with 409 when the job already finished.",
                JobIdSchema(),
                (args, token) => Run("keyframe_job_cancel", async () => (object)await _Resolve().Jobs.CancelAsync(RequireJobId(args), token).ConfigureAwait(false)));

            register("keyframe_endpoints_list",
                "Configured model endpoints (API keys masked) with provider availability, capabilities, and health. Use an endpoint Name in Model.Endpoint to choose it. "
                + "SupportsAudioInput marks endpoints that can listen to audio (use them in keyframe_audio_analyze Listen.Model).",
                new { type = "object", properties = new { } },
                (args, token) => Run("keyframe_endpoints_list", async () => (object)await _Resolve().Endpoints.ListAsync(token).ConfigureAwait(false)));

            register("keyframe_analytics_summary",
                "Analytics over finished analyses (requires connecting with the Keyframe admin key): totals, per media kind (Image, Video, Audio), gap-filled time "
                + "buckets, and breakdowns by model, stage, and call purpose. Every timing (analysis time, queue wait, model call time, time to first token, generation time, tokens "
                + "per second, realtime factor) has count, min, max, avg, p50, p90, p95, p99, stddev, and sum. Defaults to the last 24 hours; Bucket defaults to Minute up to "
                + "2 hours, Hour up to 7 days, otherwise Day.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        FromUtc = new { type = "string", format = "date-time", description = "Inclusive lower bound (ISO 8601). Default 24 hours before ToUtc." },
                        ToUtc = new { type = "string", format = "date-time", description = "Exclusive upper bound (ISO 8601). Default now." },
                        Bucket = new { type = "string", @enum = new[] { "Minute", "Hour", "Day" } },
                        MediaKind = new { type = "string", @enum = new[] { "Image", "Video", "Audio" } },
                        Endpoint = new { type = "string", description = "Endpoint name filter." },
                        Model = new { type = "string", description = "Model name filter." }
                    }
                },
                (args, token) => Run("keyframe_analytics_summary", async () =>
                {
                    AnalyticsSummaryInput input = Parse<AnalyticsSummaryInput>(args);
                    AnalyticsSummaryFilter filter = new AnalyticsSummaryFilter
                    {
                        FromUtc = input.FromUtc,
                        ToUtc = input.ToUtc,
                        Bucket = input.Bucket,
                        MediaKind = input.MediaKind,
                        Endpoint = input.Endpoint,
                        Model = input.Model
                    };

                    return await _Resolve().Analytics.GetSummaryAsync(filter, token).ConfigureAwait(false);
                }));

            register("keyframe_analytics_list",
                "Stored analyses, newest first (requires connecting with the Keyframe admin key). Each record has timings (AnalysisMs, QueueWaitMs, "
                + "RealtimeFactor), the endpoints and models used, model call, retry, and token counts, and stage timings. Model call attempts are not included.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        MediaKind = new { type = "string", @enum = new[] { "Image", "Video", "Audio" } },
                        Success = new { type = "boolean" },
                        FromUtc = new { type = "string", format = "date-time", description = "Inclusive lower bound on completion time (ISO 8601)." },
                        ToUtc = new { type = "string", format = "date-time", description = "Exclusive upper bound on completion time (ISO 8601)." },
                        MaxResults = new { type = "integer", description = "1 to 1000, default 50." },
                        Skip = new { type = "integer", description = "Records to skip, default 0." }
                    }
                },
                (args, token) => Run("keyframe_analytics_list", async () =>
                {
                    AnalyticsListInput input = Parse<AnalyticsListInput>(args);
                    AnalyticsFilter filter = new AnalyticsFilter
                    {
                        MediaKind = input.MediaKind,
                        Success = input.Success,
                        FromUtc = input.FromUtc,
                        ToUtc = input.ToUtc,
                        MaxResults = input.MaxResults ?? 50,
                        Skip = input.Skip ?? 0
                    };

                    return await _Resolve().Analytics.ListAnalysesAsync(filter, token).ConfigureAwait(false);
                }));
        }

        #endregion

        #region Private-Methods

        private async Task<object> Run(string tool, Func<Task<object>> action)
        {
            Stopwatch sw = Stopwatch.StartNew();
            string outcome = "success";
            try
            {
                object result = await action().ConfigureAwait(false);
                return KeyframeSerializer.Serialize(result, true);
            }
            catch (KeyframeApiException ex)
            {
                outcome = "api_error";
                string details = ex.ApiError != null && ex.ApiError.Details.Count > 0 ? " Details: " + String.Join(" ", ex.ApiError.Details) : String.Empty;
                throw new McpToolException("Keyframe returned " + ex.StatusCode + " " + (ex.Error?.ToString() ?? String.Empty) + ": " + (ex.ApiError?.Message ?? ex.Message) + details);
            }
            catch (McpToolException)
            {
                outcome = "invalid_arguments";
                throw;
            }
            catch (System.Text.Json.JsonException ex)
            {
                outcome = "invalid_arguments";
                throw new McpToolException("The arguments do not match the tool schema: " + ex.Message);
            }
            catch (ArgumentException ex)
            {
                outcome = "invalid_arguments";
                throw new McpToolException(ex.Message);
            }
            catch (OperationCanceledException)
            {
                outcome = "canceled";
                throw;
            }
            catch (Exception ex)
            {
                outcome = "error";
                _Log?.Invoke("[KeyframeTools] " + tool + " failed: " + ex.Message);
                throw new McpToolException("Keyframe could not be reached or failed: " + ex.Message);
            }
            finally
            {
                KeyValuePair<string, object?>[] tags = new KeyValuePair<string, object?>[]
                {
                    new KeyValuePair<string, object?>("tool", tool),
                    new KeyValuePair<string, object?>("outcome", outcome)
                };
                _Calls.Add(1, tags);
                _Duration.Record(sw.Elapsed.TotalSeconds, new KeyValuePair<string, object?>("tool", tool));
                _Log?.Invoke("[KeyframeTools] " + tool + " " + outcome + " in " + sw.ElapsedMilliseconds + "ms");
            }
        }

        private static T Parse<T>(RpcParameters? args) where T : class, new()
        {
            if (args == null || !args.HasValue || String.IsNullOrWhiteSpace(args.RawJson)) return new T();
            return KeyframeSerializer.Deserialize<T>(args.RawJson) ?? new T();
        }

        private static string RequireJobId(RpcParameters? args)
        {
            JobIdInput input = Parse<JobIdInput>(args);
            if (String.IsNullOrWhiteSpace(input.JobId)) throw new McpToolException("JobId is required.");
            return input.JobId;
        }

        private static void ApplyFunctions(SummarizeSpec target, ExtractSpec extract, SummarizeSpec? summarize, List<FieldSpec>? fields, ExtractModeEnum? mode, bool defaultSummary)
        {
            bool hasFields = fields != null && fields.Count > 0;
            if (summarize != null)
            {
                target.Enable = summarize.Enable;
                target.Key = summarize.Key;
                target.MaxWords = summarize.MaxWords;
                target.Style = summarize.Style;
                target.Instructions = summarize.Instructions;
            }
            else if (!hasFields && defaultSummary)
            {
                target.Enable = true;
            }

            if (hasFields)
            {
                extract.Enable = true;
                extract.Fields = fields!;
                if (mode != null) extract.Mode = mode.Value;
            }
        }

        private static object ToggleSchema(string description)
        {
            return new
            {
                type = "object",
                description = description,
                properties = new { Enable = new { type = "boolean", description = "Default false." } }
            };
        }

        private static object OcrSchema(bool video)
        {
            return new
            {
                type = "object",
                description = video
                    ? "Read on-screen text with Tesseract: timestamped entries with StartMs and EndMs, merged while the text stays the same. SampleIntervalMs (default 1000) and MaxFrames (default 300) bound the work."
                    : "Read text with Tesseract: lines with confidence and bounding boxes.",
                properties = new
                {
                    Enable = new { type = "boolean", description = "Default false." },
                    Languages = new { type = "array", items = new { type = "string" }, description = "Tesseract codes such as eng or deu; each must be installed on the server." },
                    MinConfidence = new { type = "number", description = "0 to 100, default 50." },
                    SampleIntervalMs = new { type = "integer", description = "Video only, 100 to 600000, default 1000." },
                    MaxFrames = new { type = "integer", description = "Video only, 1 to 5000, default 300." },
                    Context = ToggleSchema("Also give the text to the models as evidence for Summarize and Fields.")
                }
            };
        }

        private static object MediaSchema(string description)
        {
            return new
            {
                type = "object",
                description = description + " Supply Url (preferred) or base64 Data.",
                properties = new
                {
                    Url = new { type = "string", description = "Public HTTP or HTTPS URL. Private-network URLs are refused by default." },
                    Data = new { type = "string", description = "Base64 bytes." },
                    MediaType = new { type = "string", description = "Optional MIME type." }
                }
            };
        }

        private static object ContextSchema()
        {
            return new
            {
                description = "Background applied to every prompt: a string, an array of strings, or an array of {Label, Text} objects. At most 50 items.",
                oneOf = new object[]
                {
                    new { type = "string" },
                    new
                    {
                        type = "array",
                        items = new
                        {
                            oneOf = new object[]
                            {
                                new { type = "string" },
                                new { type = "object", properties = new { Label = new { type = "string" }, Text = new { type = "string" } }, required = new[] { "Text" } }
                            }
                        }
                    }
                }
            };
        }

        private static object SummarizeSchema()
        {
            return new
            {
                type = "object",
                properties = new
                {
                    Enable = new { type = "boolean" },
                    Key = new { type = "string", description = "Result key, default Summary." },
                    MaxWords = new { type = "integer", description = "5 to 2000, default 100." },
                    Style = new { type = "string", @enum = new[] { "Paragraph", "Bullets", "Caption" } },
                    Instructions = new { type = "string" }
                }
            };
        }

        private static object FieldsSchema()
        {
            return new
            {
                type = "array",
                description = "Fields to extract.",
                items = new
                {
                    type = "object",
                    properties = new
                    {
                        Key = new { type = "string", description = "1 to 64 characters: letters, digits, underscore, hyphen, period." },
                        Type = new { type = "string", @enum = new[] { "Boolean", "String", "Integer", "Number", "Enum", "StringList", "Object" } },
                        Prompt = new { type = "string" },
                        Options = new { type = "array", items = new { type = "string" }, description = "Required for Enum." },
                        Minimum = new { type = "number" },
                        Maximum = new { type = "number" },
                        MaxLength = new { type = "integer" },
                        MaxItems = new { type = "integer" },
                        Required = new { type = "boolean" }
                    },
                    required = new[] { "Key", "Type", "Prompt" }
                }
            };
        }

        private static object RenditionSchema()
        {
            return new
            {
                type = "object",
                description = "Quality of the audio sent to the model; omitted members use the server defaults (mono mp3, 16 kHz, 64 kbps).",
                properties = new
                {
                    Format = new { type = "string", @enum = new[] { "Mp3", "Wav", "Flac" }, description = "OpenAiCompatible endpoints accept only Mp3 and Wav." },
                    SampleRate = new { type = "integer", description = "8000 to 48000." },
                    Channels = new { type = "integer", description = "1 or 2." },
                    BitrateKbps = new { type = "integer", description = "16 to 320, Mp3 only." }
                }
            };
        }

        private static object ModelSchema()
        {
            return new
            {
                type = "object",
                description = "Endpoint (a Name from keyframe_endpoints_list) and optional model Name override.",
                properties = new
                {
                    Endpoint = new { type = "string" },
                    Name = new { type = "string" }
                }
            };
        }

        private static object JobIdSchema()
        {
            return new
            {
                type = "object",
                properties = new { JobId = new { type = "string", description = "Job identifier (kfj_ prefix)." } },
                required = new[] { "JobId" }
            };
        }

        #endregion
    }
}
