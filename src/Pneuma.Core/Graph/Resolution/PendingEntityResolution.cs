namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using Pneuma.Core.Models;

    /// <summary>
    /// An entity resolution outcome waiting to be stored: the record, and the candidate it belongs to so the graph merge can
    /// fill in the node it created for the candidate.
    /// </summary>
    public class PendingEntityResolution
    {
        #region Public-Members

        /// <summary>The candidate node's reference in the candidate subgraph.</summary>
        public string CandidateRef { get; set; } = String.Empty;

        /// <summary>The outcome to store.</summary>
        public EntityResolution Record
        {
            get { return _Record; }
            set { _Record = value ?? throw new ArgumentNullException(nameof(Record)); }
        }

        /// <summary>True when the record needs the id of the node created for the candidate (Review and Distinct outcomes).</summary>
        public bool NeedsCreatedNode { get; set; } = false;

        #endregion

        #region Private-Members

        private EntityResolution _Record = new EntityResolution();

        #endregion
    }
}
