namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using Keyframe.Core.Analysis;
    using Keyframe.Core.Enums;
    using Keyframe.Core.Exceptions;
    using Keyframe.Core.Inference;
    using Keyframe.Core.Inference.Polyvox;
    using Keyframe.Core.Requests;
    using Keyframe.Core.Responses;
    using Keyframe.Core.Settings;
    using Touchstone.Core;

    /// <summary>
    /// Speaker labels and the Polyvox transcription provider.
    /// </summary>
    public static class SpeakerSuite
    {
        private const string Id = "Speakers";
        private const string Reply = "{\"segments\":[{\"start\":0.25,\"end\":1.5,\"len\":1.25,\"text\":\" Hello. \",\"speaker\":\"SPEAKER_00\"},"
            + "{\"start\":1.5,\"end\":3.0004,\"text\":\"Hi.\",\"speaker\":\"SPEAKER_01\"},{\"start\":3,\"end\":4,\"text\":\"Who?\",\"speaker\":\"UNKNOWN\"}],"
            + "\"language\":\"en\",\"metadata\":{\"asr_model\":\"parakeet\"},\"segment_count\":3}";

        /// <summary>
        /// Build the suite.
        /// </summary>
        /// <returns>Suite.</returns>
        public static TestSuiteDescriptor Create()
        {
            string? skip = TestEnvironment.FfmpegSkipReason;
            return new TestSuiteDescriptor(Id, "Speaker labels", new[]
            {
                new TestCaseDescriptor(Id, "Polyvox", "The multipart contract, seconds, UNKNOWN, ignored options, and the bearer token", async ct =>
                {
                    using (StubProviderServer stub = new StubProviderServer { PolyvoxReply = n => Reply })
                    using (PolyvoxTranscriptionClient client = new PolyvoxTranscriptionClient(Endpoint(stub)))
                    {
                        TranscriptionResponse r = await client.TranscribeAsync(new TranscriptionRequest { Audio = new byte[] { 1, 2, 3 }, FileName = "a.flac", MediaType = "audio/flac", Diarize = true, Language = "en" }, ct).ConfigureAwait(false);
                        Check.True(r.Success, "success: " + r.Error);
                        Check.Equal("250-1500:SPEAKER_00,1500-3000:SPEAKER_01,3000-4000:", String.Join(",", r.Segments.Select(s => s.StartMs + "-" + s.EndMs + ":" + s.Speaker)), "segments");
                        Check.True(r.Text == "Hello. Hi. Who?" && r.Language == "en" && r.Model == "parakeet", "text, language, model");
                        Check.True(r.Warnings.Count == 1 && r.Warnings[0].Contains("Language"), "ignored option reported");
                        StubRequest sent = stub.Requests[0];
                        Check.True(sent.Path == "/transcribe" && sent.ContentType!.StartsWith("multipart/form-data", StringComparison.Ordinal) && sent.Authorization == "Bearer secret", "request");
                        Check.True(System.Text.RegularExpressions.Regex.IsMatch(sent.Body, "name=\"?diarization\"?\r\n[^-]*true") && sent.Body.Contains("filename=") && sent.Body.Contains("json"), "form fields");
                    }
                }, new[] { "fast" }),

                new TestCaseDescriptor(Id, "PolyvoxFailures", "Busy is retryable, a deadline is not, and a malformed body is an error", async ct =>
                {
                    using (StubProviderServer stub = new StubProviderServer())
                    using (PolyvoxTranscriptionClient client = new PolyvoxTranscriptionClient(Endpoint(stub)))
                    {
                        TranscriptionRequest request = new TranscriptionRequest { Audio = new byte[] { 1 } };
                        foreach (int status in new[] { 400, 401, 413, 422, 504, 503 })
                        {
                            stub.StatusCode = status;
                            TranscriptionResponse failed = await client.TranscribeAsync(request, ct).ConfigureAwait(false);
                            Check.True(!failed.Success && failed.StatusCode == status && failed.Retryable == (status == 503) && failed.Error!.Contains("stub status"), "status " + status);
                        }

                        stub.StatusCode = 200;
                        foreach (string body in new[] { "not json", "{}", "null", "[]" })
                        {
                            stub.PolyvoxReply = n => body;
                            TranscriptionResponse bad = await client.TranscribeAsync(request, ct).ConfigureAwait(false);
                            Check.True(!bad.Success && !bad.Retryable && bad.Error != null, "body " + body);
                        }
                    }

                    Check.Throws<ArgumentException>(() => new PolyvoxTranscriptionClient(new EndpointSettings { Name = "x", Endpoint = "file:///etc" }), "scheme");
                    InferenceClientFactory factory = new InferenceClientFactory(() => new InferenceSettings());
                    Check.True(factory.IsProviderAvailable(new EndpointSettings { Provider = ProviderTypeEnum.Polyvox, Kind = EndpointKindEnum.Transcription })
                        && !factory.IsProviderAvailable(new EndpointSettings { Provider = ProviderTypeEnum.Polyvox, Kind = EndpointKindEnum.Completion }), "transcription only");
                }, new[] { "fast" }),

                new TestCaseDescriptor(Id, "ModelText", "Text for models names speakers by turn, and stays plain without labels", ct =>
                {
                    TranscriptResult t = new TranscriptResult { Text = "plain" };
                    t.Segments.Add(new TranscriptSegmentResult { StartMs = 0, EndMs = 1000, Text = "One.", Speaker = "SPEAKER_00" });
                    t.Segments.Add(new TranscriptSegmentResult { StartMs = 1000, EndMs = 2000, Text = "Two.", Speaker = "SPEAKER_00" });
                    t.Segments.Add(new TranscriptSegmentResult { StartMs = 2000, EndMs = 3000, Text = "Three." });
                    Check.Equal("plain", TranscriptSlicer.ForModel(t), "unlabeled transcript is untouched");
                    t.SpeakerScope = SpeakerScopeEnum.Recording;
                    Check.True(TranscriptSlicer.ForModel(t).EndsWith("\nSPEAKER_00: One. Two.\nUnknown speaker: Three.", StringComparison.Ordinal), "turns: " + TranscriptSlicer.ForModel(t));
                    Check.True(!TranscriptSlicer.ForModel(t, 0, 1000).Contains("Two."), "window");
                    return Task.CompletedTask;
                }, new[] { "fast" }),

                new TestCaseDescriptor(Id, "WholeFile", "Diarized audio longer than a normal chunk is sent in one request and labels reach the model", async ct =>
                {
                    KeyframeSettings settings = TestEnvironment.CreateSettings();
                    settings.Media.TranscriptionChunkSeconds = 30;
                    using (StubProviderServer stub = new StubProviderServer { PolyvoxReply = n => Reply })
                    using (AnalysisServices services = new AnalysisServices(() => settings))
                    {
                        settings.Inference.Endpoints.Add(Endpoint(stub));
                        settings.Inference.Endpoints.Add(new EndpointSettings { Name = "text", Provider = ProviderTypeEnum.OpenAiCompatible, Kind = EndpointKindEnum.Completion, Endpoint = stub.BaseUrl, Model = "m" });
                        AudioAnalysisRequest request = await RequestAsync(ct).ConfigureAwait(false);
                        request.Functions.Transcribe.Endpoint = "polyvox";
                        request.Functions.Transcribe.Diarize.Enable = true;
                        request.TextModel = new ModelSelection { Endpoint = "text" };
                        AudioAnalysisResponse response = await new AudioAnalyzer(services).AnalyzeAsync(request, null, null, ct).ConfigureAwait(false);
                        Check.True(response.Success, "success: " + String.Join(" ", response.Errors));
                        Check.Equal(1, stub.Requests.Count(r => r.Path == "/transcribe"), "one upload for 96 seconds");
                        Check.True(response.Transcript!.SpeakerScope == SpeakerScopeEnum.Recording && response.Transcript.Segments[0].Speaker == "SPEAKER_00" && response.Transcript.Segments[2].Speaker == null, "labels");
                        Check.Equal("Hello. Hi. Who?", response.Transcript.Text, "plain text");
                        Check.True(stub.Requests.Any(r => r.Path.EndsWith("/chat/completions", StringComparison.Ordinal) && r.Body.Contains("SPEAKER_01: Hi.")), "labels given to the model");
                    }
                }, new[] { "ffmpeg" }, skip),

                new TestCaseDescriptor(Id, "Limits", "Over the provider's limit, parts get separate labels and a warning", async ct =>
                {
                    KeyframeSettings settings = TestEnvironment.CreateSettings();
                    using (AnalysisServices services = new AnalysisServices(() => settings))
                    {
                        settings.Inference.Endpoints.First(e => e.Name == "mock-stt").MaxAudioSeconds = 40;
                        AudioAnalysisRequest request = await RequestAsync(ct).ConfigureAwait(false);
                        request.Functions.Transcribe.Diarize.Enable = true;
                        AudioAnalysisResponse response = await new AudioAnalyzer(services).AnalyzeAsync(request, null, null, ct).ConfigureAwait(false);
                        Check.Equal((SpeakerScopeEnum?)SpeakerScopeEnum.Chunk, response.Transcript!.SpeakerScope, "scope");
                        List<string> labels = response.Transcript.Segments.Select(s => s.Speaker!).Distinct().ToList();
                        Check.True(labels.Contains("CHUNK_01/SPEAKER_00") && labels.Contains("CHUNK_03/SPEAKER_01"), "labels: " + String.Join(",", labels));
                        Check.True(response.Warnings.Any(w => w.Contains("comparable only within a part")), "warning");

                        request.Functions.Transcribe.Diarize.Enable = false;
                        response = await new AudioAnalyzer(services).AnalyzeAsync(request, null, null, ct).ConfigureAwait(false);
                        Check.True(response.Transcript!.SpeakerScope == null && response.Transcript.Segments.All(s => s.Speaker == null), "no labels unless asked");
                    }

                    MockTranscriptionClient limited = new MockTranscriptionClient("m", "m", 7200);
                    Check.Equal(3601, TranscriptionRunner.DiarizedChunkSeconds(limited, 3600000), "whole recording");
                    Check.Equal(7200, TranscriptionRunner.DiarizedChunkSeconds(limited, 7200001), "duration limit");
                    using (PolyvoxTranscriptionClient small = new PolyvoxTranscriptionClient(new EndpointSettings { Name = "p", Endpoint = "http://127.0.0.1:1", MaxUploadBytes = 1048576 }))
                    {
                        Check.True(TranscriptionRunner.DiarizedChunkSeconds(small, 600000) <= 30, "upload limit");
                    }
                }, new[] { "ffmpeg" }, skip),

                new TestCaseDescriptor(Id, "Unsupported", "A provider without speaker labels transcribes normally and says so", async ct =>
                {
                    KeyframeSettings settings = TestEnvironment.CreateSettings();
                    using (StubProviderServer stub = new StubProviderServer())
                    using (AnalysisServices services = new AnalysisServices(() => settings))
                    {
                        settings.Inference.Endpoints.Add(new EndpointSettings { Name = "whisper", Provider = ProviderTypeEnum.OpenAiCompatible, Kind = EndpointKindEnum.Transcription, Endpoint = stub.BaseUrl, Model = "w" });
                        AudioAnalysisRequest request = await RequestAsync(ct).ConfigureAwait(false);
                        request.Functions.Transcribe.Endpoint = "whisper";
                        request.Functions.Transcribe.Diarize.Enable = true;
                        AudioAnalysisResponse response = await new AudioAnalyzer(services).AnalyzeAsync(request, null, null, ct).ConfigureAwait(false);
                        Check.True(response.Transcript!.SpeakerScope == null && response.Transcript.Text.Contains("hello"), "transcript without labels");
                        Check.True(response.Warnings.Any(w => w.Contains("cannot label speakers")), "warning");
                    }
                }, new[] { "ffmpeg" }, skip)
            });
        }

        private static EndpointSettings Endpoint(StubProviderServer stub)
        {
            return new EndpointSettings { Name = "polyvox", Provider = ProviderTypeEnum.Polyvox, Kind = EndpointKindEnum.Transcription, Endpoint = stub.RootUrl, ApiKey = "secret", MaxConcurrentRequests = 1 };
        }

        private static async Task<AudioAnalysisRequest> RequestAsync(System.Threading.CancellationToken token)
        {
            string path = await TestEnvironment.TonesWithSilencesAsync(token).ConfigureAwait(false);
            AudioAnalysisRequest request = new AudioAnalysisRequest { Audio = new MediaSource { Data = await TestEnvironment.Base64Async(path, token).ConfigureAwait(false) } };
            request.Listen.Enable = false;
            return request;
        }
    }
}
