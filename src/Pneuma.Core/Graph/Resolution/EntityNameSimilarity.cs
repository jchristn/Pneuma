namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    /// <summary>
    /// Scores how alike two entity names are, from 0 (unrelated) to 1 (the same normalized form). Uses Jaro-Winkler over the
    /// normalized form and its token-sorted form, plus fixed scores for an initials match ("M. Oster-Lind" and "Margit
    /// Oster-Lind") and an acronym match ("IBM" and "International Business Machines"). Names whose numbers or generation
    /// markers differ ("Windows 10" and "Windows 11", "Jr" and "Sr") are capped well below any merge threshold.
    /// </summary>
    public static class EntityNameSimilarity
    {
        #region Public-Members

        /// <summary>Score of an initials match.</summary>
        public const double InitialsScore = 0.92;

        /// <summary>Score of an acronym match.</summary>
        public const double AcronymScore = 0.9;

        /// <summary>The highest score two names that differ in a number or generation marker can get.</summary>
        public const double DistinguishedCap = 0.8;

        /// <summary>Words left out when building an acronym from a name.</summary>
        public static readonly IReadOnlyCollection<string> AcronymStopWords = new HashSet<string>(StringComparer.Ordinal)
        {
            "of", "and", "the", "for", "de", "du", "la", "le", "von", "van", "a", "an"
        };

        #endregion

        #region Public-Methods

        /// <summary>Score two names (each is normalized first).</summary>
        /// <param name="a">One name.</param>
        /// <param name="b">The other name.</param>
        /// <returns>The similarity, 0 to 1.</returns>
        public static double Score(string? a, string? b)
        {
            return ScoreTokens(EntityNameNormalizer.Tokens(a), EntityNameNormalizer.Tokens(b));
        }

        /// <summary>Score two names already split into normalized tokens.</summary>
        /// <param name="a">One name's tokens.</param>
        /// <param name="b">The other name's tokens.</param>
        /// <returns>The similarity, 0 to 1.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a token list is null.</exception>
        public static double ScoreTokens(List<string> a, List<string> b)
        {
            if (a == null) throw new ArgumentNullException(nameof(a));
            if (b == null) throw new ArgumentNullException(nameof(b));
            if (a.Count == 0 || b.Count == 0) return 0.0;

            string joinedA = String.Join(" ", a);
            string joinedB = String.Join(" ", b);
            if (String.Equals(joinedA, joinedB, StringComparison.Ordinal)) return 1.0;

            double score = JaroWinkler(joinedA, joinedB);
            List<string> sortedA = a.OrderBy(t => t, StringComparer.Ordinal).ToList();
            List<string> sortedB = b.OrderBy(t => t, StringComparer.Ordinal).ToList();
            score = Math.Max(score, JaroWinkler(String.Join(" ", sortedA), String.Join(" ", sortedB)));
            if (IsInitialsMatch(a, b)) score = Math.Max(score, InitialsScore);
            if (IsAcronymMatch(a, b) || IsAcronymMatch(b, a)) score = Math.Max(score, AcronymScore);

            if (Distinguished(a, b)) score = Math.Min(score, DistinguishedCap);
            return Math.Clamp(score, 0.0, 1.0);
        }

        /// <summary>The Jaro-Winkler similarity of two strings (prefix scale 0.1, up to four prefix characters).</summary>
        /// <param name="s1">One string.</param>
        /// <param name="s2">The other string.</param>
        /// <returns>The similarity, 0 to 1.</returns>
        public static double JaroWinkler(string? s1, string? s2)
        {
            string a = s1 ?? String.Empty;
            string b = s2 ?? String.Empty;
            if (a.Length == 0 && b.Length == 0) return 1.0;
            if (a.Length == 0 || b.Length == 0) return 0.0;
            if (String.Equals(a, b, StringComparison.Ordinal)) return 1.0;

            int window = Math.Max(0, (Math.Max(a.Length, b.Length) / 2) - 1);
            bool[] matchedA = new bool[a.Length];
            bool[] matchedB = new bool[b.Length];
            int matches = 0;
            for (int i = 0; i < a.Length; i++)
            {
                int start = Math.Max(0, i - window);
                int end = Math.Min(b.Length - 1, i + window);
                for (int j = start; j <= end; j++)
                {
                    if (matchedB[j] || a[i] != b[j]) continue;
                    matchedA[i] = true;
                    matchedB[j] = true;
                    matches++;
                    break;
                }
            }
            if (matches == 0) return 0.0;

            int transpositions = 0;
            int k = 0;
            for (int i = 0; i < a.Length; i++)
            {
                if (!matchedA[i]) continue;
                while (!matchedB[k]) k++;
                if (a[i] != b[k]) transpositions++;
                k++;
            }

            double m = matches;
            double jaro = ((m / a.Length) + (m / b.Length) + ((m - (transpositions / 2.0)) / m)) / 3.0;
            int prefix = 0;
            for (int i = 0; i < Math.Min(4, Math.Min(a.Length, b.Length)); i++)
            {
                if (a[i] == b[i]) prefix++;
                else break;
            }
            return jaro + (prefix * 0.1 * (1.0 - jaro));
        }

        #endregion

        #region Private-Methods

        /// <summary>
        /// Same number of tokens, the last tokens equal, and every other pair equal or one an initial of the other, with at
        /// least one initial involved.
        /// </summary>
        private static bool IsInitialsMatch(List<string> a, List<string> b)
        {
            if (a.Count != b.Count || a.Count < 2) return false;
            if (!String.Equals(a[a.Count - 1], b[b.Count - 1], StringComparison.Ordinal)) return false;
            bool initial = false;
            for (int i = 0; i < a.Count - 1; i++)
            {
                if (String.Equals(a[i], b[i], StringComparison.Ordinal)) continue;
                if (a[i].Length == 1 && b[i].Length > 1 && b[i][0] == a[i][0]) { initial = true; continue; }
                if (b[i].Length == 1 && a[i].Length > 1 && a[i][0] == b[i][0]) { initial = true; continue; }
                return false;
            }
            return initial;
        }

        /// <summary>A single 2 to 8 letter token equal to the initials of the other name's words (stop words left out).</summary>
        private static bool IsAcronymMatch(List<string> acronym, List<string> words)
        {
            if (acronym.Count != 1 || words.Count < 2) return false;
            string token = acronym[0];
            if (token.Length < 2 || token.Length > 8 || !token.All(Char.IsLetter)) return false;
            List<string> significant = words.Where(w => !AcronymStopWords.Contains(w)).ToList();
            if (significant.Count < 2) return false;
            string initials = new string(significant.Select(w => w[0]).ToArray());
            if (String.Equals(initials, token, StringComparison.Ordinal)) return true;
            string withStops = new string(words.Select(w => w[0]).ToArray());
            return String.Equals(withStops, token, StringComparison.Ordinal);
        }

        /// <summary>True when the two names carry different numbers or generation markers.</summary>
        private static bool Distinguished(List<string> a, List<string> b)
        {
            HashSet<string> markersA = new HashSet<string>(a.Where(IsMarker), StringComparer.Ordinal);
            HashSet<string> markersB = new HashSet<string>(b.Where(IsMarker), StringComparer.Ordinal);
            return !markersA.SetEquals(markersB);
        }

        private static bool IsMarker(string token)
        {
            if (token.Any(Char.IsDigit)) return true;
            return EntityNameNormalizer.GenerationMarkers.Contains(token);
        }

        #endregion
    }
}
