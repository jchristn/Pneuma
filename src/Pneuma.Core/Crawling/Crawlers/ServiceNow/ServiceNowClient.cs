namespace Pneuma.Core.Crawling.Crawlers.ServiceNow
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Net;
    using System.Runtime.CompilerServices;
    using System.Text;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling.Crawlers.Rest;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Serialization;

    /// <summary>The ServiceNow Table API calls a crawl makes, for one plan's instance and credentials.</summary>
    internal class ServiceNowClient
    {
        #region Public-Members

        /// <summary>The knowledge article table.</summary>
        internal const string KnowledgeTable = "kb_knowledge";

        /// <summary>Credentials for the plan.</summary>
        internal ICrawlCredentials Credentials { get; }

        #endregion

        #region Private-Members

        private const int _MaxCategories = 20;
        private const int _MaxPageOverlap = 50;
        private const int _NameSeconds = 600;

        private readonly CrawlRestClient _Rest;
        private readonly CrawlTokenCache _Cache;
        private readonly ServiceNowCrawlSettings _Settings;
        private readonly string _Site;
        private readonly string _Owner;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="rest">REST client.</param>
        /// <param name="settings">Plan settings.</param>
        /// <param name="cache">Cache of access tokens, and of categories that many articles share.</param>
        internal ServiceNowClient(CrawlRestClient rest, ServiceNowCrawlSettings settings, CrawlTokenCache cache)
        {
            _Rest = rest;
            _Cache = cache;
            _Settings = settings;
            _Site = settings.BaseUrl.Trim().TrimEnd('/');
            bool isOAuth = settings.Authentication == "OAuth";
            _Owner = isOAuth
                ? CrawlTokenCache.KeyFor("servicenow", _Site, "oauth", settings.ClientId, settings.ClientSecret)
                : CrawlTokenCache.KeyFor("servicenow", _Site, "basic", settings.Username, settings.Password);
            Credentials = isOAuth
                ? new OAuthCrawlCredentials(rest, _Site + "/oauth_token.do", () => new Dictionary<string, string>
                {
                    { "grant_type", "client_credentials" },
                    { "client_id", settings.ClientId ?? String.Empty },
                    { "client_secret", settings.ClientSecret ?? String.Empty }
                }, cache, _Owner)
                : new BasicCrawlCredentials(settings.Username, settings.Password);
        }

        #endregion

        #region Public-Methods

        /// <summary>Read one record id from a table, to check access.</summary>
        /// <param name="table">Table name.</param>
        /// <param name="token">Cancellation token.</param>
        internal Task PeekAsync(string table, CancellationToken token)
        {
            return _Rest.GetAsync<ServiceNowRows>(Table(table) + "?sysparm_limit=1&sysparm_fields=sys_id", Credentials, token);
        }

        /// <summary>List a table's records.</summary>
        /// <param name="table">Table name.</param>
        /// <param name="sinceUtc">Only records updated after this time, oldest change first; null for all in a fixed order.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The records: id, last change, and naming fields. One can come more than once.</returns>
        internal async IAsyncEnumerable<Dictionary<string, string?>> ListAsync(string table, DateTime? sinceUtc, [EnumeratorCancellation] CancellationToken token)
        {
            StringBuilder query = new StringBuilder();
            if (_Settings.PublishedOnly && table == KnowledgeTable) query.Append("workflow_state=published^");
            if (sinceUtc != null) query.Append("sys_updated_on>").Append(sinceUtc.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append("^ORDERBYsys_updated_on^ORDERBYsys_id");
            else query.Append("ORDERBYsys_id");
            string first = Table(table) + "?sysparm_exclude_reference_link=true&sysparm_fields=sys_id,sys_updated_on,sys_mod_count,number,short_description,name&sysparm_query=" + Uri.EscapeDataString(query.ToString())
                + "&sysparm_limit=" + _Settings.PageSize.ToString(CultureInfo.InvariantCulture) + "&sysparm_offset=";

            // Pages overlap: a record that leaves an earlier page while the table is read moves the later ones up, and the
            // overlap keeps them from slipping past.
            int step = _Settings.PageSize - Math.Min(_MaxPageOverlap, _Settings.PageSize / 2);
            int offset = 0;
            while (true)
            {
                CrawlHttpResponse response = await _Rest.SendAsync(new CrawlRestRequest { Url = first + offset.ToString(CultureInfo.InvariantCulture), Credentials = Credentials }, token).ConfigureAwait(false);
                ServiceNowRows page = Read(response);
                foreach (Dictionary<string, string?> row in page.Result) yield return row;
                offset += step;
                // Records the user may not read are dropped from a page after it is cut, so a short or even empty page is not
                // the end while the total says there is more.
                if (page.Result.Count == 0 && offset >= (response.TotalCount ?? 0)) yield break;
            }
        }

        /// <summary>Read a record.</summary>
        /// <param name="table">Table name.</param>
        /// <param name="id">Record id.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The record.</returns>
        internal Task<ServiceNowRecord> GetAsync(string table, string id, CancellationToken token)
        {
            return _Rest.GetAsync<ServiceNowRecord>(Table(table) + "/" + Uri.EscapeDataString(id) + "?sysparm_display_value=all&sysparm_exclude_reference_link=true", Credentials, token);
        }

        /// <summary>Where an article is filed, from the closest category outwards to the knowledge base.</summary>
        /// <param name="keySpace">The instance's key space.</param>
        /// <param name="article">The article.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The categories the user can read, then the knowledge base.</returns>
        internal async Task<List<CrawlContainer>> GetContainersAsync(string keySpace, ServiceNowRecord article, CancellationToken token)
        {
            List<CrawlContainer> containers = new List<CrawlContainer>();
            string? category = Text(article, "kb_category");
            for (int i = 0; i < _MaxCategories && category != null; i++)
            {
                string id = category;
                string key = _Owner + "|category|" + id;
                string? cached = _Cache.Get(key);
                if (cached == null)
                {
                    cached = String.Empty;
                    try
                    {
                        ServiceNowRecord found = await GetAsync("kb_category", id, token).ConfigureAwait(false);
                        string? parent = Text(found, "parent_table") == "kb_category" ? Text(found, "parent_id") : null;
                        cached = (parent ?? String.Empty) + "\n" + (Text(found, "label") ?? id);
                    }
                    catch (CrawlRestException e) when (e.StatusCode == HttpStatusCode.NotFound || e.StatusCode == HttpStatusCode.Forbidden) { }
                    _Cache.Set(key, cached, _NameSeconds);
                }
                if (cached.Length == 0)
                {
                    // The article itself names its own category even when the category record cannot be read.
                    string? shown = i == 0 ? Display(article, "kb_category") : null;
                    if (shown != null) containers.Add(new CrawlContainer(Ontology.NodeCollection, keySpace, id, shown));
                    break;
                }
                string[] parts = cached.Split('\n', 2);
                containers.Add(new CrawlContainer(Ontology.NodeCollection, keySpace, id, parts[1]));
                category = parts[0].Length == 0 ? null : parts[0];
            }
            string? knowledgeBase = Text(article, "kb_knowledge_base");
            string? name = Display(article, "kb_knowledge_base");
            if (knowledgeBase != null && name != null) containers.Add(new CrawlContainer(Ontology.NodeCollection, keySpace, knowledgeBase, name));
            return containers;
        }

        /// <summary>A field's stored value, or null when blank.</summary>
        /// <param name="record">The record.</param>
        /// <param name="field">Field name.</param>
        /// <returns>The value.</returns>
        internal static string? Text(ServiceNowRecord record, string field)
        {
            return record.Result.TryGetValue(field, out ServiceNowValue? value) && !String.IsNullOrWhiteSpace(value?.Value) ? value.Value.Trim() : null;
        }

        /// <summary>A field's display value, or null when blank.</summary>
        /// <param name="record">The record.</param>
        /// <param name="field">Field name.</param>
        /// <returns>The value.</returns>
        internal static string? Display(ServiceNowRecord record, string field)
        {
            return record.Result.TryGetValue(field, out ServiceNowValue? value) && !String.IsNullOrWhiteSpace(value?.DisplayValue) ? value.DisplayValue.Trim() : null;
        }

        /// <summary>The browser address of a record.</summary>
        /// <param name="table">Table name.</param>
        /// <param name="id">Record id.</param>
        /// <returns>The address.</returns>
        internal string Address(string table, string id)
        {
            return table == KnowledgeTable ? _Site + "/kb_view.do?sys_kb_id=" + Uri.EscapeDataString(id) : _Site + "/" + table + ".do?sys_id=" + Uri.EscapeDataString(id);
        }

        #endregion

        #region Private-Methods

        private string Table(string table)
        {
            return _Site + "/api/now/table/" + Uri.EscapeDataString(table);
        }

        private static ServiceNowRows Read(CrawlHttpResponse response)
        {
            try
            {
                ServiceNowRows? rows = Json.Deserialize<ServiceNowRows>(Encoding.UTF8.GetString(response.Bytes));
                if (rows != null) return rows;
            }
            catch (JsonException)
            {
            }
            throw new InvalidOperationException("ServiceNow did not answer with the expected JSON. Check the instance URL, and that the instance is not hibernating.");
        }

        #endregion
    }
}
