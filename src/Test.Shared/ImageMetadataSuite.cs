namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Threading;
    using System.Threading.Tasks;
    using Keyframe.Core.Analysis;
    using Keyframe.Core.Media;
    using Keyframe.Core.Models;
    using Keyframe.Core.Requests;
    using Keyframe.Core.Responses;
    using Keyframe.Core.Settings;
    using Keyframe.Server.Classes;
    using Touchstone.Core;

    /// <summary>
    /// EXIF, IPTC, and XMP reading, malformed metadata, rotation, and location privacy.
    /// </summary>
    public static class ImageMetadataSuite
    {
        private const string Id = "ImageMetadata";

        /// <summary>
        /// Build the suite.
        /// </summary>
        /// <returns>Suite.</returns>
        public static TestSuiteDescriptor Create()
        {
            string? skip = TestEnvironment.FfmpegSkipReason;
            return new TestSuiteDescriptor(Id, "Image metadata", new[]
            {
                new TestCaseDescriptor(Id, "Formats", "EXIF is read from JPEG, PNG, TIFF, WebP, and HEIC", async ct =>
                {
                    byte[] exif = ImageBuilder.Exif(6);
                    Dictionary<string, byte[]> files = new Dictionary<string, byte[]>
                    {
                        { "jpeg", ImageBuilder.Jpeg(await BytesAsync(TestEnvironment.JpegAsync(ct), ct).ConfigureAwait(false), exif) },
                        { "png", ImageBuilder.Png(await BytesAsync(TestEnvironment.PngAsync(ct), ct).ConfigureAwait(false), exif) },
                        { "tiff", ImageBuilder.Exif(6, true, 64) },
                        { "webp", ImageBuilder.Webp(exif) },
                        { "heic", Convert.FromBase64String(TestEnvironment.ReadData("Images/photo-heic.txt").Replace("\n", String.Empty)) }
                    };

                    foreach (KeyValuePair<string, byte[]> file in files)
                    {
                        ImageMetadata? m = await ReadAsync(file.Value, ct).ConfigureAwait(false);
                        Check.True(m != null, file.Key + " has metadata");
                        Check.Equal("2024-05-06T07:08:09.250+02:00", m!.CaptureTime, file.Key + " capture time");
                        Check.True(m.CaptureOffset == "+02:00" && m.CameraMake == "Contoso" && m.CameraModel == "Camera One" && m.LensModel == "Contoso 35mm", file.Key + " camera");
                        Check.True(m.Orientation == 6 && m.Creator == "Exif Artist" && m.Copyright == "Exif Copyright", file.Key + " orientation and credits");
                        Check.True(m.Gps != null && Math.Abs(m.Gps.Latitude - 37.7749) < 0.0001 && Math.Abs(m.Gps.Longitude + 122.4194) < 0.0001 && m.Gps.AltitudeMeters == 16.5, file.Key + " position");
                        Check.True(m.Tags.Count > 3 && !m.Tags.Keys.Any(k => k.Contains("GPS", StringComparison.OrdinalIgnoreCase)), file.Key + " raw tags without location");
                        Check.Equal(0, m.Warnings.Count, file.Key + " warnings: " + String.Join(" ", m.Warnings));
                    }
                }, new[] { "ffmpeg" }, skip),

                new TestCaseDescriptor(Id, "Precedence", "XMP wins over IPTC for descriptions, and keywords merge", async ct =>
                {
                    byte[] jpeg = await BytesAsync(TestEnvironment.JpegAsync(ct), ct).ConfigureAwait(false);
                    byte[] iptc = ImageBuilder.Iptc("5=IPTC title", "120=IPTC caption", "80=IPTC Author", "116=IPTC rights", "25=harbor", "25=Night");
                    ImageMetadata both = (await ReadAsync(ImageBuilder.Jpeg(jpeg, ImageBuilder.Exif(1, false), ImageBuilder.Xmp(
                        "<dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">XMP title</rdf:li></rdf:Alt></dc:title>"
                        + "<dc:subject><rdf:Bag><rdf:li>night</rdf:li><rdf:li>boats</rdf:li></rdf:Bag></dc:subject>"
                        + "<dc:creator><rdf:Seq><rdf:li>Ada</rdf:li><rdf:li>Lin</rdf:li></rdf:Seq></dc:creator>"), iptc), ct).ConfigureAwait(false))!;
                    Check.Equal("XMP title", both.Title, "title");
                    Check.Equal("IPTC caption", both.Caption, "caption falls through to IPTC");
                    Check.Equal("Ada; Lin", both.Creator, "creators");
                    Check.Equal("IPTC rights", both.Copyright, "copyright");
                    Check.Equal("night,boats,harbor", String.Join(",", both.Keywords), "keywords");
                    Check.True(both.Gps == null, "no position");

                    ImageMetadata xmpGps = (await ReadAsync(ImageBuilder.Jpeg(jpeg, null, ImageBuilder.Xmp("<exif:GPSLatitude>48,51.5N</exif:GPSLatitude><exif:GPSLongitude>2,21,3E</exif:GPSLongitude>")), ct).ConfigureAwait(false))!;
                    Check.True(xmpGps.Gps != null && Math.Abs(xmpGps.Gps.Latitude - 48.858333) < 0.0001 && Math.Abs(xmpGps.Gps.Longitude - 2.350833) < 0.0001, "XMP position");
                    Check.True(!xmpGps.Tags.Any(t => t.Key.Contains("GPS") || t.Value.Contains("51.5N")), "XMP position not in raw tags");
                    Check.True(await ReadAsync(jpeg, ct).ConfigureAwait(false) == null, "no metadata gives null");
                }, new[] { "ffmpeg" }, skip),

                new TestCaseDescriptor(Id, "Malformed", "Damaged metadata warns and never throws; limits hold", async ct =>
                {
                    byte[] jpeg = await BytesAsync(TestEnvironment.JpegAsync(ct), ct).ConfigureAwait(false);
                    byte[] exif = ImageBuilder.Exif(6);
                    for (int cut = 4; cut < exif.Length; cut += 7) await ReadAsync(ImageBuilder.Jpeg(jpeg, exif.AsSpan(0, cut).ToArray()), ct).ConfigureAwait(false);

                    Random random = new Random(7);
                    for (int round = 0; round < 200; round++)
                    {
                        byte[] damaged = (byte[])exif.Clone();
                        for (int i = 0; i < 12; i++) damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
                        await ReadAsync(ImageBuilder.Jpeg(jpeg, damaged), ct).ConfigureAwait(false);
                    }

                    ImageMetadata broken = (await ReadAsync(ImageBuilder.Jpeg(jpeg, exif.AsSpan(0, 60).ToArray(), "<x:xmpmeta><broken"), ct).ConfigureAwait(false))!;
                    Check.True(broken.Warnings.Count > 0, "damage is reported");
                    ImageMetadata values = (await ReadAsync(ImageBuilder.Jpeg(jpeg, ImageBuilder.Exif(77, false, 0, "2024:13:45 99:00:00")), ct).ConfigureAwait(false))!;
                    Check.True(values.Orientation == null && values.CaptureTime == null && values.Warnings.Count == 2, "impossible values: " + String.Join(" ", values.Warnings));
                    ImageMetadata blank = (await ReadAsync(ImageBuilder.Jpeg(jpeg, ImageBuilder.Exif(1, false, 0, "0000:00:00 00:00:00")), ct).ConfigureAwait(false))!;
                    Check.True(blank.CaptureTime == null && blank.Warnings.Count == 0, "an unset clock is not a fault");

                    string path = await SaveAsync(ImageBuilder.Jpeg(jpeg, exif), ct).ConfigureAwait(false);
                    ImageMetadata limited = (await new ImageMetadataExtractor { MaxTags = 2 }.ReadAsync(path, ct).ConfigureAwait(false))!;
                    Check.True(limited.Tags.Count == 2 && limited.TagsTruncated, "tag limit");

                    KeyframeSettings settings = TestEnvironment.CreateSettings();
                    using (AnalysisServices services = new AnalysisServices(() => settings))
                    {
                        ImageAnalysisRequest request = new ImageAnalysisRequest { Image = new MediaSource { Data = Convert.ToBase64String(ImageBuilder.Jpeg(jpeg, exif.AsSpan(0, 60).ToArray())) } };
                        request.Functions.Summarize.Enable = true;
                        ImageAnalysisResponse response = await new ImageAnalyzer(services).AnalyzeAsync(request, null, ct).ConfigureAwait(false);
                        Check.True(response.Success && response.Warnings.Count > 0, "analysis succeeds with a warning");
                    }
                }, new[] { "ffmpeg" }, skip),

                new TestCaseDescriptor(Id, "Rotation", "Every orientation reaches the model upright, for TIFF, PNG, and JPEG, without metadata", async ct =>
                {
                    // Stored quadrants are R G / B W. Each entry is what a viewer should see, row by row.
                    string[] expected = new[] { "RGBW", "GRWB", "WBGR", "BWRG", "RBGW", "BRWG", "WGBR", "GWRB" };
                    ImageNormalizer normalizer = new ImageNormalizer(new FfmpegRunner());
                    string plain = await SaveAsync(ImageBuilder.Exif(1, true, 64), ct).ConfigureAwait(false);
                    foreach (string format in new[] { "tiff", "png", "jpg" })
                    {
                        byte[] bare = Array.Empty<byte>();
                        if (format != "tiff")
                        {
                            string converted = plain + "." + format;
                            await new FfmpegRunner().RunFfmpegCheckedAsync("fixture", new[] { "-y", "-loglevel", "error", "-i", plain, "-vf", "sidedata=mode=delete", "-map_metadata", "-1", "-q:v", "1", converted }, ct).ConfigureAwait(false);
                            bare = await File.ReadAllBytesAsync(converted, ct).ConfigureAwait(false);
                        }

                        for (int orientation = 1; orientation <= 8; orientation++)
                        {
                            byte[] exif = ImageBuilder.Exif(orientation, true, format == "tiff" ? 64 : 0);
                            string path = await SaveAsync(format == "tiff" ? exif : format == "png" ? ImageBuilder.Png(bare, exif) : ImageBuilder.Jpeg(bare, exif), ct).ConfigureAwait(false);
                            ImageMetadata metadata = (await new ImageMetadataExtractor().ReadAsync(path, ct).ConfigureAwait(false))!;
                            string output = path + ".out.jpg";
                            await normalizer.NormalizeAsync(path, output, 1024, 2, metadata.Orientation, ct).ConfigureAwait(false);
                            Check.Equal(expected[orientation - 1], await QuadrantsAsync(output, ct).ConfigureAwait(false), format + " orientation " + orientation);
                            if (format == "jpg")
                            {
                                await normalizer.NormalizeAsync(path, output, 1024, 2, ct).ConfigureAwait(false);
                                Check.Equal(expected[orientation - 1], await QuadrantsAsync(output, ct).ConfigureAwait(false), "rotation left to ffmpeg, orientation " + orientation);
                            }

                            Check.True(await new ImageMetadataExtractor().ReadAsync(output, ct).ConfigureAwait(false) == null, format + " normalized copy carries no metadata");
                        }
                    }
                }, new[] { "ffmpeg" }, skip),

                new TestCaseDescriptor(Id, "LocationPrivacy", "The caller gets the position; request history does not keep it, nor the photo that holds it", async ct =>
                {
                    using (ServerFixture f = await ServerFixture.StartAsync(null, ct).ConfigureAwait(false))
                    {
                        byte[] jpeg = ImageBuilder.Jpeg(await BytesAsync(TestEnvironment.JpegAsync(ct), ct).ConfigureAwait(false), ImageBuilder.Exif(6));
                        string data = Convert.ToBase64String(jpeg);
                        MediaProperties probed = await f.JsonAsync<MediaProperties>(HttpMethod.Post, "/v1.0/probe", ServerFixture.AccessKey, new ProbeRequest { Media = new MediaSource { Data = data } }, HttpStatusCode.OK, ct).ConfigureAwait(false);
                        Check.True(probed.Metadata?.Gps != null, "probe returns the position");
                        ImageAnalysisRequest request = new ImageAnalysisRequest { Image = new MediaSource { Data = data } };
                        request.Functions.Summarize.Enable = true;
                        ImageAnalysisResponse analyzed = await f.JsonAsync<ImageAnalysisResponse>(HttpMethod.Post, "/v1.0/image", ServerFixture.AccessKey, request, HttpStatusCode.OK, ct).ConfigureAwait(false);
                        Check.True(analyzed.Properties!.Metadata!.Gps != null, "analysis returns the position");
                        foreach (string name in new[] { "probe", "image" })
                        {
                            // Capture starts after the response is sent, so the entry can appear a moment later.
                            EnumerationResult<RequestHistoryEntry> page = new EnumerationResult<RequestHistoryEntry>();
                            for (int attempt = 0; attempt < 100 && !page.Items.Any(); attempt++)
                            {
                                if (attempt > 0) await Task.Delay(100, ct).ConfigureAwait(false);
                                page = await f.JsonAsync<EnumerationResult<RequestHistoryEntry>>(HttpMethod.Get, "/v1.0/api/request-history?pathContains=/" + name, ServerFixture.AccessKey, null, HttpStatusCode.OK, ct).ConfigureAwait(false);
                            }

                            Check.True(page.Items.Any(), name + " captured");
                            RequestHistoryEntry entry = await f.JsonAsync<RequestHistoryEntry>(HttpMethod.Get, "/v1.0/api/request-history/" + page.Items[0].Id, ServerFixture.AccessKey, null, HttpStatusCode.OK, ct).ConfigureAwait(false);
                            Check.True(entry.ResponseBody!.Contains("Contoso") && !entry.ResponseBody.Contains("37.77") && !entry.ResponseBody.Contains("122.4"), name + " response redacted");
                            Check.True(entry.RequestBody!.Contains("media omitted") && !entry.RequestBody.Contains(data.Substring(0, 100)), name + " photo not stored");
                        }
                    }
                }, new[] { "ffmpeg", "server" }, skip),

                new TestCaseDescriptor(Id, "Redactor", "Positions in video tags are removed and ordinary values are kept", ct =>
                {
                    string body = "{\"Tags\":{\"location\":\"+37.3318-122.0312+010.000/\",\"com.apple.quicktime.location.ISO6709\":\"\\u002B37.3318-122.0312/\",\"date\":\"2024-05-06\",\"range\":\"-12.5\"},\"GPS\": {\"Latitude\":1}}";
                    string clean = PrivacyRedactor.Response(body);
                    Check.True(!clean.Contains("37.3318") && !clean.Contains("Latitude"), "positions removed: " + clean);
                    Check.True(clean.Contains("2024-05-06") && clean.Contains("-12.5"), "others kept");
                    Check.Equal("{\"Data\":\"short\"}", PrivacyRedactor.Request("{\"Data\":\"short\"}"), "short data kept");
                    return Task.CompletedTask;
                }, new[] { "fast" })
            });
        }

        private static async Task<byte[]> BytesAsync(Task<string> path, CancellationToken token)
        {
            return await File.ReadAllBytesAsync(await path.ConfigureAwait(false), token).ConfigureAwait(false);
        }

        private static async Task<string> SaveAsync(byte[] data, CancellationToken token)
        {
            string path = Path.Combine(TestEnvironment.Root, "fixtures", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, data, token).ConfigureAwait(false);
            return path;
        }

        private static async Task<ImageMetadata?> ReadAsync(byte[] data, CancellationToken token)
        {
            string path = await SaveAsync(data, token).ConfigureAwait(false);
            return await new ImageMetadataExtractor().ReadAsync(path, token).ConfigureAwait(false);
        }

        private static async Task<string> QuadrantsAsync(string path, CancellationToken token)
        {
            string raw = path + ".rgb";
            await new FfmpegRunner().RunFfmpegCheckedAsync("fixture", new[] { "-y", "-loglevel", "error", "-i", path, "-vf", "scale=64:64", "-f", "rawvideo", "-pix_fmt", "rgb24", raw }, token).ConfigureAwait(false);
            byte[] pixels = await File.ReadAllBytesAsync(raw, token).ConfigureAwait(false);
            string result = String.Empty;
            foreach (int position in new[] { 16 * 64 + 16, 16 * 64 + 48, 48 * 64 + 16, 48 * 64 + 48 })
            {
                bool r = pixels[position * 3] > 128;
                bool g = pixels[position * 3 + 1] > 128;
                bool b = pixels[position * 3 + 2] > 128;
                result += r && g && b ? "W" : r ? "R" : g ? "G" : b ? "B" : "?";
            }

            return result;
        }
    }
}
