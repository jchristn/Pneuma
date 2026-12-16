namespace Pneuma.Core.Ingestion.Graph
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Models;

    /// <summary>
    /// The facts a subject's curators deleted, in a form the graph merge can test candidates against quickly. Loaded once
    /// per ingestion job.
    /// </summary>
    public class GraphSuppressionSet
    {
        #region Public-Members

        /// <summary>The most suppressions loaded for one subject.</summary>
        public const int MaxSuppressions = 20000;

        /// <summary>Number of suppressed nodes.</summary>
        public int NodeCount
        {
            get { return _Nodes.Count; }
        }

        /// <summary>Number of suppressed edges.</summary>
        public int EdgeCount
        {
            get { return _Edges.Count; }
        }

        #endregion

        #region Private-Members

        private readonly HashSet<string> _Nodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _Edges = new HashSet<string>(StringComparer.Ordinal);

        #endregion

        #region Constructors-and-Factories

        /// <summary>Build a set from suppressions.</summary>
        /// <param name="suppressions">The subject's suppressions.</param>
        /// <exception cref="ArgumentNullException">Thrown when suppressions is null.</exception>
        public GraphSuppressionSet(IEnumerable<GraphSuppression> suppressions)
        {
            if (suppressions == null) throw new ArgumentNullException(nameof(suppressions));
            foreach (GraphSuppression suppression in suppressions)
            {
                if (suppression.EntityKind == GraphEntityKindEnum.Node)
                {
                    if (!String.IsNullOrEmpty(suppression.NodeType) && !String.IsNullOrEmpty(suppression.CanonicalName))
                    {
                        _Nodes.Add(NodeKey(suppression.NodeType!, suppression.CanonicalName!));
                    }
                }
                else if (!String.IsNullOrEmpty(suppression.FromNodeId) && !String.IsNullOrEmpty(suppression.ToNodeId) && !String.IsNullOrEmpty(suppression.EdgeType))
                {
                    _Edges.Add(EdgeKey(suppression.FromNodeId!, suppression.ToNodeId!, suppression.EdgeType!));
                }
            }
        }

        /// <summary>Load a subject's suppressions.</summary>
        /// <param name="db">Database driver.</param>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The suppression set.</returns>
        /// <exception cref="ArgumentNullException">Thrown when db is null.</exception>
        public static async Task<GraphSuppressionSet> LoadAsync(DatabaseDriverBase db, string tenantId, string subjectId, CancellationToken token)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            List<GraphSuppression> list = await db.GraphSuppressions.EnumerateBySubjectAsync(tenantId, subjectId, 0, MaxSuppressions, token).ConfigureAwait(false);
            return new GraphSuppressionSet(list);
        }

        #endregion

        #region Public-Methods

        /// <summary>Whether a node with this type and canonical name was suppressed.</summary>
        /// <param name="nodeType">Node type.</param>
        /// <param name="canonicalName">Canonical name.</param>
        /// <returns>True when suppressed.</returns>
        public bool IsNodeSuppressed(string nodeType, string canonicalName)
        {
            if (_Nodes.Count == 0 || String.IsNullOrEmpty(nodeType) || String.IsNullOrEmpty(canonicalName)) return false;
            return _Nodes.Contains(NodeKey(nodeType, canonicalName));
        }

        /// <summary>Whether an edge between these nodes with this type was suppressed.</summary>
        /// <param name="fromNodeId">Source node identifier.</param>
        /// <param name="toNodeId">Target node identifier.</param>
        /// <param name="edgeType">Edge type.</param>
        /// <returns>True when suppressed.</returns>
        public bool IsEdgeSuppressed(string fromNodeId, string toNodeId, string edgeType)
        {
            if (_Edges.Count == 0) return false;
            return _Edges.Contains(EdgeKey(fromNodeId, toNodeId, edgeType));
        }

        #endregion

        #region Private-Methods

        private static string NodeKey(string nodeType, string canonicalName)
        {
            return nodeType.Trim() + "\u001f" + canonicalName.Trim();
        }

        private static string EdgeKey(string fromNodeId, string toNodeId, string edgeType)
        {
            // Node ids match exactly; edge types match regardless of case (the merger canonicalizes them, a curator may not).
            return fromNodeId + "\u001f" + toNodeId + "\u001f" + edgeType.Trim().ToUpperInvariant();
        }

        #endregion
    }
}
