namespace Pneuma.Core.Graph.Resolution
{
    /// <summary>A person's decision on a queued entity resolution: why they merged the pair or marked it distinct.</summary>
    public class EntityResolutionDecisionRequest
    {
        #region Public-Members

        /// <summary>Why the decision was made.</summary>
        public string? Reason { get; set; } = null;

        #endregion
    }
}
