namespace Pneuma.Server.Routes
{
    using System;
    using System.Globalization;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Models;
    using Pneuma.Core.Provenance;
    using Pneuma.Core.Security;
    using Pneuma.Server.Services;
    using WatsonWebserver;
    using WatsonWebserver.Core;
    using WatsonWebserver.Core.OpenApi;

    /// <summary>
    /// Tamper-evident provenance routes: re-hash a subject's ingested sources against their recorded SHA-256, and walk
    /// the audit hash chain.
    /// </summary>
    public class ProvenanceRoutes
    {
        #region Private-Members

        private const string _Tag = "Provenance";
        private readonly DatabaseDriverBase _Db;
        private readonly AuthorizationService _Authz;
        private readonly SourceVerifier _Sources;
        private readonly AuditChainVerifier _Chain;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the routes.</summary>
        /// <param name="db">Database driver.</param>
        /// <param name="authz">Authorization service.</param>
        /// <param name="sources">Source verifier.</param>
        /// <param name="chain">Audit chain verifier.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public ProvenanceRoutes(DatabaseDriverBase db, AuthorizationService authz, SourceVerifier sources, AuditChainVerifier chain)
        {
            _Db = db ?? throw new ArgumentNullException(nameof(db));
            _Authz = authz ?? throw new ArgumentNullException(nameof(authz));
            _Sources = sources ?? throw new ArgumentNullException(nameof(sources));
            _Chain = chain ?? throw new ArgumentNullException(nameof(chain));
        }

        #endregion

        #region Public-Methods

        /// <summary>Register routes.</summary>
        /// <param name="server">Watson server.</param>
        /// <exception cref="ArgumentNullException">Thrown when server is null.</exception>
        public void Register(Webserver server)
        {
            if (server == null) throw new ArgumentNullException(nameof(server));

            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.POST, "/v1.0/subjects/{id}/provenance/verify", VerifySourcesAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Re-hash a page of a subject's ingested sources and compare them with their recorded SHA-256 (skip, maxResults)", _Tag));
            server.Routes.PostAuthentication.Static.Add(HttpMethod.GET, "/v1.0/audit/verify", VerifyChainAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Walk the audit hash chain and report the first broken record (system administrators; fromSequence, maxRecords)", _Tag));
        }

        #endregion

        #region Private-Methods

        private static int IntQuery(HttpContextBase ctx, string name, int fallback)
        {
            string? raw = RouteHelper.Query(ctx, name);
            return Int32.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;
        }

        private async Task VerifySourcesAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            string subjectId = RouteHelper.Param(ctx, "id");
            Subject? subject = String.IsNullOrEmpty(rc.TenantId) ? null : await _Db.Subjects.ReadAsync(rc.TenantId!, subjectId, ctx.Token).ConfigureAwait(false);
            if (subject == null)
            {
                await RouteHelper.SendErrorAsync(ctx, 404, "NotFound", "Subject not found.").ConfigureAwait(false);
                return;
            }
            if (!await _Authz.AuthorizeAsync(rc, ResourceTypeEnum.Subject, OperationTypeEnum.Read, subject.Id, ctx.Token).ConfigureAwait(false))
            {
                await RouteHelper.SendErrorAsync(ctx, 403, "Forbidden", "Not permitted.").ConfigureAwait(false);
                return;
            }
            SourceVerificationReport report = await _Sources.VerifySubjectAsync(rc.TenantId!, subject.Id, IntQuery(ctx, "skip", 0), IntQuery(ctx, "maxResults", 50), ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, report).ConfigureAwait(false);
        }

        private async Task VerifyChainAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            // The chain spans every tenant, so only system administrators may walk it.
            if (!rc.IsAdmin && rc.Authentication.PrincipalType != PrincipalTypeEnum.Administrator)
            {
                await RouteHelper.SendErrorAsync(ctx, 403, "Forbidden", "Only system administrators can verify the audit chain.").ConfigureAwait(false);
                return;
            }
            string? from = RouteHelper.Query(ctx, "fromSequence");
            long? fromSequence = Int64.TryParse(from, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) ? parsed : (long?)null;
            AuditChainVerification result = await _Chain.VerifyAsync(fromSequence, IntQuery(ctx, "maxRecords", 10000), ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, result).ConfigureAwait(false);
        }

        #endregion
    }
}
