namespace Pneuma.Core.Crawling.Crawlers.SharePoint
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Net;
    using System.Security.Cryptography.X509Certificates;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling.Crawlers.Rest;

    /// <summary>The Microsoft Graph calls a SharePoint plan makes, with its application credentials.</summary>
    public class SharePointGraphClient
    {
        #region Public-Members

        /// <summary>The credentials, for the sign-in step of a connectivity test.</summary>
        public ICrawlCredentials Credentials { get; }

        #endregion

        #region Private-Members

        private readonly CrawlRestClient _Rest;
        private readonly SharePointCrawlSettings _Settings;
        private readonly string _Graph;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="rest">REST client.</param>
        /// <param name="settings">The plan's settings (secrets decrypted).</param>
        /// <param name="tokens">Token cache.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public SharePointGraphClient(CrawlRestClient rest, SharePointCrawlSettings settings, CrawlTokenCache tokens)
        {
            _Rest = rest ?? throw new ArgumentNullException(nameof(rest));
            _Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            if (tokens == null) throw new ArgumentNullException(nameof(tokens));
            _Graph = settings.GraphUrl.Trim().TrimEnd('/');
            string tokenUrl = settings.AuthorityUrl.Trim().TrimEnd('/') + "/" + Uri.EscapeDataString(settings.TenantId.Trim()) + "/oauth2/v2.0/token";
            string scope = new Uri(_Graph).GetLeftPart(UriPartial.Authority) + "/.default";
            bool certificate = settings.Authentication == "Certificate";
            string key = CrawlTokenCache.KeyFor(tokenUrl, scope, settings.ClientId, certificate ? settings.Certificate : settings.ClientSecret, certificate ? settings.CertificatePassword : null, settings.Authentication);
            Credentials = new OAuthCrawlCredentials(rest, tokenUrl, () => TokenForm(tokenUrl, scope), tokens, key);
        }

        #endregion

        #region Public-Methods

        /// <summary>Resolve a configured site (a URL or a site id) without searching, which application permissions do not allow.</summary>
        /// <param name="site">The URL or id.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The site.</returns>
        /// <exception cref="CrawlRestException">Thrown when the site cannot be read.</exception>
        public Task<GraphSite> GetSiteAsync(string site, CancellationToken token)
        {
            return _Rest.GetAsync<GraphSite>(_Graph + "/sites/" + SitePath(site), Credentials, token);
        }

        /// <summary>The path under /sites that names a configured site.</summary>
        /// <param name="site">A site URL or id.</param>
        /// <returns>"{hostname}:/{path}" for a URL, else the id.</returns>
        /// <exception cref="ArgumentException">Thrown when the entry is neither.</exception>
        public static string SitePath(string site)
        {
            string value = (site ?? String.Empty).Trim();
            if (!value.Contains("://", StringComparison.Ordinal))
            {
                if (value.Length == 0 || value.IndexOfAny(new[] { '/', '?', '#', ' ' }) >= 0) throw new ArgumentException("'" + value + "' is neither a site URL (https://...) nor a site ID.");
                return value;
            }
            Uri? uri;
            if (!Uri.TryCreate(value, UriKind.Absolute, out uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                throw new ArgumentException("'" + value + "' is not a valid site URL.");
            string path = uri.AbsolutePath.Trim('/');
            return path.Length == 0 ? uri.Host : uri.Host + ":/" + path;
        }

        /// <summary>A site's document libraries.</summary>
        /// <param name="siteId">Site id.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The libraries.</returns>
        /// <exception cref="CrawlRestException">Thrown when they cannot be listed.</exception>
        public async Task<List<GraphDrive>> GetDrivesAsync(string siteId, CancellationToken token)
        {
            List<GraphDrive> drives = new List<GraphDrive>();
            await foreach (GraphPage<GraphDrive> page in _Rest.GetPagesAsync<GraphPage<GraphDrive>>(_Graph + "/sites/" + siteId + "/drives?$select=id,name", p => p.NextLink, Credentials, token).ConfigureAwait(false))
            {
                drives.AddRange(page.Value.Where(d => !String.IsNullOrEmpty(d.Id)));
            }
            return drives;
        }

        /// <summary>
        /// Read a library's changes: everything when there is no delta link, or when the service has expired it (410 Gone).
        /// An item reported more than once counts as last reported.
        /// </summary>
        /// <param name="driveId">Drive id.</param>
        /// <param name="deltaLink">Where the last successful run ended, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The changes.</returns>
        /// <exception cref="CrawlRestException">Thrown when the library cannot be read.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the service ends the query without a delta link.</exception>
        public async Task<SharePointDelta> GetDeltaAsync(string driveId, string? deltaLink, CancellationToken token)
        {
            // Delta queries are only supported on a library's root.
            string root = _Graph + "/drives/" + driveId + "/root/delta";
            if (!String.IsNullOrEmpty(deltaLink))
            {
                try
                {
                    return await ReadDeltaAsync(CrawlRestClient.SameHost(root, deltaLink!), false, token).ConfigureAwait(false);
                }
                catch (CrawlRestException e) when (e.StatusCode == HttpStatusCode.Gone)
                {
                    if (!String.IsNullOrEmpty(e.Location)) root = CrawlRestClient.SameHost(root, e.Location!);
                }
            }
            return await ReadDeltaAsync(root, true, token).ConfigureAwait(false);
        }

        /// <summary>The files directly in a folder.</summary>
        /// <param name="driveId">Drive id.</param>
        /// <param name="folderId">The folder's item id.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The files.</returns>
        /// <exception cref="CrawlRestException">Thrown when the folder cannot be read.</exception>
        public async Task<List<GraphItem>> GetFilesAsync(string driveId, string folderId, CancellationToken token)
        {
            List<GraphItem> files = new List<GraphItem>();
            await foreach (GraphPage<GraphItem> page in _Rest.GetPagesAsync<GraphPage<GraphItem>>(ItemUrl(driveId, folderId) + "/children?$top=200", p => p.NextLink, Credentials, token).ConfigureAwait(false))
            {
                files.AddRange(page.Value.Where(i => i.File != null));
            }
            return files;
        }

        /// <summary>Read one item with everything a delta query leaves out.</summary>
        /// <param name="driveId">Drive id.</param>
        /// <param name="itemId">Item id.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The item, or null when it no longer exists.</returns>
        /// <exception cref="CrawlRestException">Thrown when it cannot be read.</exception>
        public async Task<GraphItem?> GetItemAsync(string driveId, string itemId, CancellationToken token)
        {
            try
            {
                return await _Rest.GetAsync<GraphItem>(ItemUrl(driveId, itemId), Credentials, token).ConfigureAwait(false);
            }
            catch (CrawlRestException e) when (e.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }
        }

        /// <summary>Check that a library's root can be read.</summary>
        /// <param name="driveId">Drive id.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The root folder.</returns>
        /// <exception cref="CrawlRestException">Thrown when it cannot be read.</exception>
        public Task<GraphItem> GetRootAsync(string driveId, CancellationToken token)
        {
            return _Rest.GetAsync<GraphItem>(_Graph + "/drives/" + driveId + "/root", Credentials, token);
        }

        /// <summary>Check that Graph answers and accepts the token. An application limited to selected sites may be refused the root site; that still proves both.</summary>
        /// <param name="token">Cancellation token.</param>
        /// <returns>A task.</returns>
        /// <exception cref="CrawlRestException">Thrown when Graph refuses the token or fails.</exception>
        public async Task PingAsync(CancellationToken token)
        {
            try
            {
                await _Rest.GetAsync<GraphSite>(_Graph + "/sites/root", Credentials, token).ConfigureAwait(false);
            }
            catch (CrawlRestException e) when (e.StatusCode == HttpStatusCode.Forbidden || e.StatusCode == HttpStatusCode.NotFound)
            {
            }
        }

        /// <summary>
        /// Download a file from its pre-authorized address. The address is on another host and expires quickly, so no
        /// credentials are sent and an expired one is replaced once.
        /// </summary>
        /// <param name="driveId">Drive id.</param>
        /// <param name="itemId">Item id.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The content.</returns>
        /// <exception cref="CrawlRestException">Thrown when the file is gone or the download fails.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the service gives no download address.</exception>
        public async Task<byte[]> DownloadAsync(string driveId, string itemId, CancellationToken token)
        {
            for (int attempt = 0; ; attempt++)
            {
                GraphItem? item = await GetItemAsync(driveId, itemId, token).ConfigureAwait(false);
                if (item == null) throw new CrawlRestException("The file no longer exists in the library.", 404, "itemNotFound", null);
                if (String.IsNullOrEmpty(item.DownloadUrl)) throw new InvalidOperationException("Microsoft Graph gave no download address for " + (item.Name ?? itemId) + ".");
                try
                {
                    CrawlHttpResponse response = await _Rest.SendAsync(new CrawlRestRequest { Url = item.DownloadUrl!, Accept = "*/*" }, token).ConfigureAwait(false);
                    return response.Bytes;
                }
                catch (CrawlRestException e) when (attempt == 0 && (e.StatusCode == HttpStatusCode.Unauthorized || e.StatusCode == HttpStatusCode.Forbidden || e.StatusCode == HttpStatusCode.NotFound || e.StatusCode == HttpStatusCode.Gone))
                {
                }
                catch (CrawlRestException e)
                {
                    // The address carries its own authorization, so it must not reach an error message or a log.
                    string status = e.StatusCode == null ? "an error" : ((int)e.StatusCode.Value).ToString(CultureInfo.InvariantCulture);
                    throw new CrawlRestException("The download host returned " + status + " for " + (item.Name ?? itemId) + ".", e.StatusCode == null ? 0 : (int)e.StatusCode.Value, e.ErrorCode, null);
                }
            }
        }

        #endregion

        #region Private-Methods

        private string ItemUrl(string driveId, string itemId)
        {
            return _Graph + "/drives/" + driveId + "/items/" + itemId;
        }

        private async Task<SharePointDelta> ReadDeltaAsync(string url, bool isFull, CancellationToken token)
        {
            SharePointDelta delta = new SharePointDelta { IsFull = isFull };
            await foreach (GraphPage<GraphItem> page in _Rest.GetPagesAsync<GraphPage<GraphItem>>(url, p => p.NextLink, Credentials, token).ConfigureAwait(false))
            {
                foreach (GraphItem item in page.Value)
                {
                    if (!String.IsNullOrEmpty(item.Id)) delta.Items[item.Id] = item;
                }
                if (!String.IsNullOrEmpty(page.DeltaLink)) delta.DeltaLink = page.DeltaLink!;
            }
            if (delta.DeltaLink.Length == 0) throw new InvalidOperationException("Microsoft Graph ended the delta query without a delta link.");
            return delta;
        }

        private Dictionary<string, string> TokenForm(string tokenUrl, string scope)
        {
            Dictionary<string, string> form = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "client_id", _Settings.ClientId.Trim() },
                { "scope", scope },
                { "grant_type", "client_credentials" }
            };
            if (_Settings.Authentication == "Certificate")
            {
                using (X509Certificate2 certificate = EntraCertificate.Load(_Settings.Certificate, _Settings.CertificatePassword))
                {
                    form["client_assertion_type"] = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer";
                    form["client_assertion"] = EntraCertificate.SignAssertion(certificate, _Settings.ClientId.Trim(), tokenUrl, DateTime.UtcNow);
                }
            }
            else
            {
                form["client_secret"] = _Settings.ClientSecret ?? String.Empty;
            }
            return form;
        }

        #endregion
    }
}
