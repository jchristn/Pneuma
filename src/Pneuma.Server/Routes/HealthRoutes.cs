namespace Pneuma.Server.Routes
{
    using System;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Helpers;
    using Pneuma.Core.Observability;
    using Pneuma.Core.Responses;
    using WatsonWebserver;
    using WatsonWebserver.Core;
    using WatsonWebserver.Core.OpenApi;

    /// <summary>
    /// Health and liveness routes (anonymous).
    /// </summary>
    public class HealthRoutes
    {
        private readonly string _Version;
        private readonly DatabaseDriverBase? _Db;
        private readonly Func<bool> _StartupComplete;

        /// <summary>Instantiate health routes.</summary>
        /// <param name="version">Service version.</param>
        /// <param name="db">Database driver the readiness probe checks (null skips the check).</param>
        /// <param name="startupComplete">Returns true once startup has finished (null means always).</param>
        public HealthRoutes(string version, DatabaseDriverBase? db = null, Func<bool>? startupComplete = null)
        {
            _Version = version ?? "0.2.0";
            _Db = db;
            _StartupComplete = startupComplete ?? (() => true);
        }

        /// <summary>Register routes.</summary>
        /// <param name="server">Watson server.</param>
        public void Register(Webserver server)
        {
            if (server == null) throw new ArgumentNullException(nameof(server));

            server.Routes.PreAuthentication.Static.Add(HttpMethod.GET, "/", RootAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Server information", "System"));
            server.Routes.PreAuthentication.Static.Add(HttpMethod.HEAD, "/", RootAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Liveness check", "System"));
            server.Routes.PreAuthentication.Static.Add(HttpMethod.GET, "/v1.0/api/health", HealthAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Health check", "System"));
            server.Routes.PreAuthentication.Static.Add(HttpMethod.GET, "/v1.0/api/health/live", LiveAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Liveness probe: 200 while the process runs", "System"));
            server.Routes.PreAuthentication.Static.Add(HttpMethod.GET, "/v1.0/api/health/ready", ReadyAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Readiness probe: 200 once startup has finished and the database answers, otherwise 503", "System"));
            server.Routes.PreAuthentication.Static.Add(HttpMethod.GET, "/metrics", MetricsAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Prometheus metrics", "System"));
        }

        private async Task MetricsAsync(HttpContextBase ctx)
        {
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "text/plain; version=0.0.4";
            await ctx.Response.Send(PneumaMetrics.Render()).ConfigureAwait(false);
        }

        private async Task RootAsync(HttpContextBase ctx)
        {
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "text/plain";
            await ctx.Response.Send("Pneuma - Pneuma - information brought to life").ConfigureAwait(false);
        }

        private async Task LiveAsync(HttpContextBase ctx)
        {
            await RouteHelper.SendJsonAsync(ctx, 200, new HealthStatusResponse { Status = "live", Instance = InstanceIdentity.Id }).ConfigureAwait(false);
        }

        private async Task ReadyAsync(HttpContextBase ctx)
        {
            if (!_StartupComplete())
            {
                await RouteHelper.SendJsonAsync(ctx, 503, new HealthStatusResponse { Status = "starting", Reason = "Startup has not finished.", Instance = InstanceIdentity.Id }).ConfigureAwait(false);
                return;
            }
            if (_Db != null)
            {
                try
                {
                    await _Db.ExecuteQueryAsync("SELECT 1;", false, ctx.Token).ConfigureAwait(false);
                }
                catch (Exception e) when (!(e is OperationCanceledException))
                {
                    await RouteHelper.SendJsonAsync(ctx, 503, new HealthStatusResponse { Status = "unavailable", Reason = "The database did not answer: " + e.Message, Instance = InstanceIdentity.Id }).ConfigureAwait(false);
                    return;
                }
            }
            await RouteHelper.SendJsonAsync(ctx, 200, new HealthStatusResponse { Status = "ready", Instance = InstanceIdentity.Id }).ConfigureAwait(false);
        }

        private async Task HealthAsync(HttpContextBase ctx)
        {
            HealthResponse health = new HealthResponse { Version = _Version, TimeUtc = DateTime.UtcNow };
            await RouteHelper.SendJsonAsync(ctx, 200, health).ConfigureAwait(false);
        }
    }
}
