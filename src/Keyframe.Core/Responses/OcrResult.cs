namespace Keyframe.Core.Responses
{
    using System.Collections.Generic;

    /// <summary>
    /// Text recognized in an image.
    /// </summary>
    public class OcrResult
    {
        /// <summary>
        /// Engine and version, for example "tesseract 5.3.4".
        /// </summary>
        public string? Engine { get; set; } = null;

        /// <summary>
        /// Languages used. Never null.
        /// </summary>
        public List<string> Languages { get; set; } = new List<string>();

        /// <summary>
        /// Width in pixels of the upright image that boxes refer to.
        /// </summary>
        public int Width { get; set; } = 0;

        /// <summary>
        /// Height in pixels of the upright image that boxes refer to.
        /// </summary>
        public int Height { get; set; } = 0;

        /// <summary>
        /// All text, one line per row.
        /// </summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>
        /// Mean line confidence, 0 to 100. Null when no text was found.
        /// </summary>
        public double? Confidence { get; set; } = null;

        /// <summary>
        /// Lines in reading order. Never null.
        /// </summary>
        public List<OcrLine> Lines { get; set; } = new List<OcrLine>();
    }
}
