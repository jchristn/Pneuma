namespace Pneuma.Core.Graph.Resolution
{
    using System.Collections.Generic;

    /// <summary>What entity resolution did to one job's candidate subgraph.</summary>
    public class EntityResolutionOutcome
    {
        /// <summary>Outcomes to store once the graph merge knows the node ids.</summary>
        public List<PendingEntityResolution> Pending { get; set; } = new List<PendingEntityResolution>();

        /// <summary>Candidates that matched an existing node's canonical name exactly (left to the graph merge).</summary>
        public int Exact { get; set; } = 0;

        /// <summary>Candidates resolved by an alias.</summary>
        public int Alias { get; set; } = 0;

        /// <summary>Candidates resolved by name similarity at or above the auto-merge threshold.</summary>
        public int Similarity { get; set; } = 0;

        /// <summary>Candidates resolved because the model said they are the same.</summary>
        public int Model { get; set; } = 0;

        /// <summary>Candidates folded into another candidate of the same job.</summary>
        public int WithinJob { get; set; } = 0;

        /// <summary>Pairs queued for review.</summary>
        public int Review { get; set; } = 0;

        /// <summary>Pairs the model judged different.</summary>
        public int Distinct { get; set; } = 0;

        /// <summary>Candidates left as new entities.</summary>
        public int New { get; set; } = 0;

        /// <summary>Model calls made.</summary>
        public int ModelCalls { get; set; } = 0;

        /// <summary>Remembered Distinct pairs that were skipped.</summary>
        public int DistinctSkipped { get; set; } = 0;
    }
}
