namespace Pneuma.Core.Graph.Curation
{
    using System;

    /// <summary>Who is making a graph change, for the edit record and the audit trail.</summary>
    public class GraphCurationActor
    {
        #region Public-Members

        /// <summary>The caller's tenant.</summary>
        public string TenantId
        {
            get { return _TenantId; }
            set { if (String.IsNullOrWhiteSpace(value)) throw new ArgumentNullException(nameof(TenantId)); _TenantId = value; }
        }

        /// <summary>The caller's user identifier (null for an API key without a user).</summary>
        public string? UserId { get; set; } = null;

        /// <summary>HTTP method of the request, for the audit record (null from MCP).</summary>
        public string? HttpMethod { get; set; } = null;

        /// <summary>URL path of the request, for the audit record.</summary>
        public string? UrlPath { get; set; } = null;

        /// <summary>Source IP of the request, for the audit record.</summary>
        public string? SourceIp { get; set; } = null;

        #endregion

        #region Private-Members

        private string _TenantId = "tenant";

        #endregion
    }
}
