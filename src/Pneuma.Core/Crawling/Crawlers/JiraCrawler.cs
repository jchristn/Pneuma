namespace Pneuma.Core.Crawling.Crawlers
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Runtime.CompilerServices;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling.Crawlers.Jira;
    using Pneuma.Core.Crawling.Crawlers.Rest;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Ingestion.Models;

    /// <summary>
    /// Crawls the issues of Jira Cloud projects. Between full listings, a run asks for issues updated since a little before
    /// the last change it saw. Epics, issues, sub-tasks, and reporters go to the graph.
    /// </summary>
    public class JiraCrawler : IIncrementalCrawler
    {
        #region Public-Members

        /// <inheritdoc />
        public CrawlPlanTypeEnum Type => CrawlPlanTypeEnum.Jira;

        /// <inheritdoc />
        public string DisplayName => "Jira";

        /// <inheritdoc />
        public string Description => "Ingests the issues of Jira Cloud projects with their comments. Later runs read only what changed, and a periodic full listing finds deletions. Epics, issues, sub-tasks, and reporters go to the graph. Jira permissions are not carried over: everyone who can read the subject can read its content.";

        #endregion

        #region Private-Members

        private readonly CrawlRestClient _Rest;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="rest">REST client.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="rest"/> is null.</exception>
        public JiraCrawler(CrawlRestClient rest)
        {
            _Rest = rest ?? throw new ArgumentNullException(nameof(rest));
        }

        #endregion

        #region Public-Methods

        /// <summary>Check the plan's settings.</summary>
        /// <param name="plan">The plan.</param>
        /// <returns>The problems.</returns>
        public List<string> CheckSettings(CrawlPlan plan)
        {
            List<string> problems = new List<string>();
            JiraCrawlSettings? settings = plan?.Jira;
            if (settings == null) return problems;
            if (!CrawlSettingChecks.IsBaseUrl(settings.BaseUrl)) problems.Add("jira.baseUrl must be an http or https URL.");
            foreach (string project in CrawlSettingChecks.Entries(settings.Projects).Where(p => !CrawlSettingChecks.IsKey(p))) problems.Add("jira.projects: '" + project + "' is not a project key.");
            return problems;
        }

        /// <inheritdoc />
        public async Task<ConnectivityResult> TestAsync(CrawlPlan plan, CancellationToken token)
        {
            ConnectivityResult result = new ConnectivityResult();
            List<string> problems = plan?.Jira == null
                ? new List<string> { "Jira settings are required." }
                : CrawlSettingsCodec.Validate(plan.Jira).Concat(CheckSettings(plan)).ToList();
            if (!result.Add("settings", problems.Count == 0, problems.Count == 0 ? "Settings are complete." : String.Join(" ", problems))) return result;

            JiraClient client = new JiraClient(_Rest, plan!.Jira!);
            if (!await RestConnectivity.SignInAsync(result, "Jira", "Check the email address and API token.", () => client.GetMyselfAsync(token)).ConfigureAwait(false)) return result;
            foreach (string key in CrawlSettingChecks.Entries(plan.Jira!.Projects))
            {
                await RestConnectivity.StepAsync(result, "project " + key, "Read the project.", "Check the key, and that the account has the Browse projects permission.",
                    () => client.GetProjectAsync(key, token)).ConfigureAwait(false);
            }
            return result;
        }

        /// <inheritdoc />
        public async IAsyncEnumerable<CrawledObject> EnumerateAsync(CrawlPlan plan, [EnumeratorCancellation] CancellationToken token)
        {
            CrawlListing listing = await ListAsync(plan, new Dictionary<string, string>(), new List<CrawlObject>(), token).ConfigureAwait(false);
            foreach (CrawledObject obj in listing.Objects) yield return obj;
        }

        /// <inheritdoc />
        /// <exception cref="InvalidOperationException">Thrown when the account cannot read a configured project.</exception>
        /// <exception cref="CrawlRestException">Thrown when the service answers with an error.</exception>
        public async Task<CrawlListing> ListAsync(CrawlPlan plan, IReadOnlyDictionary<string, string> state, IReadOnlyCollection<CrawlObject> baseline, CancellationToken token)
        {
            JiraCrawlSettings settings = Settings(plan);
            JiraClient client = new JiraClient(_Rest, settings);
            DateTime startedUtc = DateTime.UtcNow;
            bool isFull = CrawlReconciliation.IsDue(state, settings.ReconcileHours);
            string? timeZone = isFull ? null : (await client.GetMyselfAsync(token).ConfigureAwait(false)).TimeZone;
            Dictionary<string, CrawledObject> found = new Dictionary<string, CrawledObject>(StringComparer.Ordinal);
            CrawlListing listing = new CrawlListing { IsComplete = isFull };

            foreach (string key in CrawlSettingChecks.Entries(settings.Projects))
            {
                // JQL about a project the account cannot see finds nothing or fails vaguely; asking for the project is clear.
                JiraNamed project = await client.GetProjectAsync(key, token).ConfigureAwait(false);
                string part = project.Id ?? key;
                DateTime? newest = CrawlReconciliation.Since(state, part);
                string jql = "project = \"" + key + "\"";
                if (!isFull && newest != null) jql += " AND updated >= \"" + JiraTime.ToJql(newest.Value.AddMinutes(-settings.OverlapMinutes), timeZone) + "\" ORDER BY updated ASC, key ASC";
                else jql += " ORDER BY key ASC";

                await foreach (JiraIssue issue in client.SearchAsync(jql, token).ConfigureAwait(false))
                {
                    DateTime? updated = JiraTime.Parse(issue.Fields?.Updated);
                    newest = CrawlReconciliation.Later(newest, updated);
                    // An issue changed while the pages were read can be listed twice; the later state counts.
                    if (found.TryGetValue(issue.Id, out CrawledObject? earlier) && earlier.ModifiedUtc > updated) continue;
                    found[issue.Id] = new CrawledObject
                    {
                        Key = issue.Id,
                        Uri = client.Address(issue.Key),
                        FilterPath = key + "/" + issue.Key,
                        Title = NameOf(issue),
                        ContentType = "text/html",
                        ModifiedUtc = updated,
                        VersionToken = issue.Key + "|" + (updated == null ? String.Empty : updated.Value.ToString("O", CultureInfo.InvariantCulture))
                    };
                }
                CrawlReconciliation.SetSince(listing, part, newest);
            }
            CrawlReconciliation.Remember(state, listing, isFull ? startedUtc : null);
            listing.Objects.AddRange(found.Values);
            return listing;
        }

        /// <inheritdoc />
        /// <exception cref="CrawlRestException">Thrown when the issue cannot be read.</exception>
        public async Task<ResolvedContent> OpenAsync(CrawlPlan plan, string key, CancellationToken token)
        {
            JiraCrawlSettings settings = Settings(plan);
            JiraClient client = new JiraClient(_Rest, settings);
            JiraIssue issue = await client.GetIssueAsync(key, token).ConfigureAwait(false);
            List<JiraComment> comments = settings.IncludeComments ? await client.GetCommentsAsync(key, token).ConfigureAwait(false) : new List<JiraComment>();
            JiraFields fields = issue.Fields ?? new JiraFields();

            string keySpace = "jira." + CrawlSettingChecks.HostOf(settings.BaseUrl);
            string name = NameOf(issue);
            CrawlFactBuilder facts = new CrawlFactBuilder(plan.Id, "Jira issue", key, keySpace + ".issue", issue.Id, name);
            facts.SetProperty("issueKey", issue.Key);
            facts.SetProperty("issueType", fields.IssueType?.Name);
            facts.SetProperty("status", fields.Status?.Name);
            if (fields.Parent != null && fields.Parent.Id.Length > 0) facts.ContainedIn(new[] { new CrawlContainer(Ontology.NodeWork, keySpace + ".issue", fields.Parent.Id, NameOf(fields.Parent)) });
            else if (!String.IsNullOrEmpty(fields.Project?.Id)) facts.ContainedIn(new[] { new CrawlContainer(Ontology.NodeCollection, keySpace + ".project", fields.Project.Id, fields.Project.Name) });
            JiraUser? author = fields.Reporter ?? fields.Creator;
            facts.CreatedBy("atlassian", author?.AccountId, author?.DisplayName);
            return new ResolvedContent { Bytes = CrawlHtml.Document(name, Body(issue, fields, comments)), DeclaredDocumentType = "Html", Facts = facts.Facts };
        }

        #endregion

        #region Private-Methods

        private static string NameOf(JiraIssue issue)
        {
            return String.IsNullOrWhiteSpace(issue.Fields?.Summary) ? issue.Key : issue.Key + ": " + issue.Fields.Summary.Trim();
        }

        /// <summary>
        /// The issue's text. The project, parent, and reporter are left out: they go to the graph as facts, and a model that
        /// reads them as text states them again, sometimes the wrong way round.
        /// </summary>
        private static string Body(JiraIssue issue, JiraFields fields, List<JiraComment> comments)
        {
            StringBuilder html = new StringBuilder();
            CrawlHtml.Line(html, "Type", fields.IssueType?.Name);
            CrawlHtml.Line(html, "Status", fields.Status?.Name);
            CrawlHtml.Line(html, "Resolution", fields.Resolution?.Name);
            CrawlHtml.Line(html, "Priority", fields.Priority?.Name);
            CrawlHtml.Line(html, "Assignee", fields.Assignee?.DisplayName);
            CrawlHtml.Line(html, "Components", fields.Components == null ? null : String.Join(", ", fields.Components.Select(c => c.Name)));
            CrawlHtml.Line(html, "Labels", fields.Labels == null ? null : String.Join(", ", fields.Labels));
            if (!String.IsNullOrWhiteSpace(issue.RenderedFields?.Description)) html.Append("<h2>Description</h2>\n").Append(issue.RenderedFields.Description).Append('\n');
            if (comments.Count > 0) html.Append("<h2>Comments</h2>\n");
            foreach (JiraComment comment in comments)
            {
                html.Append("<h3>").Append(CrawlHtml.Escape(String.Join(", ", new[] { comment.Author?.DisplayName, Day(comment.Created) }.Where(v => !String.IsNullOrWhiteSpace(v))))).Append("</h3>\n").Append(comment.RenderedBody).Append('\n');
            }
            return html.ToString();
        }

        private static string? Day(string? time)
        {
            return JiraTime.Parse(time)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private static JiraCrawlSettings Settings(CrawlPlan plan)
        {
            return plan?.Jira ?? throw new ArgumentException("A Jira plan needs jira settings.");
        }

        #endregion
    }
}
