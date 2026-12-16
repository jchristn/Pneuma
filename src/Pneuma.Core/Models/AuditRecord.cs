namespace Pneuma.Core.Models
{
    using System;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Ingestion.Enums;
    using Pneuma.Core.Helpers;

    /// <summary>
    /// A durable security event: denials, bypasses, session lifecycle, and RBAC changes.
    /// </summary>
    public class AuditRecord
    {
        #region Public-Members

        /// <summary>Audit record identifier (prefix "aud_").</summary>
        public string Id
        {
            get { return _Id; }
            set { if (String.IsNullOrWhiteSpace(value)) throw new ArgumentNullException(nameof(Id)); _Id = value; }
        }

        /// <summary>Event type.</summary>
        public AuditEventTypeEnum EventType { get; set; } = AuditEventTypeEnum.AuthorizationDenied;

        /// <summary>Tenant identifier, if resolvable.</summary>
        public string? TenantId { get; set; } = null;

        /// <summary>User identifier, if resolvable.</summary>
        public string? UserId { get; set; } = null;

        /// <summary>Credential identifier, if resolvable.</summary>
        public string? CredentialId { get; set; } = null;

        /// <summary>Session identifier, if resolvable.</summary>
        public string? SessionId { get; set; } = null;

        /// <summary>Target resource identifier, if resolvable.</summary>
        public string? ResourceId { get; set; } = null;

        /// <summary>Principal type, if resolvable.</summary>
        public PrincipalTypeEnum? PrincipalType { get; set; } = null;

        /// <summary>Authentication scheme, if resolvable.</summary>
        public AuthSchemeEnum? AuthScheme { get; set; } = null;

        /// <summary>Request tracking identifier / correlation identifier.</summary>
        public string? RequestId { get; set; } = null;

        /// <summary>HTTP method.</summary>
        public string? HttpMethod { get; set; } = null;

        /// <summary>URL path.</summary>
        public string? UrlPath { get; set; } = null;

        /// <summary>Source IP address.</summary>
        public string? SourceIp { get; set; } = null;

        /// <summary>Authentication result, if applicable.</summary>
        public AuthenticationResultEnum? AuthenticationResult { get; set; } = null;

        /// <summary>Authorization result, if applicable.</summary>
        public AuthorizationResultEnum? AuthorizationResult { get; set; } = null;

        /// <summary>Required resource type for the denied/evaluated operation.</summary>
        public ResourceTypeEnum? RequiredResourceType { get; set; } = null;

        /// <summary>Required operation for the denied/evaluated operation.</summary>
        public OperationTypeEnum? RequiredOperation { get; set; } = null;

        /// <summary>Free-text denial reason.</summary>
        public string? DenialReason { get; set; } = null;

        /// <summary>Free-text bypass reason when authorization was skipped.</summary>
        public string? BypassReason { get; set; } = null;

        /// <summary>Response status code.</summary>
        public int? StatusCode { get; set; } = null;

        /// <summary>UTC creation timestamp.</summary>
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

        /// <summary>Position in the tamper-evident audit chain, assigned when the record is sealed (null until then).</summary>
        public long? Sequence { get; set; } = null;

        /// <summary>SHA-256 (lowercase hex) of the previous sealed record; 64 zeros for the first record in the chain.</summary>
        public string? PreviousHash { get; set; } = null;

        /// <summary>SHA-256 (lowercase hex) of this record's canonical form, including <see cref="PreviousHash"/>.</summary>
        public string? Hash { get; set; } = null;

        /// <summary>When the record was sealed into the chain (null until then).</summary>
        public DateTime? SealedUtc { get; set; } = null;

        #endregion

        #region Private-Members

        private string _Id = IdGenerator.GenerateAuditId();

        #endregion
    }
}
