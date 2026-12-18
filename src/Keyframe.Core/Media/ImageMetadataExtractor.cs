namespace Keyframe.Core.Media
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Threading.Tasks;
    using global::MetadataExtractor;
    using global::MetadataExtractor.Formats.Exif;
    using global::MetadataExtractor.Formats.Iptc;
    using global::MetadataExtractor.Formats.Xmp;
    using Keyframe.Core.Responses;
    using MetadataDirectory = global::MetadataExtractor.Directory;

    /// <summary>
    /// Reads EXIF, IPTC, and XMP from the original bytes of an image (JPEG, PNG, TIFF, WebP, HEIC, and others).
    /// Malformed metadata yields warnings, never exceptions. When blocks disagree, EXIF wins for capture and camera
    /// facts, and XMP, then IPTC, then EXIF wins for descriptive text.
    /// Thread safety: safe for concurrent use.
    /// </summary>
    public class ImageMetadataExtractor
    {
        #region Public-Members

        /// <summary>
        /// Maximum raw tags returned. Default 128. Minimum 0, maximum 4096.
        /// </summary>
        public int MaxTags
        {
            get
            {
                return _MaxTags;
            }
            set
            {
                _MaxTags = Math.Clamp(value, 0, 4096);
            }
        }

        /// <summary>
        /// Maximum characters per value. Default 512. Minimum 16, maximum 65536.
        /// </summary>
        public int MaxValueLength
        {
            get
            {
                return _MaxValueLength;
            }
            set
            {
                _MaxValueLength = Math.Clamp(value, 16, 65536);
            }
        }

        /// <summary>
        /// Maximum keywords returned. Default 100. Minimum 0, maximum 1000.
        /// </summary>
        public int MaxKeywords
        {
            get
            {
                return _MaxKeywords;
            }
            set
            {
                _MaxKeywords = Math.Clamp(value, 0, 1000);
            }
        }

        /// <summary>
        /// Time allowed for reading, in milliseconds. Default 10000. Minimum 100, maximum 600000.
        /// </summary>
        public int TimeoutMs
        {
            get
            {
                return _TimeoutMs;
            }
            set
            {
                _TimeoutMs = Math.Clamp(value, 100, 600000);
            }
        }

        #endregion

        #region Private-Members

        private static readonly Regex _Offset = new Regex("^([+-])(\\d{2}):?(\\d{2})$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex _ExifDate = new Regex("^(\\d{4})[:\\-](\\d{2})[:\\-](\\d{2})[ T](\\d{2}):(\\d{2}):(\\d{2})(?:\\.(\\d{1,9}))?\\s*(Z|[+-]\\d{2}:?\\d{2})?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private int _MaxTags = 128;
        private int _MaxValueLength = 512;
        private int _MaxKeywords = 100;
        private int _TimeoutMs = 10000;

        #endregion

        #region Public-Methods

        /// <summary>
        /// Read metadata from an image file.
        /// </summary>
        /// <param name="path">Image path (original bytes).</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Metadata, or null when the image carries none and nothing went wrong.</returns>
        /// <exception cref="ArgumentNullException">Thrown when path is null or empty.</exception>
        /// <exception cref="OperationCanceledException">Thrown when canceled.</exception>
        public async Task<ImageMetadata?> ReadAsync(string path, CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(path)) throw new ArgumentNullException(nameof(path));
            try
            {
                return await Task.Run(() => Read(path), token).WaitAsync(TimeSpan.FromMilliseconds(_TimeoutMs), token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (TimeoutException)
            {
                return Failed("Image metadata could not be read within " + _TimeoutMs + "ms.");
            }
            catch (Exception ex)
            {
                // The parser works on untrusted bytes. Whatever it throws must not fail the analysis.
                return Failed("Image metadata could not be read (" + ex.GetType().Name + ").");
            }
        }

        /// <summary>
        /// EXIF orientation Keyframe must apply itself. HEIC and AVIF keep rotation in the container, which ffmpeg applies, so
        /// applying the EXIF value as well would turn them twice.
        /// </summary>
        /// <param name="contentType">Detected MIME type.</param>
        /// <param name="metadata">Metadata, or null.</param>
        /// <returns>Orientation 1 to 8, or null to leave rotation to ffmpeg.</returns>
        public static int? OrientationToApply(string? contentType, ImageMetadata? metadata)
        {
            if (contentType == "image/heic" || contentType == "image/avif") return null;
            return metadata?.Orientation;
        }

        /// <summary>
        /// Parse an EXIF or ISO 8601 date and time.
        /// </summary>
        /// <param name="value">Date and time text.</param>
        /// <param name="offset">Offset text stored separately, or null.</param>
        /// <param name="fraction">Fractional seconds digits stored separately, or null.</param>
        /// <param name="metadata">Metadata to fill.</param>
        /// <returns>True when the value is a real date and time.</returns>
        /// <exception cref="ArgumentNullException">Thrown when metadata is null.</exception>
        public static bool TrySetCaptureTime(string? value, string? offset, string? fraction, ImageMetadata metadata)
        {
            ArgumentNullException.ThrowIfNull(metadata);
            if (String.IsNullOrWhiteSpace(value)) return false;
            Match match = _ExifDate.Match(value.Trim().TrimEnd('\0'));
            if (!match.Success) return false;

            string text = match.Groups[1].Value + "-" + match.Groups[2].Value + "-" + match.Groups[3].Value + "T" +
                match.Groups[4].Value + ":" + match.Groups[5].Value + ":" + match.Groups[6].Value;
            if (!DateTime.TryParseExact(text, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime _)) return false;

            string digits = match.Groups[7].Success ? match.Groups[7].Value : (fraction ?? String.Empty).Trim().TrimEnd('\0');
            if (digits.Length > 0 && digits.Length <= 9 && digits.All(Char.IsAsciiDigit)) text += "." + digits;

            string? zone = NormalizeOffset(match.Groups[8].Success ? match.Groups[8].Value : offset);
            metadata.CaptureTime = text + zone;
            metadata.CaptureOffset = zone;
            return true;
        }

        #endregion

        #region Private-Methods

        private static ImageMetadata Failed(string warning)
        {
            ImageMetadata metadata = new ImageMetadata();
            metadata.Warnings.Add(warning);
            return metadata;
        }

        private ImageMetadata? Read(string path)
        {
            IReadOnlyList<MetadataDirectory> directories;
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                directories = ImageMetadataReader.ReadMetadata(stream);
            }

            List<MetadataDirectory> relevant = directories.Where(IsRelevant).ToList();
            if (relevant.Count < 1) return null;

            ImageMetadata metadata = new ImageMetadata();
            foreach (MetadataDirectory directory in relevant.Where(d => d.HasError))
            {
                if (metadata.Warnings.Count >= 10) break;
                // Parser messages can quote file content, so only the block is named.
                metadata.Warnings.Add("The " + directory.Name + " metadata is malformed and was read only in part.");
            }

            List<ExifIfd0Directory> main = relevant.OfType<ExifIfd0Directory>().ToList();
            List<ExifSubIfdDirectory> sub = relevant.OfType<ExifSubIfdDirectory>().ToList();
            List<IptcDirectory> iptc = relevant.OfType<IptcDirectory>().ToList();
            List<KeyValuePair<string, string>> xmp = ReadXmp(relevant, metadata);

            ReadCapture(main, sub, xmp, metadata);
            ReadGps(relevant, xmp, metadata);

            metadata.CameraMake = Clean(First(main, ExifDirectoryBase.TagMake) ?? XmpValue(xmp, "tiff:Make"));
            metadata.CameraModel = Clean(First(main, ExifDirectoryBase.TagModel) ?? XmpValue(xmp, "tiff:Model"));
            metadata.LensMake = Clean(First(sub, ExifDirectoryBase.TagLensMake) ?? XmpValue(xmp, "exifEX:LensMake"));
            metadata.LensModel = Clean(First(sub, ExifDirectoryBase.TagLensModel) ?? XmpValue(xmp, "exifEX:LensModel") ?? XmpValue(xmp, "aux:Lens"));

            foreach (ExifIfd0Directory directory in main)
            {
                if (metadata.Orientation.HasValue || !directory.TryGetInt32(ExifDirectoryBase.TagOrientation, out int orientation)) continue;
                if (orientation >= 1 && orientation <= 8) metadata.Orientation = orientation;
                else metadata.Warnings.Add("The stored orientation is not valid and was ignored.");
            }

            metadata.Title = Clean(XmpValue(xmp, "dc:title") ?? First(iptc, IptcDirectory.TagObjectName) ?? First(main, ExifDirectoryBase.TagWinTitle));
            metadata.Caption = Clean(XmpValue(xmp, "dc:description") ?? First(iptc, IptcDirectory.TagCaption) ?? First(main, ExifDirectoryBase.TagImageDescription));
            metadata.Creator = Clean(Join(XmpValues(xmp, "dc:creator")) ?? Join(Strings(iptc, IptcDirectory.TagByLine)) ?? First(main, ExifDirectoryBase.TagArtist));
            metadata.Copyright = Clean(XmpValue(xmp, "dc:rights") ?? First(iptc, IptcDirectory.TagCopyrightNotice) ?? First(main, ExifDirectoryBase.TagCopyright));
            metadata.Keywords = XmpValues(xmp, "dc:subject")
                .Concat(Strings(iptc, IptcDirectory.TagKeywords))
                .Concat((First(main, ExifDirectoryBase.TagWinKeywords) ?? String.Empty).Split(';'))
                .Select(k => Clean(k))
                .OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(_MaxKeywords)
                .ToList();

            AddTags(relevant, xmp, metadata);
            return metadata;
        }

        private static bool IsRelevant(MetadataDirectory directory)
        {
            if (directory is ExifThumbnailDirectory) return false;
            return directory is ExifDirectoryBase || directory is IptcDirectory || directory is XmpDirectory || directory.Name == "PNG-tEXt" || directory.Name == "PNG-iTXt"
                || (directory is ErrorDirectory);
        }

        private static void ReadCapture(List<ExifIfd0Directory> main, List<ExifSubIfdDirectory> sub, List<KeyValuePair<string, string>> xmp, ImageMetadata metadata)
        {
            string? original = First(sub, ExifDirectoryBase.TagDateTimeOriginal);
            if (TrySetCaptureTime(original, First(sub, ExifDirectoryBase.TagTimeZoneOriginal), First(sub, ExifDirectoryBase.TagSubsecondTimeOriginal), metadata)) return;
            string? digitized = First(sub, ExifDirectoryBase.TagDateTimeDigitized);
            if (TrySetCaptureTime(digitized, First(sub, ExifDirectoryBase.TagTimeZoneDigitized), First(sub, ExifDirectoryBase.TagSubsecondTimeDigitized), metadata)) return;

            // The EXIF DateTime tag is the last edit, not the capture, so it is left to the raw tags.
            if (TrySetCaptureTime(XmpValue(xmp, "exif:DateTimeOriginal"), null, null, metadata)) return;
            if (TrySetCaptureTime(XmpValue(xmp, "photoshop:DateCreated"), null, null, metadata)) return;

            // Cameras without a set clock write blanks or zeros; that is "unknown", not malformed.
            if (original != null && original.Any(c => c >= '1' && c <= '9')) metadata.Warnings.Add("The stored capture time is not a valid date and was ignored.");
        }

        private static void ReadGps(List<MetadataDirectory> directories, List<KeyValuePair<string, string>> xmp, ImageMetadata metadata)
        {
            foreach (GpsDirectory gps in directories.OfType<GpsDirectory>())
            {
                if (!gps.ContainsTag(GpsDirectory.TagLatitude) && !gps.ContainsTag(GpsDirectory.TagLongitude)) continue;
                if (!gps.TryGetGeoLocation(out GeoLocation location) || !SetLocation(location.Latitude, location.Longitude, metadata))
                {
                    metadata.Warnings.Add("The stored GPS position is not valid and was ignored.");
                    continue;
                }

                if (gps.TryGetRational(GpsDirectory.TagAltitude, out Rational altitude) && altitude.Denominator != 0)
                {
                    bool below = gps.TryGetInt32(GpsDirectory.TagAltitudeRef, out int reference) && reference == 1;
                    metadata.Gps!.AltitudeMeters = Math.Round(below ? -altitude.ToDouble() : altitude.ToDouble(), 2);
                }

                return;
            }

            double? latitude = XmpCoordinate(XmpValue(xmp, "exif:GPSLatitude"));
            double? longitude = XmpCoordinate(XmpValue(xmp, "exif:GPSLongitude"));
            if (latitude.HasValue && longitude.HasValue) SetLocation(latitude.Value, longitude.Value, metadata);
        }

        private static bool SetLocation(double latitude, double longitude, ImageMetadata metadata)
        {
            if (Double.IsNaN(latitude) || Double.IsNaN(longitude) || Math.Abs(latitude) > 90.0 || Math.Abs(longitude) > 180.0) return false;
            metadata.Gps = new GpsInfo { Latitude = Math.Round(latitude, 7), Longitude = Math.Round(longitude, 7) };
            return true;
        }

        private static double? XmpCoordinate(string? value)
        {
            // XMP stores "DDD,MM,SSk" or "DDD,MM.mmk", where k is N, S, E, or W.
            if (String.IsNullOrWhiteSpace(value) || value.Length < 3) return null;
            string text = value.Trim();
            char direction = Char.ToUpperInvariant(text[text.Length - 1]);
            if ("NSEW".IndexOf(direction) < 0) return null;

            double result = 0;
            double divisor = 1;
            foreach (string part in text.Substring(0, text.Length - 1).Split(','))
            {
                if (!Double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number)) return null;
                result += number / divisor;
                divisor *= 60;
            }

            return direction == 'S' || direction == 'W' ? -result : result;
        }

        private static List<KeyValuePair<string, string>> ReadXmp(List<MetadataDirectory> directories, ImageMetadata metadata)
        {
            List<KeyValuePair<string, string>> values = new List<KeyValuePair<string, string>>();
            foreach (XmpDirectory directory in directories.OfType<XmpDirectory>())
            {
                try
                {
                    foreach (KeyValuePair<string, string> property in directory.GetXmpProperties()) values.Add(property);
                }
                catch (Exception)
                {
                    metadata.Warnings.Add("The XMP metadata is malformed and was read only in part.");
                }
            }

            return values;
        }

        private void AddTags(List<MetadataDirectory> directories, List<KeyValuePair<string, string>> xmp, ImageMetadata metadata)
        {
            foreach (MetadataDirectory directory in directories)
            {
                if (directory is GpsDirectory || directory is XmpDirectory || directory is ErrorDirectory) continue;
                foreach (Tag tag in directory.Tags)
                {
                    if (!tag.HasName) continue;
                    string? value;
                    try
                    {
                        value = tag.Description;
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    AddTag(directory.Name + "/" + tag.Name, value, metadata);
                }
            }

            foreach (KeyValuePair<string, string> property in xmp) AddTag("XMP/" + property.Key, property.Value, metadata);
        }

        private void AddTag(string key, string? value, ImageMetadata metadata)
        {
            // Location is reported only in Gps. This also covers places named in XMP and IPTC, and packed sidecar data.
            if (key.Contains("GPS", StringComparison.OrdinalIgnoreCase) || key.Contains("Geo", StringComparison.OrdinalIgnoreCase) || key.Contains("Location", StringComparison.OrdinalIgnoreCase)) return;
            if (value != null && value.Contains("GPSL", StringComparison.OrdinalIgnoreCase)) return;

            string? text = Printable(value);
            if (text == null || metadata.Tags.ContainsKey(key)) return;
            if (metadata.Tags.Count >= _MaxTags)
            {
                metadata.TagsTruncated = true;
                return;
            }

            if (key.Length > 256) key = key.Substring(0, 256);
            if (text.Length > _MaxValueLength)
            {
                text = text.Substring(0, _MaxValueLength);
                metadata.TagsTruncated = true;
            }

            metadata.Tags[key] = text;
        }

        private static string? First<T>(List<T> directories, int tag) where T : MetadataDirectory
        {
            foreach (T directory in directories)
            {
                string? value = directory is ExifDirectoryBase && IsWindowsText(tag) ? directory.GetDescription(tag) : directory.GetString(tag);
                if (!String.IsNullOrWhiteSpace(value)) return value;
            }

            return null;
        }

        private static bool IsWindowsText(int tag)
        {
            // Windows stores these as UTF-16 bytes; only the description decodes them.
            return tag == ExifDirectoryBase.TagWinTitle || tag == ExifDirectoryBase.TagWinKeywords;
        }

        private static List<string> Strings(List<IptcDirectory> directories, int tag)
        {
            List<string> values = new List<string>();
            foreach (IptcDirectory directory in directories)
            {
                string[]? found = directory.GetStringArray(tag);
                if (found != null) values.AddRange(found.Where(v => !String.IsNullOrWhiteSpace(v)));
            }

            return values;
        }

        private static string? XmpValue(List<KeyValuePair<string, string>> xmp, string name)
        {
            return XmpValues(xmp, name).FirstOrDefault();
        }

        private static List<string> XmpValues(List<KeyValuePair<string, string>> xmp, string name)
        {
            // Arrays are flattened as "dc:subject[1]"; qualifiers such as "dc:title[1]/xml:lang" are not values.
            return xmp
                .Where(p => p.Key == name || (p.Key.StartsWith(name + "[", StringComparison.Ordinal) && p.Key.EndsWith(']')))
                .Select(p => p.Value)
                .Where(v => !String.IsNullOrWhiteSpace(v))
                .ToList();
        }

        private static string? Join(List<string> values)
        {
            return values.Count > 0 ? String.Join("; ", values.Select(v => v.Trim()).Distinct(StringComparer.Ordinal)) : null;
        }

        private static string? NormalizeOffset(string? offset)
        {
            if (String.IsNullOrWhiteSpace(offset)) return null;
            string text = offset.Trim().TrimEnd('\0');
            if (text == "Z") return "+00:00";
            Match match = _Offset.Match(text);
            if (!match.Success) return null;
            int hours = Int32.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            int minutes = Int32.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
            if (hours > 14 || minutes > 59) return null;
            return match.Groups[1].Value + match.Groups[2].Value + ":" + match.Groups[3].Value;
        }

        private string? Clean(string? value)
        {
            string? text = Printable(value);
            return text != null && text.Length > _MaxValueLength ? text.Substring(0, _MaxValueLength) : text;
        }

        private static string? Printable(string? value)
        {
            if (String.IsNullOrWhiteSpace(value)) return null;
            string text = new string(value.Where(c => !Char.IsControl(c) || c == '\n' || c == '\t').ToArray()).Trim();
            return text.Length > 0 ? text : null;
        }

        #endregion
    }
}
