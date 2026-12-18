namespace Keyframe.Core.Enums
{
    /// <summary>
    /// Where speaker labels in a transcript can be compared with each other.
    /// </summary>
    public enum SpeakerScopeEnum
    {
        /// <summary>
        /// A label means the same speaker everywhere in the transcript.
        /// </summary>
        Recording,

        /// <summary>
        /// The audio was sent in several requests. Labels are comparable only inside one chunk and carry a chunk prefix.
        /// </summary>
        Chunk
    }
}
