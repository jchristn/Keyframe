namespace Keyframe.Core.Enums
{
    /// <summary>
    /// How frames are chosen inside a scene or across a video.
    /// </summary>
    public enum FrameSelectionModeEnum
    {
        /// <summary>
        /// Evenly spaced frames.
        /// </summary>
        Even,

        /// <summary>
        /// Sample extra candidates and keep sharp, well-exposed, distinct frames.
        /// </summary>
        Quality
    }
}
