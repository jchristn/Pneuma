namespace Test.Shared.Support
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Security.Cryptography.X509Certificates;
    using System.Text;
    using Pneuma.Core.Crawling;

    /// <summary>
    /// Loopback stand-ins for Microsoft Entra ID, Microsoft Graph (one site, "Policies"), and the separate host that
    /// serves downloads. Like SharePoint, delta queries leave out cTags and paths, name deleted items by id only, say
    /// nothing about the files under a renamed folder, and can report one item twice.
    /// </summary>
    public sealed class StubSharePoint : IDisposable
    {
        #region Public-Members

        /// <summary>Entra ID and Graph.</summary>
        public StubApi Graph { get; } = new StubApi();

        /// <summary>The download host; any request with an Authorization header is refused.</summary>
        public StubApi Downloads { get; } = new StubApi();

        /// <summary>The main library's drive id.</summary>
        public const string DriveId = "b!main";

        /// <summary>The client secret that is accepted.</summary>
        public const string Secret = "good-secret";

        /// <summary>The certificate that is accepted, or null.</summary>
        public X509Certificate2? Certificate { get; set; } = null;

        /// <summary>Items per delta page.</summary>
        public int PageSize { get; set; } = 100;

        /// <summary>Report every changed item twice, first with a stale name.</summary>
        public bool RepeatItems { get; set; } = false;

        /// <summary>Delta tokens below this are expired (410).</summary>
        public int OldestToken { get; set; } = 0;

        /// <summary>Why the last certificate sign-in was refused, or null.</summary>
        public string? AssertionProblem { get; private set; } = null;

        #endregion

        #region Private-Members

        private readonly Dictionary<string, StubGraphItem> _Items = new Dictionary<string, StubGraphItem>(StringComparer.Ordinal);
        private int _Sequence = 0;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Start the hosts with an empty library named "Documents".</summary>
        public StubSharePoint()
        {
            Graph.Handler = Answer;
            Downloads.Handler = Download;
            Put(new StubGraphItem { Id = "root", Name = "root" });
        }

        #endregion

        #region Public-Methods

        /// <summary>Add a folder.</summary>
        /// <param name="id">Item id.</param>
        /// <param name="name">Name.</param>
        /// <param name="parentId">Parent item id.</param>
        public void Folder(string id, string name, string parentId = "root")
        {
            Put(new StubGraphItem { Id = id, Name = name, ParentId = parentId });
        }

        /// <summary>Add a file.</summary>
        /// <param name="id">Item id.</param>
        /// <param name="name">Name.</param>
        /// <param name="content">Content.</param>
        /// <param name="parentId">Parent item id.</param>
        public void File(string id, string name, string content, string parentId = "root")
        {
            Put(new StubGraphItem { Id = id, Name = name, Content = content, ParentId = parentId });
        }

        /// <summary>Change an item.</summary>
        /// <param name="id">Item id.</param>
        /// <param name="change">The change; new content needs a new <see cref="StubGraphItem.ContentVersion"/>.</param>
        public void Change(string id, Action<StubGraphItem> change)
        {
            StubGraphItem item = _Items[id];
            change(item);
            item.Sequence = ++_Sequence;
        }

        /// <summary>Crawl settings for this stub, signing in with the accepted secret.</summary>
        /// <returns>The settings.</returns>
        public SharePointCrawlSettings Settings()
        {
            return new SharePointCrawlSettings
            {
                TenantId = "contoso.example",
                ClientId = "app-1",
                ClientSecret = Secret,
                Sites = new List<string> { "https://contoso.example/sites/policies" },
                AuthorityUrl = Graph.BaseUrl,
                GraphUrl = Graph.BaseUrl + "/v1.0"
            };
        }

        /// <inheritdoc />
        public void Dispose()
        {
            Graph.Dispose();
            Downloads.Dispose();
            Certificate?.Dispose();
        }

        #endregion

        #region Private-Methods

        private void Put(StubGraphItem item)
        {
            item.DriveId = DriveId;
            item.Sequence = ++_Sequence;
            _Items[item.Id] = item;
        }

        private StubPage? Answer(StubApiRequest request)
        {
            if (request.Path == "/contoso.example/oauth2/v2.0/token") return Token(request);
            if (request.Authorization != "Bearer graph-token") return Error(401, "InvalidAuthenticationToken", "Access token is missing or invalid.");
            string path = request.Path.Substring("/v1.0".Length);
            if (path == "/sites/root") return Error(403, "accessDenied", "Access denied");
            if (path == "/sites/contoso.example:/sites/policies") return StubApi.Json(new { id = "contoso.example,1,2", displayName = "Policies", webUrl = "https://contoso.example/sites/policies" });
            if (path == "/sites/contoso.example:/sites/secret") return Error(403, "accessDenied", "Access denied");
            if (path == "/sites/contoso.example,1,2/drives") return StubApi.Json(new { value = new[] { new { id = DriveId, name = "Documents" } } });
            string drive = "/drives/" + DriveId;
            if (!path.StartsWith(drive + "/", StringComparison.Ordinal)) return null;
            path = path.Substring(drive.Length);
            if (path == "/root") return StubApi.Json(Describe(_Items["root"], true));
            if (path == "/root/delta") return Delta(request);
            if (!path.StartsWith("/items/", StringComparison.Ordinal)) return null;
            string[] parts = path.Substring("/items/".Length).Split('/');
            StubGraphItem? item;
            if (!_Items.TryGetValue(parts[0], out item) || item.Deleted) return null;
            if (parts.Length == 1) return StubApi.Json(Describe(item, true));
            return StubApi.Json(new { value = _Items.Values.Where(i => i.ParentId == item.Id && !i.Deleted).Select(i => Describe(i, true)).ToList() });
        }

        private StubPage Token(StubApiRequest request)
        {
            bool accepted;
            if (request.Form.ContainsKey("client_assertion"))
            {
                AssertionProblem = CheckAssertion(request);
                accepted = AssertionProblem == null;
            }
            else
            {
                string? secret;
                accepted = request.Form.TryGetValue("client_secret", out secret) && secret == Secret;
            }
            if (!accepted || request.Form["grant_type"] != "client_credentials" || request.Form["scope"] != Graph.BaseUrl + "/.default")
                return StubApi.Json(new { error = "invalid_client", error_description = "AADSTS7000215: Invalid client secret provided." }, 401);
            return StubApi.Json(new { token_type = "Bearer", expires_in = 3599, access_token = "graph-token" });
        }

        private string? CheckAssertion(StubApiRequest request)
        {
            if (Certificate == null) return "no certificate is accepted";
            if (request.Form["client_assertion_type"] != "urn:ietf:params:oauth:client-assertion-type:jwt-bearer") return "assertion type";
            string[] parts = request.Form["client_assertion"].Split('.');
            string header = Encoding.UTF8.GetString(Decode(parts[0]));
            string claims = Encoding.UTF8.GetString(Decode(parts[1]));
            string thumbprint = Convert.ToBase64String(SHA256.HashData(Certificate.RawData)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            if (!header.Contains("\"PS256\"", StringComparison.Ordinal) || !header.Contains("\"x5t#S256\":\"" + thumbprint + "\"", StringComparison.Ordinal)) return "header " + header;
            if (!claims.Contains("\"aud\":\"" + Graph.BaseUrl + "/contoso.example/oauth2/v2.0/token\"", StringComparison.Ordinal) || !claims.Contains("\"iss\":\"app-1\"", StringComparison.Ordinal) || !claims.Contains("\"sub\":\"app-1\"", StringComparison.Ordinal)) return "claims " + claims;
            using (RSA? key = Certificate.GetRSAPublicKey())
            {
                return key!.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), Decode(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pss) ? null : "signature";
            }
        }

        private static byte[] Decode(string text)
        {
            string value = text.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(value.PadRight(value.Length + ((4 - (value.Length % 4)) % 4), '='));
        }

        private StubPage Delta(StubApiRequest request)
        {
            int since = Int32.Parse(request.Param("token", "0"), CultureInfo.InvariantCulture);
            int skip = Int32.Parse(request.Param("skip", "0"), CultureInfo.InvariantCulture);
            string url = Graph.BaseUrl + request.Path;
            if (since > 0 && since < OldestToken)
            {
                StubPage gone = Error(410, "resyncChangesApplyDifferences", "Resync required.");
                gone.Headers["Location"] = url + "?fresh=1";
                return gone;
            }
            List<object> all = new List<object>();
            foreach (StubGraphItem item in _Items.Values.Where(i => i.Sequence > since && (since > 0 || !i.Deleted)).OrderBy(i => i.Sequence))
            {
                if (item.Deleted)
                {
                    all.Add(new { id = item.Id, deleted = new { state = "deleted" } });
                    continue;
                }
                if (RepeatItems && item.Id != "root") all.Insert(0, new { id = item.Id, name = "stale-" + item.Name, parentReference = new { id = "root" }, file = item.Content == null ? null : new { }, folder = item.Content == null ? new { } : null });
                all.Add(Describe(item, false));
            }
            List<object> page = all.Skip(skip).Take(PageSize).ToList();
            Dictionary<string, object> body = new Dictionary<string, object> { { "value", page } };
            if (skip + PageSize < all.Count) body["@odata.nextLink"] = url + "?token=" + since + "&skip=" + (skip + PageSize);
            else body["@odata.deltaLink"] = url + "?token=" + _Sequence;
            return StubApi.Json(body);
        }

        private Dictionary<string, object> Describe(StubGraphItem item, bool full)
        {
            Dictionary<string, object> body = new Dictionary<string, object>
            {
                { "id", item.Id },
                { "name", item.Name },
                { "webUrl", "https://contoso.example/sites/policies/Shared%20Documents/" + PathOf(item) },
                { "lastModifiedDateTime", "2026-12-01T10:00:00Z" }
            };
            if (item.Id == "root") body["root"] = new { };
            else body["parentReference"] = new { id = item.ParentId, driveId = DriveId };
            if (item.Content == null)
            {
                body["folder"] = new { childCount = 1 };
                return body;
            }
            body["file"] = new { mimeType = "text/plain" };
            body["size"] = item.Content.Length;
            if (full)
            {
                body["cTag"] = "\"c:{" + item.Id + "}," + item.ContentVersion + "\"";
                body["@microsoft.graph.downloadUrl"] = Downloads.BaseUrl + "/download/" + item.Id + "?tempauth=short-lived";
            }
            return body;
        }

        private string PathOf(StubGraphItem item)
        {
            StubGraphItem? parent;
            return item.ParentId.Length > 0 && item.ParentId != "root" && _Items.TryGetValue(item.ParentId, out parent) ? PathOf(parent) + "/" + item.Name : item.Name;
        }

        private StubPage? Download(StubApiRequest request)
        {
            if (request.Authorization != null) return Error(400, "unexpectedAuthorization", "Downloads are pre-authorized.");
            StubGraphItem? item;
            if (request.Param("tempauth") != "short-lived" || !_Items.TryGetValue(request.Path.Substring("/download/".Length), out item)) return null;
            return new StubPage { ContentType = "text/plain", Body = Encoding.UTF8.GetBytes(item.Content ?? String.Empty) };
        }

        private static StubPage Error(int status, string code, string message)
        {
            return StubApi.Json(new { error = new { code = code, message = message } }, status);
        }

        #endregion
    }
}
