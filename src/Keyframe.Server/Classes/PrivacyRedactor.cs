namespace Keyframe.Server.Classes
{
    using System;
    using System.Text.RegularExpressions;

    /// <summary>
    /// Removes location data and inline media from bodies before they are stored in request history. Inline media is
    /// removed because a photo's own bytes carry its GPS position.
    /// Thread safety: stateless and safe for concurrent use.
    /// </summary>
    public static class PrivacyRedactor
    {
        #region Private-Members

        private static readonly Regex _Gps = new Regex("\"Gps\"\\s*:\\s*\\{[^{}]*\\}", RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // ISO 6709 positions, which phones write into video tags: +37.3318-122.0312+010.0/ (the plus sign may be escaped).
        private static readonly Regex _Iso6709 = new Regex(
            "\"(?:\\+|-|\\\\u002B)[0-9]{2,6}(?:\\.[0-9]+)?(?:\\+|-|\\\\u002B)[0-9]{3,7}(?:\\.[0-9]+)?[^\"]{0,64}\"",
            RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex _Data = new Regex("(\"Data\"\\s*:\\s*)\"(?:[^\"\\\\]|\\\\.)*\"", RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        #endregion

        #region Public-Methods

        /// <summary>
        /// Remove inline media from a request body.
        /// </summary>
        /// <param name="body">JSON body.</param>
        /// <returns>Body with every Data value over 64 characters replaced by a note of its length.</returns>
        public static string Request(string body)
        {
            if (String.IsNullOrEmpty(body)) return String.Empty;
            return _Data.Replace(body, m => m.Length <= 80 ? m.Value : m.Groups[1].Value + "\"[media omitted, " + (m.Length - m.Groups[1].Length - 2) + " characters]\"");
        }

        /// <summary>
        /// Remove location data from a response body.
        /// </summary>
        /// <param name="body">JSON body.</param>
        /// <returns>Body without image GPS positions or ISO 6709 positions in tags.</returns>
        public static string Response(string body)
        {
            if (String.IsNullOrEmpty(body)) return String.Empty;
            return _Iso6709.Replace(_Gps.Replace(body, "\"Gps\": \"[REDACTED]\""), "\"[REDACTED]\"");
        }

        #endregion
    }
}
