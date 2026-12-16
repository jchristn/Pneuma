namespace Pneuma.Core.Enums
{
    using System.Text.Json.Serialization;

    /// <summary>
    /// Security-relevant event types recorded in the audit stream.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum AuditEventTypeEnum
    {
        /// <summary>Authentication succeeded.</summary>
        AuthSuccess,
        /// <summary>Authentication failed.</summary>
        AuthFailure,
        /// <summary>A session token was issued.</summary>
        SessionIssued,
        /// <summary>A session token was refreshed.</summary>
        SessionRefreshed,
        /// <summary>A session token was revoked.</summary>
        SessionRevoked,
        /// <summary>A credential was used to authenticate.</summary>
        CredentialUsed,
        /// <summary>Authorization was denied.</summary>
        AuthorizationDenied,
        /// <summary>Authorization was bypassed through an approved administrative path.</summary>
        AuthorizationBypass,
        /// <summary>A role, permission, or assignment changed.</summary>
        RoleChanged,
        /// <summary>A URL was refused by the fetch-safety policy (a disallowed scheme or a private address).</summary>
        FetchBlocked,
        /// <summary>A crawl plan's credentials or security-relevant settings changed.</summary>
        CrawlPlanSecurityChanged,
        /// <summary>An ontology version was approved or retired, or a subject's pinned ontology version changed.</summary>
        OntologyGovernance,
        /// <summary>A node or edge in a subject's knowledge graph was created, changed, deleted, or reverted by a person.</summary>
        GraphEdit
    }
}
