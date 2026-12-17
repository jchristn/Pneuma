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
    using Pneuma.Core.Crawling.Crawlers.Rest;
    using Pneuma.Core.Crawling.Crawlers.ServiceNow;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Ingestion.Models;

    /// <summary>
    /// Crawls ServiceNow tables, knowledge articles by default. Between full listings, a run asks for records updated since
    /// the last change it saw. Knowledge bases, categories, and authors go to the graph.
    /// </summary>
    public class ServiceNowCrawler : IIncrementalCrawler
    {
        #region Public-Members

        /// <inheritdoc />
        public CrawlPlanTypeEnum Type => CrawlPlanTypeEnum.ServiceNow;

        /// <inheritdoc />
        public string DisplayName => "ServiceNow";

        /// <inheritdoc />
        public string Description => "Ingests the records of ServiceNow tables: published knowledge articles by default. Later runs read only what changed, and a periodic full listing finds deletions. Knowledge bases, categories, and authors go to the graph. ServiceNow permissions are not carried over: everyone who can read the subject can read its content.";

        #endregion

        #region Private-Members

        /// <summary>
        /// How far back a run looks past the last change it saw. Depending on the instance, a time in a query is read as UTC or
        /// in the user's time zone, which is at most 12 hours behind; records already seen are not ingested again.
        /// </summary>
        private static readonly TimeSpan _Overlap = TimeSpan.FromMinutes(12 * 60 + 5);

        private readonly CrawlRestClient _Rest;
        private readonly CrawlTokenCache _Cache = new CrawlTokenCache();

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="rest">REST client.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="rest"/> is null.</exception>
        public ServiceNowCrawler(CrawlRestClient rest)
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
            return CheckSettings(plan, null);
        }

        /// <summary>Check the plan's settings, knowing which secrets are already stored.</summary>
        /// <param name="plan">The plan.</param>
        /// <param name="storedSecrets">Names of the secrets already stored, or null.</param>
        /// <returns>The problems.</returns>
        public List<string> CheckSettings(CrawlPlan plan, ICollection<string>? storedSecrets)
        {
            List<string> problems = new List<string>();
            ServiceNowCrawlSettings? settings = plan?.ServiceNow;
            if (settings == null) return problems;
            if (!CrawlSettingChecks.IsBaseUrl(settings.BaseUrl)) problems.Add("serviceNow.baseUrl must be an http or https URL.");
            foreach (string table in CrawlSettingChecks.Entries(settings.Tables).Where(t => !t.All(c => Char.IsAsciiLetterOrDigit(c) || c == '_'))) problems.Add("serviceNow.tables: '" + table + "' is not a table name.");
            bool isOAuth = settings.Authentication == "OAuth";
            string who = isOAuth ? "clientId" : "username";
            string secret = isOAuth ? "clientSecret" : "password";
            if (String.IsNullOrWhiteSpace(isOAuth ? settings.ClientId : settings.Username)) problems.Add("serviceNow." + who + " is required for " + settings.Authentication + " sign-in.");
            if (String.IsNullOrEmpty(isOAuth ? settings.ClientSecret : settings.Password) && (storedSecrets == null || !storedSecrets.Contains(secret))) problems.Add("serviceNow." + secret + " is required for " + settings.Authentication + " sign-in.");
            return problems;
        }

        /// <inheritdoc />
        public async Task<ConnectivityResult> TestAsync(CrawlPlan plan, CancellationToken token)
        {
            ConnectivityResult result = new ConnectivityResult();
            List<string> problems = plan?.ServiceNow == null
                ? new List<string> { "ServiceNow settings are required." }
                : CrawlSettingsCodec.Validate(plan.ServiceNow).Concat(CheckSettings(plan)).ToList();
            if (!result.Add("settings", problems.Count == 0, problems.Count == 0 ? "Settings are complete." : String.Join(" ", problems))) return result;

            ServiceNowClient client = new ServiceNowClient(_Rest, plan!.ServiceNow!, new CrawlTokenCache());
            List<string> tables = Tables(plan.ServiceNow!);
            // A user without access to the first table is still signed in (403), which the table's own layer reports.
            if (!await RestConnectivity.SignInAsync(result, "ServiceNow", "Check the user and password, or the client ID and secret.", async () =>
            {
                await client.Credentials.GetAsync(token).ConfigureAwait(false);
                try { await client.PeekAsync(tables[0], token).ConfigureAwait(false); }
                catch (CrawlRestException e) when (e.StatusCode != System.Net.HttpStatusCode.Unauthorized && (int?)e.StatusCode < 500 && (int?)e.StatusCode != 429) { }
            }).ConfigureAwait(false)) return result;
            foreach (string table in tables)
            {
                await RestConnectivity.StepAsync(result, "table " + table, "Read the table.", "Check the name, and that the user may read the table through the Table API.",
                    () => client.PeekAsync(table, token)).ConfigureAwait(false);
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
        /// <exception cref="CrawlRestException">Thrown when a table cannot be read.</exception>
        public async Task<CrawlListing> ListAsync(CrawlPlan plan, IReadOnlyDictionary<string, string> state, IReadOnlyCollection<CrawlObject> baseline, CancellationToken token)
        {
            ServiceNowCrawlSettings settings = Settings(plan);
            ServiceNowClient client = new ServiceNowClient(_Rest, settings, _Cache);
            DateTime startedUtc = DateTime.UtcNow;
            bool isFull = CrawlReconciliation.IsDue(state, settings.ReconcileHours);
            Dictionary<string, CrawledObject> found = new Dictionary<string, CrawledObject>(StringComparer.Ordinal);
            CrawlListing listing = new CrawlListing { IsComplete = isFull };
            foreach (string table in Tables(settings))
            {
                DateTime? newest = CrawlReconciliation.Since(state, table);
                DateTime? since = isFull || newest == null ? null : newest.Value - _Overlap;
                await foreach (Dictionary<string, string?> row in client.ListAsync(table, since, token).ConfigureAwait(false))
                {
                    string? id = Value(row, "sys_id");
                    if (id == null) continue;
                    DateTime? updated = Time(Value(row, "sys_updated_on"));
                    newest = CrawlReconciliation.Later(newest, updated);
                    string key = table + "/" + id;
                    if (found.TryGetValue(key, out CrawledObject? earlier) && earlier.ModifiedUtc > updated) continue;
                    found[key] = new CrawledObject
                    {
                        Key = key,
                        Uri = client.Address(table, id),
                        FilterPath = table + "/" + (Value(row, "number") ?? id),
                        Title = NameOf(Value(row, "number"), Value(row, "short_description") ?? Value(row, "name"), id),
                        ContentType = "text/html",
                        ModifiedUtc = updated,
                        VersionToken = Value(row, "sys_updated_on") + "|" + Value(row, "sys_mod_count")
                    };
                }
                CrawlReconciliation.SetSince(listing, table, newest);
            }
            CrawlReconciliation.Remember(state, listing, isFull ? startedUtc : null);
            listing.Objects.AddRange(found.Values);
            return listing;
        }

        /// <inheritdoc />
        /// <exception cref="ArgumentException">Thrown when the key is not a ServiceNow key.</exception>
        /// <exception cref="CrawlRestException">Thrown when the record cannot be read.</exception>
        public async Task<ResolvedContent> OpenAsync(CrawlPlan plan, string key, CancellationToken token)
        {
            string[] parts = (key ?? String.Empty).Split('/');
            if (parts.Length != 2) throw new ArgumentException("'" + key + "' is not a ServiceNow record key.");
            ServiceNowCrawlSettings settings = Settings(plan);
            ServiceNowClient client = new ServiceNowClient(_Rest, settings, _Cache);
            ServiceNowRecord record = await client.GetAsync(parts[0], parts[1], token).ConfigureAwait(false);

            string keySpace = "servicenow." + CrawlSettingChecks.HostOf(settings.BaseUrl);
            string? number = ServiceNowClient.Display(record, "number");
            string name = NameOf(number, ServiceNowClient.Display(record, "short_description") ?? ServiceNowClient.Display(record, "name"), parts[1]);
            CrawlFactBuilder facts = new CrawlFactBuilder(plan.Id, "ServiceNow " + parts[0], key!, keySpace, parts[1], name);
            facts.SetProperty("number", number);
            bool isArticle = parts[0] == ServiceNowClient.KnowledgeTable;
            if (isArticle) facts.ContainedIn(await client.GetContainersAsync(keySpace, record, token).ConfigureAwait(false));
            string author = ServiceNowClient.Text(record, "author") != null ? "author" : "opened_by";
            facts.CreatedBy(keySpace, ServiceNowClient.Text(record, author), ServiceNowClient.Display(record, author));
            return new ResolvedContent { Bytes = CrawlHtml.Document(name, isArticle ? Article(record) : Fields(record, author)), DeclaredDocumentType = "Html", Facts = facts.Facts };
        }

        #endregion

        #region Private-Methods

        /// <summary>
        /// An article's text. Its category and author are left out: they go to the graph as facts, and a model that reads them
        /// as text states them again, sometimes wrongly.
        /// </summary>
        private static string Article(ServiceNowRecord record)
        {
            return ServiceNowClient.Text(record, "text") ?? ServiceNowClient.Text(record, "wiki") ?? String.Empty;
        }

        /// <summary>Any other table: its filled-in fields, without the system's own, the author (a fact in the graph), and ids nobody reads.</summary>
        private static string Fields(ServiceNowRecord record, string author)
        {
            StringBuilder html = new StringBuilder();
            foreach (string field in record.Result.Keys.Where(f => !f.StartsWith("sys_", StringComparison.Ordinal) && f != author).OrderBy(f => f, StringComparer.Ordinal))
            {
                string? shown = ServiceNowClient.Display(record, field);
                if (shown == null || shown == "false" || (shown.Length == 32 && shown.All(Char.IsAsciiHexDigit))) continue;
                string label = field.Replace('_', ' ');
                CrawlHtml.Line(html, Char.ToUpperInvariant(label[0]) + label.Substring(1), shown);
            }
            return html.ToString();
        }

        private static string NameOf(string? number, string? title, string id)
        {
            if (title == null) return number ?? id;
            return number == null ? title : number + ": " + title;
        }

        private static string? Value(Dictionary<string, string?> row, string field)
        {
            return row.TryGetValue(field, out string? value) && !String.IsNullOrWhiteSpace(value) ? value.Trim() : null;
        }

        private static DateTime? Time(string? text)
        {
            return DateTime.TryParseExact(text, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime value) ? value : null;
        }

        private static List<string> Tables(ServiceNowCrawlSettings settings)
        {
            return CrawlSettingChecks.Entries(settings.Tables).Select(t => t.ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList();
        }

        private static ServiceNowCrawlSettings Settings(CrawlPlan plan)
        {
            return plan?.ServiceNow ?? throw new ArgumentException("A ServiceNow plan needs serviceNow settings.");
        }

        #endregion
    }
}
