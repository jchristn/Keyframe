namespace Keyframe.Core.Analysis
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using Keyframe.Core.Enums;
    using Keyframe.Core.Responses;

    /// <summary>
    /// Slices a transcript to a time window. Shared by video scenes and audio sections.
    /// Thread safety: stateless and safe for concurrent use.
    /// </summary>
    public static class TranscriptSlicer
    {
        /// <summary>
        /// Join the text of every segment that overlaps [startMs, endMs).
        /// </summary>
        /// <param name="transcript">Transcript.</param>
        /// <param name="startMs">Window start in milliseconds.</param>
        /// <param name="endMs">Window end in milliseconds.</param>
        /// <returns>Joined segment text; empty when no segment overlaps.</returns>
        /// <exception cref="ArgumentNullException">Thrown when transcript is null.</exception>
        public static string Slice(TranscriptResult transcript, long startMs, long endMs)
        {
            ArgumentNullException.ThrowIfNull(transcript);
            IEnumerable<string> parts = transcript.Segments
                .Where(s => s.EndMs > startMs && s.StartMs < endMs)
                .Select(s => s.Text.Trim())
                .Where(s => s.Length > 0);
            return String.Join(" ", parts);
        }

        /// <summary>
        /// Transcript text for a prompt: the plain text, or one line per turn prefixed with the speaker label when the
        /// transcript has labels.
        /// </summary>
        /// <param name="transcript">Transcript, or null.</param>
        /// <param name="startMs">Window start in milliseconds, or null for the whole transcript.</param>
        /// <param name="endMs">Window end in milliseconds, or null for the whole transcript.</param>
        /// <returns>Text. Empty when there is none.</returns>
        public static string ForModel(TranscriptResult? transcript, long? startMs = null, long? endMs = null)
        {
            if (transcript == null) return String.Empty;
            bool whole = !startMs.HasValue || !endMs.HasValue;
            if (!transcript.SpeakerScope.HasValue) return whole ? transcript.Text : Slice(transcript, startMs!.Value, endMs!.Value);

            StringBuilder sb = new StringBuilder();
            string? previous = null;
            foreach (TranscriptSegmentResult segment in transcript.Segments.Where(s => whole || (s.EndMs > startMs!.Value && s.StartMs < endMs!.Value)))
            {
                string text = segment.Text.Trim();
                if (text.Length < 1) continue;
                string speaker = segment.Speaker ?? "Unknown speaker";
                if (sb.Length > 0) sb.Append(speaker == previous ? ' ' : '\n');
                if (speaker != previous) sb.Append(speaker).Append(": ");
                sb.Append(text);
                previous = speaker;
            }

            if (sb.Length < 1) return String.Empty;
            string note = transcript.SpeakerScope == SpeakerScopeEnum.Chunk
                ? "(Speaker labels are automatic. Labels with different CHUNK prefixes may be the same person.)\n"
                : "(Speaker labels are automatic.)\n";
            return note + sb.ToString();
        }
    }
}
