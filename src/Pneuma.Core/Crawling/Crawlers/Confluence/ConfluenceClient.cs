namespace Pneuma.Core.Crawling.Crawlers.Confluence
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Runtime.CompilerServices;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling.Crawlers.Rest;
    using Pneuma.Core.Ingestion.Graph;

    /// <summary>The Confluence Cloud calls a crawl makes, for one plan's site and credentials.</summary>
    internal class ConfluenceClient
    {
        #region Private-Members

        private const int _PageSize = 250;
        private const int _MaxFolders = 20;
        private const int _NameSeconds = 600;

        private readonly CrawlRestClient _Rest;
        private readonly CrawlTokenCache _Names;
        private readonly string _Site;
        private readonly string _Owner;
        private readonly BasicCrawlCredentials _Credentials;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="rest">REST client.</param>
        /// <param name="settings">Plan settings.</param>
        /// <param name="names">Cache of names that many pages share.</param>
        internal ConfluenceClient(CrawlRestClient rest, ConfluenceCrawlSettings settings, CrawlTokenCache names)
        {
            _Rest = rest;
            _Names = names;
            string site = settings.BaseUrl.Trim().TrimEnd('/');
            _Site = site.EndsWith("/wiki", StringComparison.OrdinalIgnoreCase) ? site : site + "/wiki";
            _Owner = CrawlTokenCache.KeyFor("confluence", _Site, settings.Email, settings.ApiToken);
            _Credentials = new BasicCrawlCredentials(settings.Email.Trim(), settings.ApiToken);
        }

        #endregion

        #region Public-Methods

        /// <summary>Check that the credentials are accepted.</summary>
        /// <param name="token">Cancellation token.</param>
        /// <exception cref="HttpRequestException">Thrown when they are not, or the site cannot be reached.</exception>
        internal async Task SignInAsync(CancellationToken token)
        {
            ConfluenceUser user = await _Rest.GetAsync<ConfluenceUser>(_Site + "/rest/api/user/current", _Credentials, token).ConfigureAwait(false);
            if (String.IsNullOrEmpty(user.AccountId) || String.Equals(user.Type, "anonymous", StringComparison.OrdinalIgnoreCase))
                throw new HttpRequestException("Confluence treated the request as anonymous.", null, HttpStatusCode.Unauthorized);
        }

        /// <summary>Find a space by key.</summary>
        /// <param name="key">Space key.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The space.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the account cannot see such a space.</exception>
        internal async Task<ConfluenceSpace> GetSpaceAsync(string key, CancellationToken token)
        {
            ConfluenceResults<ConfluenceSpace> found = await _Rest.GetAsync<ConfluenceResults<ConfluenceSpace>>(_Site + "/api/v2/spaces?limit=10&keys=" + Uri.EscapeDataString(key), _Credentials, token).ConfigureAwait(false);
            return found.Results.FirstOrDefault(s => String.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("Space '" + key + "' does not exist, or this account cannot read it.");
        }

        /// <summary>Read a space's first page, to check access.</summary>
        /// <param name="spaceId">Space id.</param>
        /// <param name="token">Cancellation token.</param>
        internal Task PeekAsync(string spaceId, CancellationToken token)
        {
            return _Rest.GetAsync<ConfluenceResults<ConfluenceContent>>(_Site + "/api/v2/spaces/" + Uri.EscapeDataString(spaceId) + "/pages?limit=1&status=current", _Credentials, token);
        }

        /// <summary>The published pages of a space, without their bodies.</summary>
        /// <param name="spaceId">Space id.</param>
        /// <param name="newestFirst">True for the latest change first; false for a fixed order.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The pages.</returns>
        internal IAsyncEnumerable<ConfluenceContent> GetPagesAsync(string spaceId, bool newestFirst, CancellationToken token)
        {
            return ReadAllAsync<ConfluenceContent>("/api/v2/spaces/" + Uri.EscapeDataString(spaceId) + "/pages?status=current&sort=" + (newestFirst ? "-modified-date" : "id"), (c, site) => c.Links = new ConfluenceLinks { Base = site, WebUi = c.Links?.WebUi }, token);
        }

        /// <summary>The files attached to a page.</summary>
        /// <param name="pageId">Page id.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The attachments.</returns>
        internal IAsyncEnumerable<ConfluenceAttachment> GetAttachmentsAsync(string pageId, CancellationToken token)
        {
            return ReadAllAsync<ConfluenceAttachment>("/api/v2/pages/" + Uri.EscapeDataString(pageId) + "/attachments?status=current", (a, site) => a.Links = new ConfluenceLinks { Base = site }, token);
        }

        /// <summary>The files attached anywhere on the site, the latest change first.</summary>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The attachments.</returns>
        internal IAsyncEnumerable<ConfluenceAttachment> GetLatestAttachmentsAsync(CancellationToken token)
        {
            return ReadAllAsync<ConfluenceAttachment>("/api/v2/attachments?status=current&sort=-modified-date", (a, site) => a.Links = new ConfluenceLinks { Base = site }, token);
        }

        /// <summary>Read a page with its body.</summary>
        /// <param name="id">Page id.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The page.</returns>
        internal Task<ConfluenceContent> GetPageAsync(string id, CancellationToken token)
        {
            return _Rest.GetAsync<ConfluenceContent>(_Site + "/api/v2/pages/" + Uri.EscapeDataString(id) + "?body-format=storage", _Credentials, token);
        }

        /// <summary>Read an attachment's description.</summary>
        /// <param name="id">Attachment id.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The attachment.</returns>
        internal Task<ConfluenceAttachment> GetAttachmentAsync(string id, CancellationToken token)
        {
            return _Rest.GetAsync<ConfluenceAttachment>(_Site + "/api/v2/attachments/" + Uri.EscapeDataString(id), _Credentials, token);
        }

        /// <summary>Download an attachment. The service redirects to its file host, where the credentials are not sent.</summary>
        /// <param name="attachment">The attachment.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The file.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the attachment names no download address, or one on another host.</exception>
        internal async Task<byte[]> DownloadAsync(ConfluenceAttachment attachment, CancellationToken token)
        {
            if (String.IsNullOrWhiteSpace(attachment.DownloadLink)) throw new InvalidOperationException("Attachment " + attachment.Id + " has no download link.");
            string url = CrawlRestClient.SameHost(_Site, Address(null, attachment.DownloadLink)!);
            CrawlHttpResponse response = await _Rest.SendAsync(new CrawlRestRequest { Url = url, Credentials = _Credentials, Accept = "*/*" }, token).ConfigureAwait(false);
            return response.Bytes;
        }

        /// <summary>The browser address of an item.</summary>
        /// <param name="siteBase">The base the service gave, or null for the configured site.</param>
        /// <param name="link">The item's link.</param>
        /// <returns>The address, or null without a link.</returns>
        internal string? Address(string? siteBase, string? link)
        {
            if (String.IsNullOrWhiteSpace(link)) return null;
            if (Uri.TryCreate(link, UriKind.Absolute, out Uri? absolute) && (absolute.Scheme == Uri.UriSchemeHttps || absolute.Scheme == Uri.UriSchemeHttp)) return link;
            string root = String.IsNullOrWhiteSpace(siteBase) ? _Site : siteBase.TrimEnd('/');
            if (link.StartsWith("/wiki/", StringComparison.Ordinal) && root.EndsWith("/wiki", StringComparison.Ordinal)) root = root.Substring(0, root.Length - 5);
            return root + (link.StartsWith('/') ? String.Empty : "/") + link;
        }

        /// <summary>An account's display name, or null when the service hides it.</summary>
        /// <param name="accountId">Account id, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The name.</returns>
        internal Task<string?> GetUserNameAsync(string? accountId, CancellationToken token)
        {
            if (String.IsNullOrWhiteSpace(accountId)) return Task.FromResult<string?>(null);
            return NameAsync("user", accountId, async () =>
            {
                ConfluenceResults<ConfluenceUser> found = await _Rest.SendJsonAsync<ConfluenceResults<ConfluenceUser>>(new CrawlRestRequest
                {
                    Method = HttpMethod.Post,
                    Url = _Site + "/api/v2/users-bulk",
                    Credentials = _Credentials,
                    JsonBody = Serialization.Json.Serialize(new ConfluenceUserQuery { AccountIds = new List<string> { accountId } })
                }, token).ConfigureAwait(false);
                ConfluenceUser? user = found.Results.FirstOrDefault();
                return String.IsNullOrWhiteSpace(user?.DisplayName) ? user?.PublicName : user.DisplayName;
            });
        }

        /// <summary>What contains an item, from the closest container outwards: a parent page, or folders and then the space.</summary>
        /// <param name="keySpace">The site's key space.</param>
        /// <param name="parentType">Type of the parent, or null.</param>
        /// <param name="parentId">Id of the parent, or null.</param>
        /// <param name="spaceId">Id of the space.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The containers the account can read.</returns>
        internal async Task<List<CrawlContainer>> GetContainersAsync(string keySpace, string? parentType, string? parentId, string? spaceId, CancellationToken token)
        {
            List<CrawlContainer> containers = new List<CrawlContainer>();
            for (int i = 0; i < _MaxFolders && !String.IsNullOrEmpty(parentId); i++)
            {
                string id = parentId;
                if (parentType == null || parentType == "page")
                {
                    // The parent page states its own place, so the chain ends here.
                    string? title = await NameAsync("page", id, async () => (await _Rest.GetAsync<ConfluenceContent>(_Site + "/api/v2/pages/" + Uri.EscapeDataString(id), _Credentials, token).ConfigureAwait(false)).Title).ConfigureAwait(false);
                    if (title != null) containers.Add(new CrawlContainer(Ontology.NodeWork, keySpace + ".page", id, title));
                    return containers;
                }
                if (parentType != "folder") break;
                string? folder = await NameAsync("folder", id, async () =>
                {
                    ConfluenceContent found = await _Rest.GetAsync<ConfluenceContent>(_Site + "/api/v2/folders/" + Uri.EscapeDataString(id), _Credentials, token).ConfigureAwait(false);
                    return (found.ParentType ?? String.Empty) + "\n" + (found.ParentId ?? String.Empty) + "\n" + found.Title;
                }).ConfigureAwait(false);
                if (folder == null) break;
                string[] parts = folder.Split('\n', 3);
                containers.Add(new CrawlContainer(Ontology.NodeCollection, keySpace + ".folder", id, parts[2]));
                parentType = parts[0].Length == 0 ? null : parts[0];
                parentId = parts[1];
            }
            if (!String.IsNullOrEmpty(spaceId))
            {
                string? space = await NameAsync("space", spaceId, async () => (await _Rest.GetAsync<ConfluenceSpace>(_Site + "/api/v2/spaces/" + Uri.EscapeDataString(spaceId), _Credentials, token).ConfigureAwait(false)).Name).ConfigureAwait(false);
                if (space != null) containers.Add(new CrawlContainer(Ontology.NodeCollection, keySpace + ".space", spaceId, space));
            }
            return containers;
        }

        #endregion

        #region Private-Methods

        /// <summary>Read a name once per plan credentials and ten minutes. One the account may not read is null.</summary>
        private async Task<string?> NameAsync(string kind, string id, Func<Task<string?>> read)
        {
            string key = _Owner + "|" + kind + "|" + id;
            string? cached = _Names.Get(key);
            if (cached != null) return cached.Length == 0 ? null : cached;
            string? name = null;
            try { name = await read().ConfigureAwait(false); }
            catch (CrawlRestException e) when (e.StatusCode == HttpStatusCode.NotFound || e.StatusCode == HttpStatusCode.Forbidden) { }
            _Names.Set(key, name ?? String.Empty, _NameSeconds);
            return String.IsNullOrWhiteSpace(name) ? null : name;
        }

        /// <summary>Read every page of a listing. The service names the site's address once per page, so it is copied to each item.</summary>
        private async IAsyncEnumerable<T> ReadAllAsync<T>(string path, Action<T, string?> setSite, [EnumeratorCancellation] CancellationToken token)
        {
            string first = _Site + path + "&limit=" + _PageSize.ToString(CultureInfo.InvariantCulture);
            // Only the cursor is taken from the next link: behind Atlassian's API gateway the link's path is not the one to call.
            await foreach (ConfluenceResults<T> page in _Rest.GetPagesAsync<ConfluenceResults<T>>(first, p => Next(first, p.Links?.Next), _Credentials, token).ConfigureAwait(false))
            {
                foreach (T item in page.Results)
                {
                    setSite(item, page.Links?.Base);
                    yield return item;
                }
            }
        }

        private static string? Next(string first, string? link)
        {
            int query = link == null ? -1 : link.IndexOf('?', StringComparison.Ordinal);
            string? cursor = query < 0 ? null : link!.Substring(query + 1).Split('&').FirstOrDefault(p => p.StartsWith("cursor=", StringComparison.Ordinal));
            return cursor == null ? null : first + "&" + cursor;
        }

        #endregion
    }
}
