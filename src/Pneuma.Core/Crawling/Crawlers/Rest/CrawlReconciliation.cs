namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    /// <summary>
    /// Decides when a crawler whose source does not report deletions lists everything again, and keeps its positions in the
    /// plan's crawl state.
    /// </summary>
    internal static class CrawlReconciliation
    {
        #region Private-Members

        private const string _LastName = "reconciled";
        private const string _SincePrefix = "since.";

        #endregion

        #region Public-Methods

        /// <summary>True when a run must list everything.</summary>
        /// <param name="state">What the plan remembers.</param>
        /// <param name="intervalHours">Hours between full listings; 0 for every run.</param>
        /// <returns>True when due.</returns>
        internal static bool IsDue(IReadOnlyDictionary<string, string> state, int intervalHours)
        {
            DateTime? last = LastFull(state);
            return last == null || intervalHours <= 0 || last.Value.AddHours(intervalHours) <= DateTime.UtcNow;
        }

        /// <summary>When the last full listing started.</summary>
        /// <param name="state">What the plan remembers.</param>
        /// <returns>The time in UTC, or null.</returns>
        internal static DateTime? LastFull(IReadOnlyDictionary<string, string> state)
        {
            return Read(state, _LastName);
        }

        /// <summary>Remember a full listing, or keep when the last one was.</summary>
        /// <param name="state">What the plan remembered.</param>
        /// <param name="listing">The listing to add to.</param>
        /// <param name="startedUtc">When a full listing started, or null for a run that listed only changes.</param>
        internal static void Remember(IReadOnlyDictionary<string, string> state, CrawlListing listing, DateTime? startedUtc)
        {
            if (startedUtc != null) listing.State[_LastName] = startedUtc.Value.ToString("O", CultureInfo.InvariantCulture);
            else if (state.TryGetValue(_LastName, out string? last)) listing.State[_LastName] = last;
        }

        /// <summary>The newest change seen in a part of the source.</summary>
        /// <param name="state">What the plan remembers.</param>
        /// <param name="part">The part (a space, project, or table).</param>
        /// <returns>The time in UTC, or null.</returns>
        internal static DateTime? Since(IReadOnlyDictionary<string, string> state, string part)
        {
            return Read(state, _SincePrefix + part);
        }

        /// <summary>Remember the newest change seen in a part of the source.</summary>
        /// <param name="listing">The listing to add to.</param>
        /// <param name="part">The part.</param>
        /// <param name="changedUtc">The time, or null when nothing was ever seen.</param>
        internal static void SetSince(CrawlListing listing, string part, DateTime? changedUtc)
        {
            if (changedUtc != null) listing.State[_SincePrefix + part] = changedUtc.Value.ToString("O", CultureInfo.InvariantCulture);
        }

        /// <summary>The later of two times.</summary>
        /// <param name="first">A time, or null.</param>
        /// <param name="second">A time, or null.</param>
        /// <returns>The later one.</returns>
        internal static DateTime? Later(DateTime? first, DateTime? second)
        {
            if (first == null) return second;
            return second == null || first.Value >= second.Value ? first : second;
        }

        #endregion

        #region Private-Methods

        private static DateTime? Read(IReadOnlyDictionary<string, string> state, string name)
        {
            return state.TryGetValue(name, out string? text) && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime value) ? value : null;
        }

        #endregion
    }
}
