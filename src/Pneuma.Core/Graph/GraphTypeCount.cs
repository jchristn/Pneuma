namespace Pneuma.Core.Graph
{
    using System;

    /// <summary>How many nodes of one type a subject's graph holds.</summary>
    public class GraphTypeCount
    {
        #region Public-Members

        /// <summary>The node type.</summary>
        public string Type { get; set; } = String.Empty;

        /// <summary>Number of nodes of that type.</summary>
        public int Count { get; set; } = 0;

        #endregion
    }
}
