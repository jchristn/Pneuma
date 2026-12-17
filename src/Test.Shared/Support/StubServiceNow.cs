namespace Test.Shared.Support
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using Pneuma.Core.Crawling;

    /// <summary>A stand-in for a ServiceNow instance: the Table API over records, knowledge categories, and OAuth client credentials.</summary>
    public class StubServiceNow : StubApplication
    {
        #region Public-Members

        /// <summary>Knowledge categories: id, title, and parent category.</summary>
        public List<StubRecord> Categories { get; } = new List<StubRecord>();

        /// <summary>Ids of records that the user may not read: they count, but are dropped from pages.</summary>
        public HashSet<string> Hidden { get; } = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The queries received.</summary>
        public List<string> Queries { get; } = new List<string>();

        #endregion

        #region Private-Members

        private const string _AccessToken = "sn-access";
        private int _Served = 0;

        #endregion

        #region Public-Methods

        /// <summary>Settings that crawl knowledge articles as a user.</summary>
        /// <returns>The settings.</returns>
        public ServiceNowCrawlSettings Settings()
        {
            return new ServiceNowCrawlSettings { BaseUrl = Api.BaseUrl, Username = User, Password = Secret };
        }

        #endregion

        #region Private-Methods

        /// <inheritdoc />
        protected override bool IsSignedIn(StubApiRequest request)
        {
            return request.Path == "/oauth_token.do" || request.Authorization == "Bearer " + _AccessToken || base.IsSignedIn(request);
        }

        /// <inheritdoc />
        protected override StubPage? Answer(StubApiRequest request)
        {
            if (request.Path == "/oauth_token.do")
            {
                bool accepted = request.Form.GetValueOrDefault("grant_type") == "client_credentials" && request.Form.GetValueOrDefault("client_id") == "app" && request.Form.GetValueOrDefault("client_secret") == Secret;
                return accepted ? StubApi.Json(new { access_token = _AccessToken, expires_in = 1800, token_type = "Bearer" }) : StubApi.Json(new { error = "access_denied", error_description = "access_denied" }, 401);
            }
            string[] parts = request.Path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4 || parts[2] != "table") return null;
            if (Unreadable.Contains(parts[3])) return StubApi.Json(new { error = new { message = "User Not Authorized", detail = "Failed API level ACL Validation" }, status = "failure" }, 403);
            if (parts.Length == 5 && parts[3] == "kb_category") return Categories.Where(c => c.Id == parts[4]).Select(Category).FirstOrDefault();
            if (parts.Length == 5) return Records.Where(r => r.Id == parts[4]).Select(Record).FirstOrDefault();
            return List(request, parts[3]);
        }

        private StubPage List(StubApiRequest request, string table)
        {
            string query = request.Param("sysparm_query");
            Queries.Add(query);
            IEnumerable<StubRecord> rows = Records.Where(r => r.Container == table);
            foreach (string term in query.Split('^'))
            {
                if (term == "workflow_state=published") rows = rows.Where(r => r.ParentType != "draft");
                if (term.StartsWith("sys_updated_on>", StringComparison.Ordinal))
                {
                    DateTime from = DateTime.ParseExact(term.Substring(15), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                    rows = rows.Where(r => Second(r.UpdatedUtc) > from);
                }
            }
            List<StubRecord> all = (query.Contains("ORDERBYsys_updated_on", StringComparison.Ordinal) ? rows.OrderBy(r => r.UpdatedUtc).ThenBy(r => r.Id, StringComparer.Ordinal) : rows.OrderBy(r => r.Id, StringComparer.Ordinal)).ToList();
            int offset = Int32.Parse(request.Param("sysparm_offset", "0"), CultureInfo.InvariantCulture);
            int limit = Int32.Parse(request.Param("sysparm_limit", "10000"), CultureInfo.InvariantCulture);
            StubPage page = StubApi.Json(new
            {
                result = all.Skip(offset).Take(limit).Where(r => !Hidden.Contains(r.Id)).Select(r => new Dictionary<string, string>
                {
                    { "sys_id", r.Id }, { "sys_updated_on", r.UpdatedUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) }, { "sys_mod_count", r.Version.ToString(CultureInfo.InvariantCulture) },
                    { "number", r.Key }, { "short_description", r.Title }
                }).ToList()
            });
            page.Headers["X-Total-Count"] = all.Count.ToString(CultureInfo.InvariantCulture);
            AfterPage?.Invoke(++_Served);
            return page;
        }

        private StubPage Record(StubRecord record)
        {
            Dictionary<string, object> fields = new Dictionary<string, object>
            {
                { "sys_id", Field(record.Id, record.Id) }, { "number", Field(record.Key, record.Key) }, { "short_description", Field(record.Title, record.Title) },
                { record.Container == "kb_knowledge" ? "text" : "description", Field(record.Body, record.Body) }
            };
            if (record.AuthorId != null) fields[record.Container == "kb_knowledge" ? "author" : "opened_by"] = Field(record.AuthorId, People[record.AuthorId]);
            if (record.Container == "kb_knowledge")
            {
                fields["kb_knowledge_base"] = Field("kb1", "IT knowledge");
                fields["kb_category"] = Field(record.ParentId ?? String.Empty, Categories.FirstOrDefault(c => c.Id == record.ParentId)?.Title ?? String.Empty);
            }
            return StubApi.Json(new { result = fields });
        }

        private static StubPage Category(StubRecord category)
        {
            return StubApi.Json(new
            {
                result = new Dictionary<string, object>
                {
                    { "sys_id", Field(category.Id, category.Id) }, { "label", Field(category.Title, category.Title) },
                    { "parent_id", Field(category.ParentId ?? "kb1", category.ParentId ?? "kb1") }, { "parent_table", Field(category.ParentId == null ? "kb_knowledge_base" : "kb_category", "x") }
                }
            });
        }

        private static object Field(string value, string? display)
        {
            return new { value, display_value = display };
        }

        private static DateTime Second(DateTime time)
        {
            return new DateTime(time.Year, time.Month, time.Day, time.Hour, time.Minute, time.Second);
        }

        #endregion
    }
}
