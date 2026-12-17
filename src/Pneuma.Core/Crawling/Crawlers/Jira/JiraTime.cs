namespace Pneuma.Core.Crawling.Crawlers.Jira
{
    using System;
    using System.Globalization;

    /// <summary>Times in Jira answers and in JQL, where a time has minute precision and is read in the account's time zone.</summary>
    internal static class JiraTime
    {
        #region Public-Methods

        /// <summary>Read a time from an answer (2026-01-31T10:15:30.000+0100).</summary>
        /// <param name="text">The text.</param>
        /// <returns>The time in UTC, or null.</returns>
        internal static DateTime? Parse(string? text)
        {
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset value) ? value.UtcDateTime : null;
        }

        /// <summary>A JQL time that is no later than the given one, whatever the account's zone makes of it.</summary>
        /// <param name="utc">The time in UTC.</param>
        /// <param name="timeZone">The account's time zone, or null when the service does not say.</param>
        /// <returns>The JQL text, without quotes.</returns>
        internal static string ToJql(DateTime utc, string? timeZone)
        {
            TimeZoneInfo? zone = null;
            if (!String.IsNullOrWhiteSpace(timeZone))
            {
                try { zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone); }
                catch (TimeZoneNotFoundException) { }
                catch (InvalidTimeZoneException) { }
            }
            DateTime local;
            if (zone == null)
            {
                // UTC-12 is the furthest behind that a zone can be.
                local = utc.AddHours(-12);
            }
            else
            {
                local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
                // An hour that a clock change repeats could be read as the later one.
                if (zone.IsAmbiguousTime(local)) local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc.AddHours(-2), DateTimeKind.Utc), zone);
            }
            return local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        #endregion
    }
}
