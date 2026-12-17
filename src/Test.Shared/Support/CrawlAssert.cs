namespace Test.Shared.Support
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling;
    using Pneuma.Core.Crawling.Crawlers;
    using Pneuma.Core.Crawling.Crawlers.Rest;
    using Pneuma.Core.Ingestion.Configuration;
    using Pneuma.Core.Integrations.Implementations;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Models;

    /// <summary>Helpers shared by the REST crawler suites.</summary>
    public static class CrawlAssert
    {
        #region Public-Methods

        /// <summary>A crawler HTTP client that may reach loopback stubs.</summary>
        /// <returns>The client; the caller disposes it.</returns>
        public static CrawlHttpClient LoopbackHttp()
        {
            return new CrawlHttpClient(new FetchSafetyPolicy(new FetchSafetySettings { AllowedPrivateHosts = new List<string> { "127.0.0.1" } }));
        }

        /// <summary>A REST client that retries at once, three times.</summary>
        /// <param name="http">HTTP client.</param>
        /// <returns>The client.</returns>
        public static CrawlRestClient Rest(CrawlHttpClient http)
        {
            return new CrawlRestClient(http, new CrawlRestRetryPolicy { MaxRetries = 3, BaseDelay = TimeSpan.Zero });
        }

        /// <summary>Fail unless a condition holds.</summary>
        /// <param name="condition">The condition.</param>
        /// <param name="what">What was expected.</param>
        /// <exception cref="InvalidOperationException">Thrown when it does not hold.</exception>
        public static void Expect(bool condition, string what)
        {
            if (!condition) throw new InvalidOperationException("Expected: " + what);
        }

        /// <summary>Check an operation's counts and that it succeeded.</summary>
        /// <param name="operation">The operation.</param>
        /// <param name="added">Added.</param>
        /// <param name="updated">Updated.</param>
        /// <param name="deleted">Deleted.</param>
        /// <param name="unchanged">Unchanged.</param>
        /// <param name="what">Which run this is.</param>
        /// <exception cref="InvalidOperationException">Thrown when they differ.</exception>
        public static void Counts(CrawlOperation operation, int added, int updated, int deleted, int unchanged, string what)
        {
            Expect(operation.Status == Pneuma.Core.Enums.CrawlOperationStatusEnum.Succeeded && operation.Added == added && operation.Updated == updated && operation.Deleted == deleted && operation.Unchanged == unchanged,
                what + ": +" + added + " ~" + updated + " -" + deleted + " =" + unchanged + ", got " + operation.Status + " +" + operation.Added + " ~" + operation.Updated + " -" + operation.Deleted + " =" + operation.Unchanged + " skipped " + operation.Skipped + " failed " + operation.Failed + " " + operation.Error);
        }

        /// <summary>A connectivity result as text.</summary>
        /// <param name="result">The result.</param>
        /// <returns>The text.</returns>
        public static string Describe(ConnectivityResult result)
        {
            return String.Join("; ", result.Layers.Select(l => l.Name + "=" + (l.Success ? "ok" : "FAILED") + " " + l.Message));
        }

        /// <summary>A subject's nodes of one type.</summary>
        /// <param name="rig">The rig.</param>
        /// <param name="type">Node type.</param>
        /// <param name="ct">Cancellation token.</param>
        /// <returns>The nodes.</returns>
        public static async Task<List<GraphNode>> NodesAsync(CrawlTestRig rig, string type, CancellationToken ct)
        {
            List<GraphNode> nodes = await rig.H.Graph.SearchNodesByTagsAsync(new Dictionary<string, string> { { Ontology.TagSubjectId, rig.H.SubjectId } }, 1000, ct).ConfigureAwait(false);
            return nodes.Where(n => n.NodeType == type).ToList();
        }

        /// <summary>A subject's relationships of one type as "from > to" names, sorted.</summary>
        /// <param name="rig">The rig.</param>
        /// <param name="edgeType">Relationship type.</param>
        /// <param name="ct">Cancellation token.</param>
        /// <returns>The relationships, separated by "; ".</returns>
        public static async Task<string> EdgesAsync(CrawlTestRig rig, string edgeType, CancellationToken ct)
        {
            List<GraphNode> nodes = await rig.H.Graph.SearchNodesByTagsAsync(new Dictionary<string, string> { { Ontology.TagSubjectId, rig.H.SubjectId } }, 1000, ct).ConfigureAwait(false);
            Dictionary<string, string> names = nodes.ToDictionary(n => n.Id, n => n.Name, StringComparer.Ordinal);
            List<string> edges = new List<string>();
            foreach (GraphNode node in nodes)
            {
                foreach (GraphEdge edge in await rig.H.Graph.GetEdgesAsync(node.Id, ct).ConfigureAwait(false))
                {
                    if (edge.EdgeType == edgeType && edge.FromNodeId == node.Id) edges.Add(node.Name + " > " + names.GetValueOrDefault(edge.ToNodeId, "?"));
                }
            }
            return String.Join("; ", edges.OrderBy(e => e, StringComparer.Ordinal));
        }

        /// <summary>The titles of the links a plan holds, sorted.</summary>
        /// <param name="rig">The rig.</param>
        /// <param name="planId">Plan identifier.</param>
        /// <param name="ct">Cancellation token.</param>
        /// <returns>The titles, comma separated.</returns>
        public static async Task<string> TitlesAsync(CrawlTestRig rig, string planId, CancellationToken ct)
        {
            List<SubjectLink> links = await rig.H.Db.SubjectLinks.EnumerateByCrawlPlanAsync(rig.H.TenantId, planId, ct).ConfigureAwait(false);
            return String.Join(",", links.Where(l => l.DeletionStatus == Pneuma.Core.Enums.LinkDeletionStatusEnum.None).Select(l => l.Title ?? String.Empty).OrderBy(t => t, StringComparer.Ordinal));
        }

        #endregion
    }
}
