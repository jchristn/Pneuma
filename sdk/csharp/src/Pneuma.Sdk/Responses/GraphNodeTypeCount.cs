namespace Pneuma.Sdk.Responses
{
    using System;

    /// <summary>A node type and how many nodes of that type a subject has.</summary>
    public class GraphNodeTypeCount
    {
        /// <summary>Node type.</summary>
        public string Type { get; set; } = string.Empty;

        /// <summary>Number of nodes of this type.</summary>
        public int Count { get; set; } = 0;
    }
}
