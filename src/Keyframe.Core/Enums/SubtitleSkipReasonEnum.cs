namespace Keyframe.Core.Enums
{
    /// <summary>
    /// Why a subtitle track was listed but not extracted.
    /// </summary>
    public enum SubtitleSkipReasonEnum
    {
        /// <summary>
        /// The track stores pictures of text (for example PGS or VobSub), which are not converted to text.
        /// </summary>
        ImageBased,

        /// <summary>
        /// The codec is not a supported text subtitle format.
        /// </summary>
        UnsupportedCodec,

        /// <summary>
        /// The track is text but could not be read.
        /// </summary>
        ExtractionFailed
    }
}
