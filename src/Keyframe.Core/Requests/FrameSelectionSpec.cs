namespace Keyframe.Core.Requests
{
    using System;
    using Keyframe.Core.Enums;

    /// <summary>
    /// How frames are chosen for models from a video.
    /// </summary>
    public class FrameSelectionSpec
    {
        #region Public-Members

        /// <summary>
        /// Even (default) spaces frames evenly. Quality samples extra candidates and keeps sharp, well-exposed, distinct
        /// frames; it can return fewer frames than asked when a scene barely changes, but always at least one.
        /// </summary>
        public FrameSelectionModeEnum Mode { get; set; } = FrameSelectionModeEnum.Even;

        /// <summary>
        /// Quality mode only: candidates scored for each requested frame. Default 5. Minimum 2, maximum 20.
        /// </summary>
        public int CandidatesPerFrame
        {
            get
            {
                return _CandidatesPerFrame;
            }
            set
            {
                _CandidatesPerFrame = Math.Clamp(value, 2, 20);
            }
        }

        #endregion

        #region Private-Members

        private int _CandidatesPerFrame = 5;

        #endregion
    }
}
