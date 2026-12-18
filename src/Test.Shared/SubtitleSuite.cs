namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using Keyframe.Core.Analysis;
    using Keyframe.Core.Enums;
    using Keyframe.Core.Media;
    using Keyframe.Core.Requests;
    using Keyframe.Core.Responses;
    using Keyframe.Core.Settings;
    using Touchstone.Core;

    /// <summary>
    /// Chapters, embedded subtitle tracks, and subtitle tracks as transcripts.
    /// </summary>
    public static class SubtitleSuite
    {
        private const string Id = "Subtitles";

        /// <summary>
        /// Build the suite.
        /// </summary>
        /// <returns>Suite.</returns>
        public static TestSuiteDescriptor Create()
        {
            string? skip = TestEnvironment.FfmpegSkipReason;
            return new TestSuiteDescriptor(Id, "Subtitles and chapters", new[]
            {
                new TestCaseDescriptor(Id, "ParseSrt", "Cues are parsed, markup is removed, and unreadable or empty cues are skipped", ct =>
                {
                    string srt = "\uFEFF0\r\nnot a time\r\nlost\r\n\r\n1\r\n00:00:01,000 --> 00:00:02,500\r\n<b>Hi</b> {\\an8}there\r\n\r\n2\r\n00:00:03,000 --> 00:00:04,000\r\n\r\n3\r\n01:00:00,250 --> 01:00:01,000\r\nLate\r\n";
                    List<TranscriptSegmentResult> cues = SubtitleExtractor.ParseSrt(srt);
                    Check.Equal(2, cues.Count, "cues");
                    Check.True(cues[0].Text == "Hi there" && cues[0].StartMs == 1000 && cues[0].EndMs == 2500, "first: " + cues[0].Text);
                    Check.Equal(3600250L, cues[1].StartMs, "hours");
                    Check.Equal(0, SubtitleExtractor.ParseSrt(null).Count, "null");
                    return Task.CompletedTask;
                }, new[] { "fast" }),

                new TestCaseDescriptor(Id, "Ranking", "Language first, then default, never forced or image-based tracks", ct =>
                {
                    List<SubtitleTrackInfo> tracks = new List<SubtitleTrackInfo>
                    {
                        new SubtitleTrackInfo { Index = 0, Language = "fra", TextBased = true, Forced = true },
                        new SubtitleTrackInfo { Index = 1, Language = "eng", TextBased = false, Default = true },
                        new SubtitleTrackInfo { Index = 2, Language = "deu", TextBased = true, Default = true },
                        new SubtitleTrackInfo { Index = 3, Language = "eng", TextBased = true }
                    };
                    Check.Equal(3, SubtitleExtractor.RankForTranscript(tracks, "en")[0].Index, "requested language");
                    Check.Equal(2, SubtitleExtractor.RankForTranscript(tracks, null)[0].Index, "default track");
                    Check.True(SubtitleExtractor.RankForTranscript(tracks, null).All(t => t.Index >= 2), "unsuitable tracks excluded");
                    Check.True(!SubtitleExtractor.RankForTranscript(tracks, "ja").Any(), "a different language is not suitable");
                    return Task.CompletedTask;
                }, new[] { "fast" }),

                new TestCaseDescriptor(Id, "Extract", "Chapters and tracks are listed, text is extracted, PGS and VobSub are reported but not extracted", async ct =>
                {
                    KeyframeSettings settings = TestEnvironment.CreateSettings();
                    using (AnalysisServices services = new AnalysisServices(() => settings))
                    {
                        VideoAnalysisRequest request = await RequestAsync(ct).ConfigureAwait(false);
                        request.Functions.Subtitles.Enable = true;
                        settings.Inference.DefaultVision = null;
                        VideoAnalysisResponse response = await new VideoAnalyzer(services).AnalyzeAsync(request, null, null, ct).ConfigureAwait(false);
                        Check.True(response.Success, "success: " + String.Join(" ", response.Errors));

                        List<ChapterInfo> chapters = response.Properties!.Chapters;
                        Check.True(chapters.Count == 2 && chapters[0].Title == "Opening" && chapters[1].Title == null && chapters[1].StartMs == 5000, "chapters");
                        Check.Equal(4, response.Properties.SubtitleTracks.Count, "tracks");

                        List<SubtitleTrackResult> tracks = response.Subtitles!;
                        Check.True(tracks[0].Track.Language == "eng" && tracks[0].Track.Title == "English" && tracks[0].Track.Default && !tracks[0].Track.Forced, "english flags");
                        Check.Equal("Good morning.|The train\nleaves at nine.", String.Join("|", tracks[0].Segments.Select(s => s.Text)), "segments");
                        // ffmpeg 6.1 counts from the AAC priming samples, which puts every time up to one audio frame later.
                        long[] expectedTimes = new long[] { 1000, 2500, 3000, 5250 };
                        long[] actualTimes = tracks[0].Segments.SelectMany(s => new long[] { s.StartMs, s.EndMs }).ToArray();
                        for (int i = 0; i < expectedTimes.Length; i++)
                            Check.True(Math.Abs(actualTimes[i] - expectedTimes[i]) <= 50, "segment time " + expectedTimes[i] + " was " + actualTimes[i]);
                        Check.True(tracks[1].Track.Forced && tracks[1].Extracted, "forced track");
                        foreach (SubtitleTrackResult image in tracks.Skip(2))
                            Check.True(!image.Extracted && image.Reason == SubtitleSkipReasonEnum.ImageBased && !image.Track.TextBased && image.Segments.Count == 0, "image-based " + image.Track.Codec);
                        Check.True(response.Telemetry.ModelCalls.Count == 0, "no model calls");
                    }
                }, new[] { "ffmpeg" }, skip),

                new TestCaseDescriptor(Id, "AsTranscript", "A subtitle track replaces speech-to-text and the source is stated; otherwise speech-to-text runs with a warning", async ct =>
                {
                    KeyframeSettings settings = TestEnvironment.CreateSettings();
                    settings.Inference.DefaultTranscription = null;
                    using (AnalysisServices services = new AnalysisServices(() => settings))
                    {
                        VideoAnalyzer analyzer = new VideoAnalyzer(services);
                        VideoAnalysisRequest request = await RequestAsync(ct).ConfigureAwait(false);
                        request.Functions.Transcribe.Enable = true;
                        request.Functions.Transcribe.Subtitles.Enable = true;
                        analyzer.Preflight(request);
                        VideoAnalysisResponse response = await analyzer.AnalyzeAsync(request, null, null, ct).ConfigureAwait(false);
                        Check.True(response.Success, "success: " + String.Join(" ", response.Errors));
                        Check.True(response.Transcript!.Source == TranscriptSourceEnum.SubtitleTrack && response.Transcript.SubtitleTrack!.Index == 0, "source");
                        Check.Equal("Good morning. The train leaves at nine.", response.Transcript.Text, "text");
                        Check.True(response.Telemetry.ModelCalls.Count == 0, "speech-to-text not called");

                        settings.Inference.DefaultTranscription = "mock-stt";
                        request.Functions.Transcribe.Language = "ja";
                        response = await analyzer.AnalyzeAsync(request, null, null, ct).ConfigureAwait(false);
                        Check.Equal(TranscriptSourceEnum.SpeechToText, response.Transcript!.Source, "fallback source");
                        Check.True(response.Warnings.Any(w => w.Contains("No suitable subtitle track")), "fallback warning");

                        settings.Inference.DefaultTranscription = null;
                        response = await analyzer.AnalyzeAsync(request, null, null, ct).ConfigureAwait(false);
                        Check.True(response.Transcript == null && response.Errors.Any(e => e.StartsWith("Transcribe: ", StringComparison.Ordinal)), "no track and no endpoint is an error");
                    }
                }, new[] { "ffmpeg" }, skip)
            });
        }

        private static async Task<VideoAnalysisRequest> RequestAsync(System.Threading.CancellationToken token)
        {
            string path = await TestEnvironment.SubtitledVideoAsync(token).ConfigureAwait(false);
            return new VideoAnalysisRequest { Video = new MediaSource { Data = await TestEnvironment.Base64Async(path, token).ConfigureAwait(false) } };
        }
    }
}
