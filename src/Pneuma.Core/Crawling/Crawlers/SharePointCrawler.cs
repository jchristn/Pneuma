namespace Pneuma.Core.Crawling.Crawlers
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Runtime.CompilerServices;
    using System.Security.Cryptography.X509Certificates;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling.Crawlers.Rest;
    using Pneuma.Core.Crawling.Crawlers.SharePoint;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Ingestion.Models;

    /// <summary>
    /// Crawls SharePoint Online document libraries through Microsoft Graph. The first run lists everything; later runs ask
    /// each library for its changes. A file is re-ingested when its cTag changes, so a rename or a move only updates the link.
    /// </summary>
    public class SharePointCrawler : IIncrementalCrawler
    {
        #region Public-Members

        /// <inheritdoc />
        public CrawlPlanTypeEnum Type => CrawlPlanTypeEnum.SharePoint;

        /// <inheritdoc />
        public string DisplayName => "SharePoint Online";

        /// <inheritdoc />
        public string Description => "Ingests the files in SharePoint Online document libraries through Microsoft Graph. Later runs read only what changed; a file is re-ingested when its content changes, and a rename or move only updates its link. SharePoint permissions are not carried over: everyone who can read the subject can read its content.";

        #endregion

        #region Private-Members

        private readonly CrawlRestClient _Rest;
        private readonly CrawlTokenCache _Tokens = new CrawlTokenCache();

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="rest">REST client.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="rest"/> is null.</exception>
        public SharePointCrawler(CrawlRestClient rest)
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
            SharePointCrawlSettings? settings = plan?.SharePoint;
            if (settings == null) return problems;
            foreach (string site in CrawlSettingChecks.Entries(settings.Sites))
            {
                try { SharePointGraphClient.SitePath(site); }
                catch (ArgumentException e) { problems.Add("sharePoint.sites: " + e.Message); }
            }
            if (!CrawlSettingChecks.IsBaseUrl(settings.AuthorityUrl)) problems.Add("sharePoint.authorityUrl must be an http or https URL.");
            if (!CrawlSettingChecks.IsBaseUrl(settings.GraphUrl)) problems.Add("sharePoint.graphUrl must be an http or https URL.");
            if (settings.Authentication == "Certificate")
            {
                if (!String.IsNullOrWhiteSpace(settings.Certificate))
                {
                    // A password already stored cannot be read here, so a new certificate that needs it is checked on use.
                    bool passwordStored = String.IsNullOrEmpty(settings.CertificatePassword) && storedSecrets != null && storedSecrets.Contains("certificatePassword");
                    try
                    {
                        if (!passwordStored) EntraCertificate.Load(settings.Certificate, settings.CertificatePassword).Dispose();
                    }
                    catch (ArgumentException e) { problems.Add("sharePoint.certificate: " + e.Message); }
                }
                else if (storedSecrets == null || !storedSecrets.Contains("certificate")) problems.Add("sharePoint.certificate is required for certificate sign-in.");
            }
            else if (String.IsNullOrEmpty(settings.ClientSecret) && (storedSecrets == null || !storedSecrets.Contains("clientSecret")))
            {
                problems.Add("sharePoint.clientSecret is required for client secret sign-in.");
            }
            return problems;
        }

        /// <inheritdoc />
        public async Task<ConnectivityResult> TestAsync(CrawlPlan plan, CancellationToken token)
        {
            ConnectivityResult result = new ConnectivityResult();
            List<string> problems = plan?.SharePoint == null
                ? new List<string> { "SharePoint settings are required." }
                : CrawlSettingsCodec.Validate(plan.SharePoint).Concat(CheckSettings(plan)).ToList();
            if (!result.Add("settings", problems.Count == 0, problems.Count == 0 ? "Settings are complete." : String.Join(" ", problems))) return result;

            SharePointCrawlSettings settings = plan!.SharePoint!;
            // A private token cache, so the test signs in with the credentials as they are now.
            SharePointGraphClient graph = new SharePointGraphClient(_Rest, settings, new CrawlTokenCache());
            if (!await RestConnectivity.StepAsync(result, "token", "Signed in to Microsoft Entra ID as the application.", "Check the tenant ID, client ID, and credential.",
                () => graph.Credentials.GetAsync(token)).ConfigureAwait(false)) return result;
            if (!await RestConnectivity.StepAsync(result, "graph", "Microsoft Graph answered and accepted the token.", "Check the Graph URL and the application's permissions.",
                () => graph.PingAsync(token)).ConfigureAwait(false)) return result;

            List<string> wanted = CrawlSettingChecks.Entries(settings.Drives);
            HashSet<string> matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool allSitesListed = true;
            foreach (string site in CrawlSettingChecks.Entries(settings.Sites))
            {
                List<SharePointDrive> drives = new List<SharePointDrive>();
                bool listed = await RestConnectivity.StepAsync(result, "site " + site, "Read the site and listed its libraries.",
                    "Check the address, and that the application has Sites.Read.All, or Sites.Selected with read access granted to this site.",
                    async () => { drives = await SiteDrivesAsync(graph, site, wanted, matched, token).ConfigureAwait(false); }).ConfigureAwait(false);
                if (!listed) allSitesListed = false;
                foreach (SharePointDrive drive in drives)
                {
                    await RestConnectivity.StepAsync(result, "drive " + drive.SiteName + "/" + drive.Name, "Read the library.", "Check the application's access to this library.",
                        () => graph.GetRootAsync(drive.Id, token)).ConfigureAwait(false);
                }
            }
            if (allSitesListed)
            {
                foreach (string name in wanted.Where(w => !matched.Contains(w))) result.Add("drive " + name, false, "No site has a library with this name or ID. Check the library list.");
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
        /// <exception cref="InvalidOperationException">Thrown when a configured library does not exist.</exception>
        /// <exception cref="CrawlRestException">Thrown when a site or library cannot be read.</exception>
        public async Task<CrawlListing> ListAsync(CrawlPlan plan, IReadOnlyDictionary<string, string> state, IReadOnlyCollection<CrawlObject> baseline, CancellationToken token)
        {
            SharePointCrawlSettings settings = Settings(plan);
            SharePointGraphClient graph = new SharePointGraphClient(_Rest, settings, _Tokens);
            List<string> wanted = CrawlSettingChecks.Entries(settings.Drives);
            HashSet<string> matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, SharePointDrive> drives = new Dictionary<string, SharePointDrive>(StringComparer.Ordinal);
            foreach (string site in CrawlSettingChecks.Entries(settings.Sites))
            {
                foreach (SharePointDrive drive in await SiteDrivesAsync(graph, site, wanted, matched, token).ConfigureAwait(false)) drives[drive.Id] = drive;
            }
            string? missing = wanted.FirstOrDefault(w => !matched.Contains(w));
            if (missing != null) throw new InvalidOperationException("No site has a library named '" + missing + "'.");

            HashSet<string> tracked = new HashSet<string>(baseline.Select(o => o.ExternalKey), StringComparer.Ordinal);
            CrawlListing listing = new CrawlListing { IsComplete = false };
            foreach (SharePointDrive drive in drives.Values)
            {
                token.ThrowIfCancellationRequested();
                await new SharePointDriveLister(graph, drive, settings.FolderPath, tracked).ListAsync(state, listing, token).ConfigureAwait(false);
            }
            // A library that was deleted reports nothing at all, so what it held is gone.
            foreach (string key in tracked.Where(k => !drives.ContainsKey(k.Split('/')[0]))) listing.RemovedKeys.Add(key);
            return listing;
        }

        /// <inheritdoc />
        /// <exception cref="ArgumentException">Thrown when the key is not a SharePoint key.</exception>
        public async Task<ResolvedContent> OpenAsync(CrawlPlan plan, string key, CancellationToken token)
        {
            string[] parts = (key ?? String.Empty).Split('/');
            if (parts.Length != 2) throw new ArgumentException("'" + key + "' is not a SharePoint item key.");
            SharePointGraphClient graph = new SharePointGraphClient(_Rest, Settings(plan), _Tokens);
            return new ResolvedContent { Bytes = await graph.DownloadAsync(parts[0], parts[1], token).ConfigureAwait(false) };
        }

        #endregion

        #region Private-Methods

        private static async Task<List<SharePointDrive>> SiteDrivesAsync(SharePointGraphClient graph, string site, List<string> wanted, HashSet<string> matched, CancellationToken token)
        {
            GraphSite found = await graph.GetSiteAsync(site, token).ConfigureAwait(false);
            string siteName = String.IsNullOrWhiteSpace(found.DisplayName) ? site : found.DisplayName!;
            List<SharePointDrive> result = new List<SharePointDrive>();
            foreach (GraphDrive drive in await graph.GetDrivesAsync(found.Id, token).ConfigureAwait(false))
            {
                string name = drive.Name ?? drive.Id;
                string? match = wanted.FirstOrDefault(w => String.Equals(w, name, StringComparison.OrdinalIgnoreCase) || String.Equals(w, drive.Id, StringComparison.Ordinal));
                if (wanted.Count > 0 && match == null) continue;
                if (match != null) matched.Add(match);
                result.Add(new SharePointDrive { Id = drive.Id, Name = name, SiteName = siteName });
            }
            return result;
        }

        private static SharePointCrawlSettings Settings(CrawlPlan plan)
        {
            return plan?.SharePoint ?? throw new ArgumentException("A SharePoint plan needs sharePoint settings.");
        }

        #endregion
    }
}
