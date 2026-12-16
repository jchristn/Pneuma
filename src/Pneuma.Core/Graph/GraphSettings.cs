namespace Pneuma.Core.Graph
{
    using System;

    /// <summary>Limits for the graph explorer.</summary>
    public class GraphSettings
    {
        #region Public-Members

        /// <summary>Most nodes read when listing or counting a subject's graph (100 to 50000, default 5000).</summary>
        public int MaxEnumerateNodes
        {
            get { return _MaxEnumerateNodes; }
            set { _MaxEnumerateNodes = Math.Clamp(value, 100, 50000); }
        }

        /// <summary>Most nodes a shortest-path search visits (50 to 5000, default 500).</summary>
        public int MaxPathVisited
        {
            get { return _MaxPathVisited; }
            set { _MaxPathVisited = Math.Clamp(value, 50, 5000); }
        }

        #endregion

        #region Private-Members

        private int _MaxEnumerateNodes = 5000;
        private int _MaxPathVisited = 500;

        #endregion
    }
}
