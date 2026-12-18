namespace Keyframe.Core.Requests
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Text recognition (OCR) options for images and video. Uses the Tesseract engine on the server, not a model.
    /// </summary>
    public class OcrSpec
    {
        #region Public-Members

        /// <summary>
        /// Whether to recognize text. Default false.
        /// </summary>
        public bool Enable { get; set; } = false;

        /// <summary>
        /// Tesseract language codes, most likely first, for example "eng" or "deu". Each must be installed on the server. At
        /// most 8. Empty uses Media.OcrLanguage. Never null.
        /// </summary>
        public List<string> Languages
        {
            get
            {
                return _Languages;
            }
            set
            {
                _Languages = value ?? new List<string>();
            }
        }

        /// <summary>
        /// Lowest word confidence kept. Default 50. Minimum 0, maximum 100.
        /// </summary>
        public double MinConfidence
        {
            get
            {
                return _MinConfidence;
            }
            set
            {
                _MinConfidence = Math.Clamp(value, 0.0, 100.0);
            }
        }

        /// <summary>
        /// Video only: milliseconds between sampled frames. Default 1000. Minimum 100, maximum 600000.
        /// </summary>
        public int SampleIntervalMs
        {
            get
            {
                return _SampleIntervalMs;
            }
            set
            {
                _SampleIntervalMs = Math.Clamp(value, 100, 600000);
            }
        }

        /// <summary>
        /// Video only: most frames sampled. A longer video widens the interval to fit and adds a warning. Default 300.
        /// Minimum 1, maximum 5000.
        /// </summary>
        public int MaxFrames
        {
            get
            {
                return _MaxFrames;
            }
            set
            {
                _MaxFrames = Math.Clamp(value, 1, 5000);
            }
        }

        /// <summary>
        /// Whether models receive the recognized text. Never null. Off by default.
        /// </summary>
        public OcrContextSpec Context
        {
            get
            {
                return _Context;
            }
            set
            {
                _Context = value ?? new OcrContextSpec();
            }
        }

        #endregion

        #region Private-Members

        private List<string> _Languages = new List<string>();
        private double _MinConfidence = 50.0;
        private int _SampleIntervalMs = 1000;
        private int _MaxFrames = 300;
        private OcrContextSpec _Context = new OcrContextSpec();

        #endregion
    }
}
