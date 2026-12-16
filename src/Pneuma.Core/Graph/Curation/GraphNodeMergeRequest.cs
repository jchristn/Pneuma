namespace Pneuma.Core.Graph.Curation
{
    /// <summary>A request to merge a node into another node of the same subject.</summary>
    public class GraphNodeMergeRequest
    {
        #region Public-Members

        /// <summary>The node that remains; the merged node's relationships, names, and provenance move onto it.</summary>
        public string? IntoNodeId { get; set; } = null;

        /// <summary>Why the nodes are being merged.</summary>
        public string? Reason { get; set; } = null;

        #endregion
    }
}
