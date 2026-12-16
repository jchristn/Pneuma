namespace Pneuma.Sdk.Requests
{
    using System;

    /// <summary>Request to merge a knowledge-graph node into another node.</summary>
    public class GraphNodeMergeRequest
    {
        #region Public-Members

        /// <summary>Identifier of the node that survives the merge.</summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public string IntoNodeId
        {
            get
            {
                return _IntoNodeId;
            }
            set
            {
                if (value == null) throw new ArgumentNullException(nameof(IntoNodeId));
                _IntoNodeId = value;
            }
        }

        /// <summary>Free-text reason recorded on the merge edit.</summary>
        public string? Reason { get; set; } = null;

        #endregion

        #region Private-Members

        private string _IntoNodeId = string.Empty;

        #endregion
    }
}
