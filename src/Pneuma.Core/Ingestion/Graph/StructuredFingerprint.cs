namespace Pneuma.Core.Ingestion.Graph
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;

    /// <summary>Hashes content together with its structured facts, so a changed relationship re-ingests text that did not change.</summary>
    internal static class StructuredFingerprint
    {
        #region Public-Methods

        /// <summary>The hash of the content and the facts.</summary>
        /// <param name="contentHash">The content's own hash.</param>
        /// <param name="facts">The structured facts.</param>
        /// <param name="usesModel">Whether a model also reads the content.</param>
        /// <returns>A hexadecimal SHA-256.</returns>
        internal static string Combine(string contentHash, CandidateSubgraph facts, bool usesModel)
        {
            StringBuilder text = new StringBuilder();
            Add(text, contentHash, usesModel ? "model" : "mapped");
            foreach (CandidateNode node in facts.Nodes)
            {
                Add(text, "node", node.Ref, node.NodeType, node.Name, node.CanonicalName, node.Content, node.KeySpace, node.ExternalId, node.IsPrimary ? "1" : "0");
                AddTags(text, node.Tags);
            }
            foreach (CandidateEdge edge in facts.Edges)
            {
                Add(text, "edge", edge.FromRef, edge.ToRef, edge.EdgeType, edge.ValidFrom, edge.ValidTo, edge.AssertionKey, edge.Confidence.ToString("R", CultureInfo.InvariantCulture));
                AddTags(text, edge.Tags);
            }
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
        }

        #endregion

        #region Private-Methods

        private static void AddTags(StringBuilder text, Dictionary<string, string> tags)
        {
            foreach (KeyValuePair<string, string> tag in tags.OrderBy(t => t.Key, StringComparer.Ordinal)) Add(text, tag.Key, tag.Value);
        }

        private static void Add(StringBuilder text, params string?[] values)
        {
            foreach (string? value in values) text.Append(value == null ? "-" : value.Length.ToString(CultureInfo.InvariantCulture) + ":" + value).Append('\u001f');
            text.Append('\u001e');
        }

        #endregion
    }
}
