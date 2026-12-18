namespace Keyframe.Core.Responses
{
    /// <summary>
    /// Location stored in an image.
    /// </summary>
    public class GpsInfo
    {
        /// <summary>
        /// Degrees north; negative is south.
        /// </summary>
        public double Latitude { get; set; } = 0;

        /// <summary>
        /// Degrees east; negative is west.
        /// </summary>
        public double Longitude { get; set; } = 0;

        /// <summary>
        /// Meters above sea level; negative is below.
        /// </summary>
        public double? AltitudeMeters { get; set; } = null;
    }
}
