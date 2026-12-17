namespace Test.Shared.Support
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Text.RegularExpressions;
    using Pneuma.Core.Crawling;

    /// <summary>A stand-in for Jira Cloud: projects HR and ENG, a search that reads times to the minute in the account's zone, and comments.</summary>
    public class StubJira : StubApplication
    {
        #region Public-Members

        /// <summary>The account's time zone.</summary>
        public string TimeZone { get; set; } = "America/New_York";

        /// <summary>The queries received.</summary>
        public List<string> Queries { get; } = new List<string>();

        /// <summary>Report one comment more than there is, as when one is deleted while the pages are read.</summary>
        public bool OverstatesComments { get; set; } = false;

        /// <summary>End the search with an empty page.</summary>
        public bool EndsWithEmptyPage { get; set; } = false;

        #endregion

        #region Private-Members

        private static readonly Regex _Jql = new Regex("^project = \"(\\w+)\"(?: AND updated >= \"([^\"]+)\")? ORDER BY (updated ASC, key|key) ASC$");
        private int _Served = 0;

        #endregion

        #region Public-Methods

        /// <summary>Settings that crawl the HR project.</summary>
        /// <returns>The settings.</returns>
        public JiraCrawlSettings Settings()
        {
            return new JiraCrawlSettings { BaseUrl = Api.BaseUrl, Email = User, ApiToken = Secret, Projects = new List<string> { "HR" } };
        }

        #endregion

        #region Private-Methods

        /// <inheritdoc />
        protected override StubPage? Answer(StubApiRequest request)
        {
            string[] parts = request.Path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (request.Path == "/rest/api/3/myself") return StubApi.Json(new { accountId = "acc-reader", displayName = "Reader", timeZone = TimeZone });
            if (parts.Length == 5 && parts[3] == "project") return Unreadable.Contains(parts[4]) || (parts[4] != "HR" && parts[4] != "ENG")
                ? StubApi.Json(new { errorMessages = new[] { "No project could be found with key '" + parts[4] + "'." } }, 404)
                : StubApi.Json(Project(parts[4]));
            if (request.Path == "/rest/api/3/search/jql") return Search(request);
            if (parts.Length < 5 || parts[3] != "issue") return null;
            StubRecord? issue = Records.FirstOrDefault(r => r.Id == parts[4]);
            if (issue == null) return null;
            if (parts.Length == 5) return StubApi.Json(Describe(issue, true));
            int start = Int32.Parse(request.Param("startAt", "0"), CultureInfo.InvariantCulture);
            return StubApi.Json(new
            {
                startAt = start,
                total = issue.Comments.Count + (OverstatesComments ? 1 : 0),
                comments = issue.Comments.Select((c, i) => new { id = i.ToString(CultureInfo.InvariantCulture), author = new { accountId = "acc-grace", displayName = "Grace Hopper" }, created = "2026-01-02T10:00:00.000+0000", renderedBody = "<p>" + c + "</p>" }).Skip(start).Take(PageSize).ToList()
            });
        }

        private StubPage Search(StubApiRequest request)
        {
            string jql = request.Param("jql");
            Queries.Add(jql);
            Match match = _Jql.Match(jql);
            if (!match.Success) return StubApi.Json(new { errorMessages = new[] { "Error in the JQL Query: " + jql } }, 400);
            IEnumerable<StubRecord> issues = Records.Where(r => r.Container == match.Groups[1].Value);
            if (match.Groups[2].Success)
            {
                DateTime local = DateTime.ParseExact(match.Groups[2].Value, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                DateTime from = TimeZoneInfo.ConvertTimeToUtc(local, TimeZoneInfo.FindSystemTimeZoneById(TimeZone));
                issues = issues.Where(r => r.UpdatedUtc >= from);
            }
            List<StubRecord> all = (match.Groups[3].Value == "key" ? issues.OrderBy(r => r.Key, StringComparer.Ordinal) : issues.OrderBy(r => r.UpdatedUtc)).ToList();
            int start = Int32.Parse(request.Param("nextPageToken", "0"), CultureInfo.InvariantCulture);
            int end = start + PageSize;
            bool more = end < all.Count || (EndsWithEmptyPage && start < all.Count);
            StubPage page = StubApi.Json(new { issues = all.Skip(start).Take(PageSize).Select(r => Describe(r, false)).ToList(), isLast = !more, nextPageToken = more ? end.ToString(CultureInfo.InvariantCulture) : null });
            AfterPage?.Invoke(++_Served);
            return page;
        }

        private object Describe(StubRecord issue, bool isFull)
        {
            string updated = TimeZoneInfo.ConvertTimeFromUtc(issue.UpdatedUtc, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin")).ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture)
                + (TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin").GetUtcOffset(issue.UpdatedUtc).Hours == 2 ? "+0200" : "+0100");
            if (!isFull) return new { id = issue.Id, key = issue.Key, fields = new { summary = issue.Title, updated } };
            StubRecord? parent = Records.FirstOrDefault(r => r.Id == issue.ParentId);
            return new
            {
                id = issue.Id,
                key = issue.Key,
                fields = new
                {
                    summary = issue.Title,
                    updated,
                    created = "2026-01-01T10:00:00.000+0000",
                    description = new { type = "doc", version = 1, content = new[] { new { type = "paragraph" } } },
                    issuetype = new { id = "1", name = "Task" },
                    status = new { id = "3", name = "In Progress" },
                    labels = new[] { "policy" },
                    project = Project(issue.Container),
                    parent = parent == null ? null : new { id = parent.Id, key = parent.Key, fields = new { summary = parent.Title } },
                    creator = new { accountId = "acc-bot", displayName = "Automation" },
                    reporter = issue.AuthorId == null ? null : new { accountId = issue.AuthorId, displayName = People[issue.AuthorId] }
                },
                renderedFields = new { description = issue.Body }
            };
        }

        private static object Project(string key)
        {
            return new { id = key == "HR" ? "100" : "200", key, name = key == "HR" ? "People team" : "Engineering" };
        }

        #endregion
    }
}
