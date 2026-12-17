namespace Test.Shared.Support
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Text;
    using Pneuma.Core.Crawling;

    /// <summary>A stand-in for Confluence Cloud: spaces HR (id 10) and ENG (id 20), folders, pages, and attachments.</summary>
    public class StubConfluence : StubApplication
    {
        #region Public-Members

        /// <summary>Attachments; the parent is the page, and the body is the file.</summary>
        public List<StubRecord> Files { get; } = new List<StubRecord>();

        /// <summary>Folders: id, then title and parent.</summary>
        public List<StubRecord> Folders { get; } = new List<StubRecord>();

        /// <summary>Send a next link on the last page too, leading to an empty one.</summary>
        public bool EndsWithEmptyPage { get; set; } = false;

        /// <summary>The host that files are downloaded from, which refuses credentials.</summary>
        public StubApi FileHost { get; } = new StubApi();

        #endregion

        #region Private-Members

        private int _Served = 0;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Start the stub.</summary>
        public StubConfluence()
        {
            FileHost.Handler = request => request.Authorization != null
                ? StubApi.Json(new { message = "Credentials must not be sent here." }, 400)
                : new StubPage { ContentType = "application/octet-stream", Body = Encoding.UTF8.GetBytes(Files.Single(f => request.Path.EndsWith("/" + f.Id, StringComparison.Ordinal)).Body) };
        }

        #endregion

        #region Public-Methods

        /// <summary>Settings that crawl the HR space.</summary>
        /// <returns>The settings.</returns>
        public ConfluenceCrawlSettings Settings()
        {
            return new ConfluenceCrawlSettings { BaseUrl = Api.BaseUrl, Email = User, ApiToken = Secret, Spaces = new List<string> { "HR" } };
        }

        #endregion

        #region Private-Methods

        /// <inheritdoc />
        protected override StubPage? Answer(StubApiRequest request)
        {
            string path = request.Path;
            if (path == "/wiki/rest/api/user/current") return StubApi.Json(new { type = "known", accountId = "acc-reader", displayName = "Reader" });
            if (path == "/wiki/api/v2/users-bulk") return StubApi.Json(new { results = People.Where(p => request.Body.Contains("\"" + p.Key + "\"", StringComparison.Ordinal)).Select(p => new { accountId = p.Key, displayName = p.Value }).ToList() });
            if (path == "/wiki/api/v2/spaces") return StubApi.Json(new { results = Spaces().Where(s => String.Equals((string)s["key"], request.Param("keys"), StringComparison.OrdinalIgnoreCase) && !Unreadable.Contains((string)s["key"])).ToList() });
            string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 5 && parts[3] == "spaces") return StubApi.Json(Spaces().Single(s => (string)s["id"] == parts[4]));
            if (parts.Length == 6 && parts[3] == "spaces") return Page(request, Sorted(request, Records.Where(r => r.Container == (parts[4] == "10" ? "HR" : "ENG"))).Select(r => Describe(r, false)).ToList());
            if (parts.Length == 5 && parts[3] == "pages") return Records.Where(r => r.Id == parts[4]).Select(r => StubApi.Json(Describe(r, true))).FirstOrDefault();
            if (parts.Length == 6 && parts[3] == "pages") return Page(request, Files.Where(f => f.ParentId == parts[4]).Select(DescribeFile).ToList());
            if (parts.Length == 5 && parts[3] == "folders") return Folders.Where(f => f.Id == parts[4]).Select(f => StubApi.Json(new { id = f.Id, title = f.Title, parentId = f.ParentId, parentType = f.ParentId == null ? null : "folder" })).FirstOrDefault();
            if (path == "/wiki/api/v2/attachments") return Page(request, Sorted(request, Files).Select(DescribeFile).ToList());
            if (parts.Length == 5 && parts[3] == "attachments") return Files.Where(f => f.Id == parts[4]).Select(f => StubApi.Json(DescribeFile(f))).FirstOrDefault();
            if (path.StartsWith("/wiki/download/", StringComparison.Ordinal))
            {
                StubPage moved = new StubPage { Status = 302, Body = Array.Empty<byte>() };
                moved.Headers["Location"] = FileHost.BaseUrl + "/file/" + parts[^1];
                return moved;
            }
            return null;
        }

        private StubPage Page(StubApiRequest request, List<object> items)
        {
            int start = Int32.Parse(request.Param("cursor", "0"), CultureInfo.InvariantCulture);
            int size = Math.Min(PageSize, Int32.Parse(request.Param("limit", "25"), CultureInfo.InvariantCulture));
            int end = start + size;
            bool more = end < items.Count || (EndsWithEmptyPage && start < items.Count);
            StubPage page = StubApi.Json(new Dictionary<string, object>
            {
                { "results", items.Skip(start).Take(size).ToList() },
                { "_links", new { next = more ? "/wiki/api/v2/elsewhere?limit=1&cursor=" + end : null, @base = "https://example.atlassian.example/wiki" } }
            });
            AfterPage?.Invoke(++_Served);
            return page;
        }

        private static IEnumerable<StubRecord> Sorted(StubApiRequest request, IEnumerable<StubRecord> records)
        {
            return request.Param("sort") == "-modified-date" ? records.OrderByDescending(r => r.UpdatedUtc) : records.OrderBy(r => r.Id, StringComparer.Ordinal);
        }

        private static List<Dictionary<string, object>> Spaces()
        {
            return new List<Dictionary<string, object>>
            {
                new Dictionary<string, object> { { "id", "10" }, { "key", "HR" }, { "name", "People team" } },
                new Dictionary<string, object> { { "id", "20" }, { "key", "ENG" }, { "name", "Engineering" } }
            };
        }

        private static object Describe(StubRecord record, bool withBody)
        {
            return Present(new Dictionary<string, object?>
            {
                { "id", record.Id }, { "title", record.Title }, { "status", "current" }, { "spaceId", record.Container == "HR" ? "10" : "20" },
                { "parentId", record.ParentId }, { "parentType", record.ParentId == null ? null : record.ParentType }, { "authorId", record.AuthorId },
                { "version", new { number = record.Version, createdAt = record.UpdatedUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture), authorId = record.AuthorId } },
                { "body", withBody ? new { storage = new { value = record.Body, representation = "storage" } } : null },
                { "_links", new { webui = "/spaces/" + record.Container + "/pages/" + record.Id } }
            });
        }

        /// <summary>The service leaves out what has no value.</summary>
        private static object Present(Dictionary<string, object?> fields)
        {
            return fields.Where(f => f.Value != null).ToDictionary(f => f.Key, f => f.Value);
        }

        private static object DescribeFile(StubRecord file)
        {
            return new Dictionary<string, object?>
            {
                { "id", file.Id }, { "title", file.Title }, { "status", "current" }, { "pageId", file.ParentId }, { "mediaType", "text/plain" }, { "fileSize", file.Body.Length },
                { "downloadLink", "/download/attachments/" + file.ParentId + "/" + file.Id }, { "webuiLink", "/pages/viewpageattachments.action?pageId=" + file.ParentId },
                { "version", new { number = file.Version, createdAt = file.UpdatedUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture), authorId = file.AuthorId } }
            };
        }

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (disposing) FileHost.Dispose();
            base.Dispose(disposing);
        }

        #endregion
    }
}
