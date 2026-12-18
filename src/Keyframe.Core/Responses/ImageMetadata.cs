namespace Keyframe.Core.Responses
{
    using System.Collections.Generic;

    /// <summary>
    /// Typed metadata read from an image's EXIF, IPTC, and XMP blocks, from the original bytes.
    /// </summary>
    public class ImageMetadata
    {
        /// <summary>
        /// Capture time as ISO 8601. Ends with the UTC offset when the image stores one; otherwise it is local time with no
        /// offset and the time zone is unknown.
        /// </summary>
        public string? CaptureTime { get; set; } = null;

        /// <summary>
        /// UTC offset of the capture time, for example "+02:00". Null when the image does not store one.
        /// </summary>
        public string? CaptureOffset { get; set; } = null;

        /// <summary>
        /// Location. Sensitive: never written to logs, telemetry, or request history.
        /// </summary>
        public GpsInfo? Gps { get; set; } = null;

        /// <summary>
        /// Camera manufacturer.
        /// </summary>
        public string? CameraMake { get; set; } = null;

        /// <summary>
        /// Camera model.
        /// </summary>
        public string? CameraModel { get; set; } = null;

        /// <summary>
        /// Lens manufacturer.
        /// </summary>
        public string? LensMake { get; set; } = null;

        /// <summary>
        /// Lens model.
        /// </summary>
        public string? LensModel { get; set; } = null;

        /// <summary>
        /// EXIF orientation, 1 to 8. Keyframe applies it before sending the image to a model.
        /// </summary>
        public int? Orientation { get; set; } = null;

        /// <summary>
        /// Title.
        /// </summary>
        public string? Title { get; set; } = null;

        /// <summary>
        /// Caption or description.
        /// </summary>
        public string? Caption { get; set; } = null;

        /// <summary>
        /// Keywords. Never null.
        /// </summary>
        public List<string> Keywords { get; set; } = new List<string>();

        /// <summary>
        /// Creator. Several names are separated by "; ".
        /// </summary>
        public string? Creator { get; set; } = null;

        /// <summary>
        /// Copyright notice.
        /// </summary>
        public string? Copyright { get; set; } = null;

        /// <summary>
        /// Other tags, keyed by block and name, for example "Exif SubIFD/F-Number". Limited in count and length. Location
        /// tags are left out. Never null.
        /// </summary>
        public Dictionary<string, string> Tags { get; set; } = new Dictionary<string, string>();

        /// <summary>
        /// Whether tags were dropped or shortened to stay within the limits.
        /// </summary>
        public bool TagsTruncated { get; set; } = false;

        /// <summary>
        /// Problems found while reading, for example a malformed block. Never null.
        /// </summary>
        public List<string> Warnings { get; set; } = new List<string>();
    }
}
