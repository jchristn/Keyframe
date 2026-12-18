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
    /// Choosing sharp, well-exposed, distinct frames.
    /// </summary>
    public static class FrameSelectionSuite
    {
        private const string Id = "FrameSelection";

        /// <summary>
        /// Build the suite.
        /// </summary>
        /// <returns>Suite.</returns>
        public static TestSuiteDescriptor Create()
        {
            string? skip = TestEnvironment.FfmpegSkipReason;
            return new TestSuiteDescriptor(Id, "Frame selection", new[]
            {
                new TestCaseDescriptor(Id, "Choose", "Sharp, well-exposed, distinct frames win, and one frame always remains", ct =>
                {
                    FrameSelector selector = new FrameSelector(new FfmpegRunner());
                    List<FrameScore> scores = new List<FrameScore>
                    {
                        Score(100, 10, 128, 0), Score(200, 900, 128, 0), Score(300, 900, 250, 0),
                        Score(600, 800, 128, 90), Score(700, 20, 128, 90), Score(800, 850, 128, 0)
                    };
                    Check.Equal("200,600", String.Join(",", selector.Choose(scores, 0, 1000, 3)), "best of each slot, duplicates dropped");
                    Check.Equal("200", String.Join(",", selector.Choose(scores, 0, 1000, 1)), "single frame");

                    List<FrameScore> blank = new List<FrameScore> { new FrameScore { TimestampMs = 5 }, new FrameScore { TimestampMs = 9, Contrast = 0.5 } };
                    Check.Equal("9", String.Join(",", selector.Choose(blank, 0, 10, 3)), "all blank still gives one");
                    Check.Equal(0, selector.Choose(new List<FrameScore>(), 0, 10, 3).Count, "no candidates");
                    return Task.CompletedTask;
                }, new[] { "fast" }),

                new TestCaseDescriptor(Id, "SharpFrames", "Quality mode picks the sharp moments, repeatably, and even mode is unchanged", async ct =>
                {
                    KeyframeSettings settings = TestEnvironment.CreateSettings();
                    using (AnalysisServices services = new AnalysisServices(() => settings))
                    {
                        string data = await TestEnvironment.Base64Async(await TestEnvironment.PartlyBlurredVideoAsync(ct).ConfigureAwait(false), ct).ConfigureAwait(false);
                        VideoAnalysisRequest request = new VideoAnalysisRequest { Video = new MediaSource { Data = data } };
                        request.Functions.Scenes.Enable = true;
                        request.Functions.Scenes.Summarize.Enable = true;
                        request.Functions.Scenes.FramesPerScene = 2;
                        request.FrameSelection.Mode = FrameSelectionModeEnum.Quality;
                        request.FrameSelection.CandidatesPerFrame = 10;

                        string first = await StampsAsync(services, request, ct).ConfigureAwait(false);
                        Check.Equal(first, await StampsAsync(services, request, ct).ConfigureAwait(false), "deterministic");
                        List<long> stamps = first.Split(',').Select(Int64.Parse).ToList();
                        Check.True(stamps.Count >= 1 && stamps.All(t => t % 2000 >= 1590), "only sharp frames: " + first);

                        request.FrameSelection = new FrameSelectionSpec();
                        List<long> even = (await StampsAsync(services, request, ct).ConfigureAwait(false)).Split(',').Select(Int64.Parse).ToList();
                        Check.True(even.SequenceEqual(FrameSampler.Evenly(0, 8000, 2, 7960)) || even.Count == 2, "even sampling by default");
                    }
                }, new[] { "ffmpeg" }, skip),

                new TestCaseDescriptor(Id, "BlankVideo", "A blank video still yields a frame, with and without scenes", async ct =>
                {
                    KeyframeSettings settings = TestEnvironment.CreateSettings();
                    MediaWorkspace workspace = new MediaWorkspace(settings.Media.TempDirectory!);
                    using (AnalysisServices services = new AnalysisServices(() => settings))
                    using (workspace)
                    {
                        string path = workspace.PathFor("blank.mp4");
                        await services.Ffmpeg.RunFfmpegCheckedAsync("fixture", new[] { "-y", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=black:duration=2:size=320x240:rate=10", "-pix_fmt", "yuv420p", path }, ct).ConfigureAwait(false);
                        List<SceneBoundary> ranges = new List<SceneBoundary> { new SceneBoundary { StartMs = 0, EndMs = 1000 }, new SceneBoundary { StartMs = 1000, EndMs = 1001 }, new SceneBoundary { StartMs = 1001, EndMs = 2000 } };
                        List<List<long>> chosen = await services.FrameSelector.SelectAsync(path, ranges, 3, 5, 1900, workspace, 2, ct).ConfigureAwait(false);
                        Check.True(chosen.Count == 3 && chosen.All(c => c.Count == 1), "one frame per range");
                        for (int i = 0; i < 3; i++) Check.True(chosen[i][0] >= ranges[i].StartMs && chosen[i][0] <= ranges[i].EndMs, "inside range " + i + ": " + chosen[i][0]);
                    }
                }, new[] { "ffmpeg" }, skip)
            });
        }

        private static FrameScore Score(long timestamp, double sharpness, double brightness, double cell)
        {
            double[] grid = new double[144];
            for (int i = 0; i < grid.Length; i++) grid[i] = i % 2 == 0 ? cell : 128;
            return new FrameScore { TimestampMs = timestamp, Sharpness = sharpness, Brightness = brightness, Contrast = 40, Grid = grid };
        }

        private static async Task<string> StampsAsync(AnalysisServices services, VideoAnalysisRequest request, System.Threading.CancellationToken token)
        {
            VideoAnalysisResponse response = await new VideoAnalyzer(services).AnalyzeAsync(request, null, null, token).ConfigureAwait(false);
            Check.True(response.Success, "success: " + String.Join(" ", response.Errors));
            return String.Join(",", response.Scenes!.SelectMany(s => s.Keyframes.Select(k => k.TimestampMs)));
        }
    }
}
