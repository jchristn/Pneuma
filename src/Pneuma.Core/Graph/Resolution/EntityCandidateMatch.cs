namespace Pneuma.Core.Graph.Resolution
{
    using System;

    /// <summary>An existing node scored against an extracted entity.</summary>
    public class EntityCandidateMatch
    {
        #region Public-Members

        /// <summary>The existing node.</summary>
        public GraphNode Node
        {
            get { return _Node; }
            set { _Node = value ?? throw new ArgumentNullException(nameof(Node)); }
        }

        /// <summary>The best name similarity between the entity and any of the node's names, 0 to 1.</summary>
        public double Score { get; set; } = 0.0;

        #endregion

        #region Private-Members

        private GraphNode _Node = new GraphNode();

        #endregion
    }
}
