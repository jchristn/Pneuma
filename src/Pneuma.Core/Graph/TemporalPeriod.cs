namespace Pneuma.Core.Graph
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using Pneuma.Core.Ingestion.Graph;

    /// <summary>
    /// The period during which a relationship was true (its valid time). Bounds are partial dates (<c>YYYY</c>,
    /// <c>YYYY-MM</c>, or <c>YYYY-MM-DD</c>) kept at the precision the source gave. A bound denotes its whole period:
    /// a start of <c>1914</c> begins on 1914-01-01 and an end of <c>1939</c> ends on 1939-12-31. Both bounds are
    /// inclusive, and a missing bound is open.
    /// </summary>
    public sealed class TemporalPeriod
    {
        #region Public-Members

        /// <summary>The first instant of the period, or null when it has no start.</summary>
        public DateTime? Start { get; }

        /// <summary>The last instant of the period, or null when it has no end.</summary>
        public DateTime? End { get; }

        /// <summary>True when the period has a start or an end.</summary>
        public bool IsBounded
        {
            get { return Start.HasValue || End.HasValue; }
        }

        /// <summary>A period with neither start nor end: always valid.</summary>
        public static TemporalPeriod Always { get; } = new TemporalPeriod(null, null);

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate a period from two instants.</summary>
        /// <param name="start">First instant, or null for no start.</param>
        /// <param name="end">Last instant, or null for no end.</param>
        public TemporalPeriod(DateTime? start, DateTime? end)
        {
            Start = start;
            End = end;
        }

        /// <summary>Build the period between two partial-date bounds. A bound that does not parse is treated as open.</summary>
        /// <param name="validFrom">Start bound, or null.</param>
        /// <param name="validTo">End bound, or null.</param>
        /// <returns>The period.</returns>
        public static TemporalPeriod FromBounds(string? validFrom, string? validTo)
        {
            return new TemporalPeriod(StartOf(validFrom), EndOf(validTo));
        }

        /// <summary>The valid period recorded in an element's tags (<c>validFrom</c> and <c>validTo</c>).</summary>
        /// <param name="tags">Element tags, or null.</param>
        /// <returns>The period; <see cref="Always"/> when the tags carry no bounds.</returns>
        public static TemporalPeriod FromTags(Dictionary<string, string>? tags)
        {
            if (tags == null) return Always;
            string? from;
            string? to;
            tags.TryGetValue(Ontology.TagValidFrom, out from);
            tags.TryGetValue(Ontology.TagValidTo, out to);
            return FromBounds(from, to);
        }

        /// <summary>The whole period a single partial date denotes (for example all of 1925 for <c>1925</c>).</summary>
        /// <param name="value">A partial date.</param>
        /// <param name="period">The period, or null when <paramref name="value"/> does not parse.</param>
        /// <returns>True when the value parsed.</returns>
        public static bool TryParsePoint(string? value, out TemporalPeriod? period)
        {
            period = null;
            DateTime? start = StartOf(value);
            DateTime? end = EndOf(value);
            if (!start.HasValue || !end.HasValue) return false;
            period = new TemporalPeriod(start, end);
            return true;
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// The relationships valid at some point during <paramref name="asOf"/>. Relationships without bounds always pass.
        /// A null <paramref name="asOf"/> returns every relationship.
        /// </summary>
        /// <param name="edges">Relationships.</param>
        /// <param name="asOf">The period to test, or null.</param>
        /// <returns>The relationships kept, in their original order.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="edges"/> is null.</exception>
        public static List<GraphEdge> Filter(IEnumerable<GraphEdge> edges, TemporalPeriod? asOf)
        {
            if (edges == null) throw new ArgumentNullException(nameof(edges));
            List<GraphEdge> kept = new List<GraphEdge>();
            foreach (GraphEdge edge in edges)
            {
                if (asOf == null || FromTags(edge.Tags).Overlaps(asOf)) kept.Add(edge);
            }
            return kept;
        }

        /// <summary>True when the two periods share at least one instant. An open bound overlaps everything on its side.</summary>
        /// <param name="other">The other period.</param>
        /// <returns>True when they overlap.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="other"/> is null.</exception>
        public bool Overlaps(TemporalPeriod other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            if (Start.HasValue && other.End.HasValue && Start.Value > other.End.Value) return false;
            if (other.Start.HasValue && End.HasValue && other.Start.Value > End.Value) return false;
            return true;
        }

        /// <summary>
        /// Normalize a partial date to <c>YYYY</c>, <c>YYYY-MM</c>, or <c>YYYY-MM-DD</c>. A full ISO-8601 date and time is
        /// cut to its date. Surrounding whitespace is ignored.
        /// </summary>
        /// <param name="raw">The value.</param>
        /// <returns>The normalized value, or null when it is empty or not a valid partial date.</returns>
        public static string? Normalize(string? raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return null;
            string value = raw.Trim();
            int timeAt = value.IndexOf('T');
            if (timeAt == 10) value = value.Substring(0, 10);

            string[] parts = value.Split('-');
            if (parts.Length < 1 || parts.Length > 3) return null;
            if (parts[0].Length != 4) return null;
            for (int i = 1; i < parts.Length; i++) if (parts[i].Length != 2) return null;

            int year;
            if (!Int32.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out year) || year < 1) return null;
            if (parts.Length == 1) return parts[0];

            int month;
            if (!Int32.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out month) || month < 1 || month > 12) return null;
            if (parts.Length == 2) return parts[0] + "-" + parts[1];

            int day;
            if (!Int32.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out day) || day < 1 || day > DateTime.DaysInMonth(year, month)) return null;
            return parts[0] + "-" + parts[1] + "-" + parts[2];
        }

        /// <summary>The first instant a partial date denotes.</summary>
        /// <param name="value">A partial date.</param>
        /// <returns>The instant (UTC), or null when the value is empty or invalid.</returns>
        public static DateTime? StartOf(string? value)
        {
            string? normalized = Normalize(value);
            if (normalized == null) return null;
            string[] parts = normalized.Split('-');
            int year = Int32.Parse(parts[0], CultureInfo.InvariantCulture);
            int month = parts.Length > 1 ? Int32.Parse(parts[1], CultureInfo.InvariantCulture) : 1;
            int day = parts.Length > 2 ? Int32.Parse(parts[2], CultureInfo.InvariantCulture) : 1;
            return new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc);
        }

        /// <summary>The last instant a partial date denotes.</summary>
        /// <param name="value">A partial date.</param>
        /// <returns>The instant (UTC), or null when the value is empty or invalid.</returns>
        public static DateTime? EndOf(string? value)
        {
            string? normalized = Normalize(value);
            if (normalized == null) return null;
            string[] parts = normalized.Split('-');
            int year = Int32.Parse(parts[0], CultureInfo.InvariantCulture);
            if (parts.Length == 1) return new DateTime(year, 12, 31, 23, 59, 59, DateTimeKind.Utc).AddTicks(9999999);
            int month = Int32.Parse(parts[1], CultureInfo.InvariantCulture);
            int day = parts.Length > 2 ? Int32.Parse(parts[2], CultureInfo.InvariantCulture) : DateTime.DaysInMonth(year, month);
            return new DateTime(year, month, day, 23, 59, 59, DateTimeKind.Utc).AddTicks(9999999);
        }

        #endregion
    }
}
