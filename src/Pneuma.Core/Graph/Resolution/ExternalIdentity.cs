namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Integrations.Abstractions;

    /// <summary>
    /// The keys a graph node has in structured sources (a row's primary key, a person's account id). Each key is a tag of its
    /// own, like an alias, so a node may have several and is found by an exact tag search.
    /// </summary>
    public static class ExternalIdentity
    {
        #region Public-Members

        /// <summary>The value of every identity tag.</summary>
        public const string TagValue = "true";

        #endregion

        #region Private-Members

        // LiteGraph cuts tag keys at 256 characters; a cut key could match another entity's.
        private const int _MaxKeyLength = 240;

        #endregion

        #region Public-Methods

        /// <summary>The tag that marks a node as having a key.</summary>
        /// <param name="keySpace">What the key identifies.</param>
        /// <param name="externalId">The key.</param>
        /// <returns>The tag's key.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null or empty.</exception>
        public static string TagFor(string keySpace, string externalId)
        {
            if (String.IsNullOrEmpty(externalId)) throw new ArgumentNullException(nameof(externalId));
            string tag = SpacePrefix(keySpace) + externalId;
            if (tag.Length <= _MaxKeyLength) return tag;
            return SpacePrefix(keySpace) + "sha256-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(externalId))).ToLowerInvariant();
        }

        /// <summary>True when a tag key is an identity tag.</summary>
        /// <param name="key">The tag key.</param>
        /// <returns>True for an identity tag.</returns>
        public static bool IsIdentityTag(string? key)
        {
            return key != null && key.StartsWith(Ontology.ExternalIdTagPrefix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True when the candidate has a key.</summary>
        /// <param name="candidate">The candidate.</param>
        /// <returns>True when it has both a key space and a key.</returns>
        public static bool IsIdentified(CandidateNode candidate)
        {
            return candidate != null && !String.IsNullOrEmpty(candidate.KeySpace) && !String.IsNullOrEmpty(candidate.ExternalId);
        }

        /// <summary>Find the subject's node that has the candidate's key.</summary>
        /// <param name="graph">The tenant's graph repository.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="candidate">A candidate with a key.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The node, or null.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="graph"/> or <paramref name="candidate"/> is null.</exception>
        public static async Task<GraphNode?> FindAsync(IGraphRepository graph, string subjectId, CandidateNode candidate, CancellationToken token)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            Dictionary<string, string> tags = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { Ontology.TagSubjectId, subjectId },
                { Ontology.TagNodeType, candidate.NodeType },
                { TagFor(candidate.KeySpace!, candidate.ExternalId!), TagValue }
            };
            List<GraphNode> found = await graph.SearchNodesByTagsAsync(tags, 1, token).ConfigureAwait(false);
            return found.FirstOrDefault(n => n != null && !String.IsNullOrEmpty(n.Id));
        }

        /// <summary>
        /// True when a node cannot be the candidate: it has other keys in the candidate's key space, and not the candidate's.
        /// </summary>
        /// <param name="node">The existing node.</param>
        /// <param name="candidate">The candidate.</param>
        /// <returns>True when they are different entities.</returns>
        public static bool Conflicts(GraphNode? node, CandidateNode candidate)
        {
            if (node?.Tags == null || !IsIdentified(candidate)) return false;
            if (node.Tags.ContainsKey(TagFor(candidate.KeySpace!, candidate.ExternalId!))) return false;
            string prefix = SpacePrefix(candidate.KeySpace!);
            return node.Tags.Keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal));
        }

        /// <summary>True when two candidates have different keys in one key space.</summary>
        /// <param name="a">First candidate.</param>
        /// <param name="b">Second candidate.</param>
        /// <returns>True when they are different entities.</returns>
        public static bool Conflicts(CandidateNode a, CandidateNode b)
        {
            return IsIdentified(a) && IsIdentified(b)
                && String.Equals(SpacePrefix(a.KeySpace!), SpacePrefix(b.KeySpace!), StringComparison.Ordinal)
                && !String.Equals(a.ExternalId, b.ExternalId, StringComparison.Ordinal);
        }

        /// <summary>True when a node is known only by its key so far.</summary>
        /// <param name="node">The node.</param>
        /// <returns>True for a placeholder.</returns>
        public static bool IsPlaceholder(GraphNode? node)
        {
            return node?.Tags != null && node.Tags.ContainsKey(Ontology.TagPlaceholder);
        }

        /// <summary>Give a node the keys of another node that is being merged into it.</summary>
        /// <param name="target">The node that remains.</param>
        /// <param name="source">The node being merged away.</param>
        public static void Inherit(GraphNode target, GraphNode source)
        {
            if (target?.Tags == null || source?.Tags == null) return;
            List<string> keys = source.Tags.Keys.Where(k => IsIdentityTag(k)).ToList();
            foreach (string key in keys) target.Tags[key] = TagValue;
            if (keys.Count > 0) target.Tags[Ontology.TagStructured] = "true";
        }

        #endregion

        #region Private-Methods

        private static string SpacePrefix(string keySpace)
        {
            if (String.IsNullOrWhiteSpace(keySpace)) throw new ArgumentNullException(nameof(keySpace));
            string space = keySpace.Trim().ToLowerInvariant().Replace(':', '_');
            if (space.Length > 100) space = space.Substring(0, 100);
            return Ontology.ExternalIdTagPrefix + space + ":";
        }

        #endregion
    }
}
