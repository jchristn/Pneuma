namespace Pneuma.Sdk.Requests
{
    using System;

    /// <summary>Request to resolve an entity resolution under review (merge or mark distinct).</summary>
    public class EntityResolutionDecisionRequest
    {
        /// <summary>Free-text reason recorded on the decision.</summary>
        public string? Reason { get; set; } = null;
    }
}
