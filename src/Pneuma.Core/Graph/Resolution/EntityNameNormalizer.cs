namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Security.Cryptography;
    using System.Text;
    using Pneuma.Core.Ingestion.Graph;

    /// <summary>
    /// Reduces an entity name to the form names are compared and aliases are keyed by: no diacritics, lower case, no
    /// punctuation, no trailing parenthetical (such as life dates), no leading "the" or honorific, and no trailing corporate
    /// or degree suffix. "Dr. Margit Øster-Lind (1922–2004)" and "Margit Oster-Lind" both become "margit oster lind".
    /// </summary>
    public static class EntityNameNormalizer
    {
        #region Public-Members

        /// <summary>The longest normalized form used whole in an alias tag key; longer forms are cut and hashed.</summary>
        public const int MaxAliasKeyLength = 200;

        /// <summary>Leading honorifics removed from a name.</summary>
        public static readonly IReadOnlyCollection<string> Honorifics = new HashSet<string>(StringComparer.Ordinal)
        {
            "dr", "doctor", "mr", "mrs", "ms", "mx", "miss", "prof", "professor", "sir", "dame", "lord", "lady", "rev", "reverend", "hon"
        };

        /// <summary>Trailing degree and post-nominal suffixes removed from a name.</summary>
        public static readonly IReadOnlyCollection<string> DegreeSuffixes = new HashSet<string>(StringComparer.Ordinal)
        {
            "phd", "md", "esq"
        };

        /// <summary>Trailing corporate suffixes removed from a name (repeatedly, so "Co Ltd" goes too).</summary>
        public static readonly IReadOnlyCollection<string> CorporateSuffixes = new HashSet<string>(StringComparer.Ordinal)
        {
            "inc", "incorporated", "ltd", "limited", "llc", "llp", "plc", "co", "corp", "corporation", "company",
            "gmbh", "ag", "sa", "nv", "bv", "pty", "srl", "spa"
        };

        /// <summary>
        /// Tokens that tell generations or editions apart; two names that differ in them are different entities. Single-letter
        /// numerals (v, x) are left out because they are usually initials.
        /// </summary>
        public static readonly IReadOnlyCollection<string> GenerationMarkers = new HashSet<string>(StringComparer.Ordinal)
        {
            "jr", "sr", "junior", "senior", "ii", "iii", "iv", "vi", "vii", "viii", "ix"
        };

        #endregion

        #region Public-Methods

        /// <summary>Normalize a name.</summary>
        /// <param name="name">The name, which may be null.</param>
        /// <returns>The normalized form: lower-case tokens joined by single spaces (empty for a blank name).</returns>
        public static string Normalize(string? name)
        {
            return String.Join(" ", Tokens(name));
        }

        /// <summary>Normalize a name into its tokens.</summary>
        /// <param name="name">The name, which may be null.</param>
        /// <returns>The normalized tokens (empty for a blank name).</returns>
        public static List<string> Tokens(string? name)
        {
            List<string> raw = RawTokens(name);
            if (raw.Count == 0) return raw;

            List<string> tokens = new List<string>(raw);
            if (tokens.Count > 1 && tokens[0] == "the") tokens.RemoveAt(0);
            while (tokens.Count > 1 && Honorifics.Contains(tokens[0])) tokens.RemoveAt(0);
            while (tokens.Count > 1 && (CorporateSuffixes.Contains(tokens[tokens.Count - 1]) || DegreeSuffixes.Contains(tokens[tokens.Count - 1])))
            {
                tokens.RemoveAt(tokens.Count - 1);
            }
            return tokens.Count == 0 ? raw : tokens;
        }

        /// <summary>The alias tag key for a name: <c>alias.</c> plus its normalized form, hashed when very long.</summary>
        /// <param name="name">The name.</param>
        /// <returns>The tag key, or null when the name normalizes to nothing.</returns>
        public static string? AliasKey(string? name)
        {
            string normalized = Normalize(name);
            return AliasKeyForNormalized(normalized);
        }

        /// <summary>The alias tag key for an already normalized form.</summary>
        /// <param name="normalized">The normalized form.</param>
        /// <returns>The tag key, or null when the form is empty.</returns>
        public static string? AliasKeyForNormalized(string? normalized)
        {
            if (String.IsNullOrWhiteSpace(normalized)) return null;
            string form = normalized!;
            if (form.Length > MaxAliasKeyLength)
            {
                string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(form))).ToLowerInvariant().Substring(0, 16);
                form = form.Substring(0, 180) + "#" + hash;
            }
            return Ontology.AliasTagPrefix + form;
        }

        #endregion

        #region Private-Methods

        private static List<string> RawTokens(string? name)
        {
            List<string> tokens = new List<string>();
            if (String.IsNullOrWhiteSpace(name)) return tokens;

            string text = StripTrailingBrackets(name!.Trim());
            string decomposed = text.Normalize(NormalizationForm.FormKD);
            StringBuilder sb = new StringBuilder(decomposed.Length);
            foreach (char c in decomposed)
            {
                UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(c);
                if (category == UnicodeCategory.NonSpacingMark || category == UnicodeCategory.SpacingCombiningMark || category == UnicodeCategory.EnclosingMark) continue;
                if (c == '&') { sb.Append(" and "); continue; }
                if (c == 'ø' || c == 'Ø') { sb.Append('o'); continue; }
                if (c == 'ß') { sb.Append("ss"); continue; }
                if (c == 'æ' || c == 'Æ') { sb.Append("ae"); continue; }
                if (c == 'œ' || c == 'Œ') { sb.Append("oe"); continue; }
                if (c == 'ł' || c == 'Ł') { sb.Append('l'); continue; }
                if (c == 'đ' || c == 'Đ') { sb.Append('d'); continue; }
                if (Char.IsLetterOrDigit(c)) sb.Append(Char.ToLowerInvariant(c));
                else if (c == '\'' || c == '’') continue;
                else sb.Append(' ');
            }

            string[] parts = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // Join runs of single letters ("i b m" from "I.B.M.") into one token; a lone initial stays as it is.
            int i = 0;
            while (i < parts.Length)
            {
                if (parts[i].Length == 1 && Char.IsLetter(parts[i][0]))
                {
                    int j = i;
                    StringBuilder run = new StringBuilder();
                    while (j < parts.Length && parts[j].Length == 1 && Char.IsLetter(parts[j][0]))
                    {
                        run.Append(parts[j]);
                        j++;
                    }
                    if (run.Length >= 2 && IsDotted(text)) tokens.Add(run.ToString());
                    else
                    {
                        for (int k = i; k < j; k++) tokens.Add(parts[k]);
                    }
                    i = j;
                    continue;
                }
                tokens.Add(parts[i]);
                i++;
            }
            return tokens;
        }

        /// <summary>
        /// True when the original text writes letters separated by periods with no spaces ("I.B.M."), so a run of single
        /// letters is an acronym; "J. R. Tolkien" (spaced initials) keeps its letters apart.
        /// </summary>
        private static bool IsDotted(string text)
        {
            for (int i = 0; i + 3 < text.Length; i++)
            {
                if (Char.IsLetter(text[i]) && text[i + 1] == '.' && Char.IsLetter(text[i + 2]) && text[i + 3] == '.') return true;
            }
            return false;
        }

        private static string StripTrailingBrackets(string text)
        {
            string current = text;
            while (current.Length > 0)
            {
                char last = current[current.Length - 1];
                char open = last == ')' ? '(' : (last == ']' ? '[' : '\0');
                if (open == '\0') break;
                int start = current.LastIndexOf(open);
                if (start <= 0) break;
                current = current.Substring(0, start).TrimEnd(' ', ',', ';', '-', '–', '—');
            }
            return current.Length == 0 ? text : current;
        }

        #endregion
    }
}
