namespace Pneuma.Core.Responses
{
    using System;

    /// <summary>A liveness or readiness probe answer.</summary>
    public class HealthStatusResponse
    {
        #region Public-Members

        /// <summary>live, ready, starting, or unavailable.</summary>
        public string Status { get; set; } = "live";

        /// <summary>Why the server is not ready (null when it is).</summary>
        public string? Reason { get; set; } = null;

        /// <summary>This server instance's identifier.</summary>
        public string? Instance { get; set; } = null;

        #endregion
    }
}
