namespace Pneuma.Core.Graph.Curation
{
    /// <summary>A request to revert a graph edit.</summary>
    public class GraphEditRevertRequest
    {
        #region Public-Members

        /// <summary>Why the edit is being reverted.</summary>
        public string? Reason { get; set; } = null;

        #endregion
    }
}
