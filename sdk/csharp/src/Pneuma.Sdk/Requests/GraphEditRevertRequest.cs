namespace Pneuma.Sdk.Requests
{
    using System;

    /// <summary>Request to revert a graph edit.</summary>
    public class GraphEditRevertRequest
    {
        /// <summary>Free-text reason recorded on the reverting edit.</summary>
        public string? Reason { get; set; } = null;
    }
}
