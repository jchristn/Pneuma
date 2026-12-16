namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Serialization;

    /// <summary>
    /// Reads and writes a node's aliases: an <c>alias.&lt;normalized form&gt;</c> = <c>true</c> tag per name (so an exact tag
    /// search finds the node by any of its names) and the <c>aliases</c> tag, a JSON array of the display names.
    /// </summary>
    public static class EntityAliases
    {
        #region Public-Members

        /// <summary>The value of an alias key tag.</summary>
        public const string AliasKeyValue = "true";

        /// <summary>The most display names kept on one node; further names still get a key tag.</summary>
        public const int MaxDisplayAliases = 50;

        #endregion

        #region Public-Methods

        /// <summary>True when a tag key is an alias key tag or the display-alias tag.</summary>
        /// <param name="key">Tag key.</param>
        /// <returns>True for alias tags.</returns>
        public static bool IsAliasTag(string? key)
        {
            if (String.IsNullOrEmpty(key)) return false;
            return String.Equals(key, Ontology.TagAliases, StringComparison.OrdinalIgnoreCase)
                || key!.StartsWith(Ontology.AliasTagPrefix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The node's display aliases (from the <c>aliases</c> tag); empty when there are none or the tag is unreadable.</summary>
        /// <param name="node">The node.</param>
        /// <returns>The display names.</returns>
        public static List<string> DisplayAliases(GraphNode? node)
        {
            if (node == null || node.Tags == null) return new List<string>();
            if (!node.Tags.TryGetValue(Ontology.TagAliases, out string? raw) || String.IsNullOrWhiteSpace(raw)) return new List<string>();
            try
            {
                List<string>? names = Json.Deserialize<List<string>>(raw);
                return names == null ? new List<string>() : names.Where(n => !String.IsNullOrWhiteSpace(n)).ToList();
            }
            catch (Exception)
            {
                return new List<string>();
            }
        }

        /// <summary>True when the node carries an alias key for the normalized form.</summary>
        /// <param name="node">The node.</param>
        /// <param name="normalized">A normalized name.</param>
        /// <returns>True when present.</returns>
        public static bool HasAliasKey(GraphNode node, string normalized)
        {
            if (node == null || node.Tags == null) return false;
            string? key = EntityNameNormalizer.AliasKeyForNormalized(normalized);
            return key != null && node.Tags.ContainsKey(key);
        }

        /// <summary>
        /// Add names as aliases of a node: a key tag per normalized form, and each name not already among the node's name,
        /// canonical name, or display aliases to the display list.
        /// </summary>
        /// <param name="node">The node to change.</param>
        /// <param name="names">Names to add; blanks are ignored.</param>
        /// <returns>True when the node's tags changed.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="node"/> is null.</exception>
        public static bool Add(GraphNode node, IEnumerable<string?> names)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            if (node.Tags == null) node.Tags = new Dictionary<string, string>();
            if (names == null) return false;

            bool changed = false;
            List<string> display = DisplayAliases(node);
            bool displayChanged = false;
            foreach (string? name in names)
            {
                if (String.IsNullOrWhiteSpace(name)) continue;
                string trimmed = name!.Trim();
                string? key = EntityNameNormalizer.AliasKey(trimmed);
                if (key != null && !node.Tags.ContainsKey(key))
                {
                    node.Tags[key] = AliasKeyValue;
                    changed = true;
                }
                bool known = String.Equals(trimmed, node.Name, StringComparison.OrdinalIgnoreCase)
                    || String.Equals(trimmed, node.CanonicalName, StringComparison.OrdinalIgnoreCase)
                    || display.Any(d => String.Equals(d, trimmed, StringComparison.OrdinalIgnoreCase));
                if (!known && display.Count < MaxDisplayAliases)
                {
                    display.Add(trimmed);
                    displayChanged = true;
                }
            }
            if (displayChanged)
            {
                node.Tags[Ontology.TagAliases] = Json.Serialize(display);
                changed = true;
            }
            return changed;
        }

        /// <summary>True when a display name is already known for the node (its name, canonical name, or a display alias).</summary>
        /// <param name="node">The node.</param>
        /// <param name="name">The display name.</param>
        /// <returns>True when known.</returns>
        public static bool IsKnownName(GraphNode node, string? name)
        {
            if (node == null || String.IsNullOrWhiteSpace(name)) return false;
            string trimmed = name!.Trim();
            return String.Equals(trimmed, node.Name, StringComparison.OrdinalIgnoreCase)
                || String.Equals(trimmed, node.CanonicalName, StringComparison.OrdinalIgnoreCase)
                || DisplayAliases(node).Any(d => String.Equals(d, trimmed, StringComparison.OrdinalIgnoreCase));
        }

        #endregion
    }
}
