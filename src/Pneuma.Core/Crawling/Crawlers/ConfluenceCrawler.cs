namespace Pneuma.Core.Crawling.Crawlers
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Runtime.CompilerServices;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling.Crawlers.Confluence;
    using Pneuma.Core.Crawling.Crawlers.Rest;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Ingestion.Models;

    /// <summary>
    /// Crawls Confluence Cloud spaces. Between full listings, a run reads pages newest change first and stops at the last one
    /// it saw. The page hierarchy and authors go to the graph.
    /// </summary>
    public class ConfluenceCrawler : IIncrementalCrawler
    {
        #region Public-Members

        /// <inheritdoc />
        public CrawlPlanTypeEnum Type => CrawlPlanTypeEnum.Confluence;

        /// <inheritdoc />
        public string DisplayName => "Confluence";

        /// <inheritdoc />
        public string Description => "Ingests the pages of Confluence Cloud spaces, and optionally their attachments. Later runs read only what changed, and a periodic full listing finds deletions. Page hierarchy and authors go to the graph. Confluence permissions are not carried over: everyone who can read the subject can read its content.";

        #endregion

        #region Private-Members

        private const string _PagePrefix = "page/";
        private const string _AttachmentPrefix = "attachment/";
        private const string _AttachmentsPart = "attachments";

        /// <summary>Read a little past the last change seen: saves that finish together may be listed late.</summary>
        private static readonly TimeSpan _Overlap = TimeSpan.FromMinutes(10);

        private readonly CrawlRestClient _Rest;
        private readonly CrawlTokenCache _Names = new CrawlTokenCache();

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="rest">REST client.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="rest"/> is null.</exception>
        public ConfluenceCrawler(CrawlRestClient rest)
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
            ConfluenceCrawlSettings? settings = plan?.Confluence;
            if (settings == null) return problems;
            if (!CrawlSettingChecks.IsBaseUrl(settings.BaseUrl)) problems.Add("confluence.baseUrl must be an http or https URL.");
            foreach (string space in CrawlSettingChecks.Entries(settings.Spaces).Where(s => !CrawlSettingChecks.IsKey(s))) problems.Add("confluence.spaces: '" + space + "' is not a space key.");
            return problems;
        }

        /// <inheritdoc />
        public async Task<ConnectivityResult> TestAsync(CrawlPlan plan, CancellationToken token)
        {
            ConnectivityResult result = new ConnectivityResult();
            List<string> problems = plan?.Confluence == null
                ? new List<string> { "Confluence settings are required." }
                : CrawlSettingsCodec.Validate(plan.Confluence).Concat(CheckSettings(plan)).ToList();
            if (!result.Add("settings", problems.Count == 0, problems.Count == 0 ? "Settings are complete." : String.Join(" ", problems))) return result;

            ConfluenceClient client = new ConfluenceClient(_Rest, plan!.Confluence!, new CrawlTokenCache());
            if (!await RestConnectivity.SignInAsync(result, "Confluence", "Check the email address and API token.", () => client.SignInAsync(token)).ConfigureAwait(false)) return result;
            foreach (string key in CrawlSettingChecks.Entries(plan.Confluence!.Spaces))
            {
                await RestConnectivity.StepAsync(result, "space " + key, "Read the space.", "Check the key, and that the account can open the space.",
                    async () => await client.PeekAsync((await client.GetSpaceAsync(key, token).ConfigureAwait(false)).Id, token).ConfigureAwait(false)).ConfigureAwait(false);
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
        /// <exception cref="InvalidOperationException">Thrown when the account cannot read a configured space.</exception>
        /// <exception cref="CrawlRestException">Thrown when the service answers with an error.</exception>
        public async Task<CrawlListing> ListAsync(CrawlPlan plan, IReadOnlyDictionary<string, string> state, IReadOnlyCollection<CrawlObject> baseline, CancellationToken token)
        {
            ConfluenceCrawlSettings settings = Settings(plan);
            ConfluenceClient client = new ConfluenceClient(_Rest, settings, _Names);
            DateTime startedUtc = DateTime.UtcNow;
            bool isFull = CrawlReconciliation.IsDue(state, settings.ReconcileHours);
            Dictionary<string, CrawledObject> found = new Dictionary<string, CrawledObject>(StringComparer.Ordinal);
            CrawlListing listing = new CrawlListing { IsComplete = isFull };
            DateTime? newestFile = CrawlReconciliation.Since(state, _AttachmentsPart);

            foreach (string key in CrawlSettingChecks.Entries(settings.Spaces))
            {
                ConfluenceSpace space = await client.GetSpaceAsync(key, token).ConfigureAwait(false);
                DateTime? since = isFull ? null : CrawlReconciliation.Since(state, space.Id);
                DateTime? newest = CrawlReconciliation.Since(state, space.Id);
                await foreach (ConfluenceContent page in client.GetPagesAsync(space.Id, since != null, token).ConfigureAwait(false))
                {
                    DateTime? changed = Time(page.Version?.CreatedAt);
                    if (since != null && changed != null && changed.Value < since.Value - _Overlap) break;
                    newest = CrawlReconciliation.Later(newest, changed);
                    string title = page.Title ?? page.Id;
                    found[_PagePrefix + page.Id] = new CrawledObject
                    {
                        Key = _PagePrefix + page.Id,
                        Uri = client.Address(page.Links?.Base, page.Links?.WebUi) ?? client.Address(null, "/pages/viewpage.action?pageId=" + page.Id),
                        FilterPath = space.Key + "/" + title,
                        Title = title,
                        ContentType = "text/html",
                        ModifiedUtc = changed,
                        // The parent is part of the version because a move changes the page's place in the graph.
                        VersionToken = Version(page.Version) + "|" + page.ParentId
                    };
                    if (!settings.IncludeAttachments || !isFull) continue;
                    await foreach (ConfluenceAttachment file in client.GetAttachmentsAsync(page.Id, token).ConfigureAwait(false))
                    {
                        newestFile = CrawlReconciliation.Later(newestFile, Time(file.Version?.CreatedAt));
                        Add(found, client, file, page.Id);
                    }
                }
                CrawlReconciliation.SetSince(listing, space.Id, newest);
            }

            if (settings.IncludeAttachments && !isFull)
            {
                HashSet<string> pages = new HashSet<string>(baseline.Select(o => o.ExternalKey).Concat(found.Keys).Where(k => k.StartsWith(_PagePrefix, StringComparison.Ordinal)), StringComparer.Ordinal);
                // With nothing attached at the last full listing, anything attached since then is new.
                DateTime from = (newestFile ?? CrawlReconciliation.LastFull(state) ?? DateTime.MinValue.Add(_Overlap)) - _Overlap;
                await foreach (ConfluenceAttachment file in client.GetLatestAttachmentsAsync(token).ConfigureAwait(false))
                {
                    DateTime? changed = Time(file.Version?.CreatedAt);
                    if (changed != null && changed.Value < from) break;
                    newestFile = CrawlReconciliation.Later(newestFile, changed);
                    if (file.PageId != null && pages.Contains(_PagePrefix + file.PageId)) Add(found, client, file, file.PageId);
                }
            }
            CrawlReconciliation.SetSince(listing, _AttachmentsPart, newestFile);
            CrawlReconciliation.Remember(state, listing, isFull ? startedUtc : null);
            listing.Objects.AddRange(found.Values);
            return listing;
        }

        /// <inheritdoc />
        /// <exception cref="ArgumentException">Thrown when the key is not a Confluence key.</exception>
        /// <exception cref="CrawlRestException">Thrown when the item cannot be read.</exception>
        public async Task<ResolvedContent> OpenAsync(CrawlPlan plan, string key, CancellationToken token)
        {
            ConfluenceCrawlSettings settings = Settings(plan);
            ConfluenceClient client = new ConfluenceClient(_Rest, settings, _Names);
            string keySpace = "confluence." + CrawlSettingChecks.HostOf(settings.BaseUrl);
            if (key != null && key.StartsWith(_AttachmentPrefix, StringComparison.Ordinal))
            {
                ConfluenceAttachment file = await client.GetAttachmentAsync(key.Substring(_AttachmentPrefix.Length), token).ConfigureAwait(false);
                CrawlFactBuilder about = new CrawlFactBuilder(plan.Id, "Confluence attachment", key, keySpace + ".attachment", file.Id, file.Title ?? file.Id);
                if (file.PageId != null) about.ContainedIn(await client.GetContainersAsync(keySpace, "page", file.PageId, null, token).ConfigureAwait(false));
                about.CreatedBy("atlassian", file.Version?.AuthorId, await client.GetUserNameAsync(file.Version?.AuthorId, token).ConfigureAwait(false));
                return new ResolvedContent { Bytes = await client.DownloadAsync(file, token).ConfigureAwait(false), Facts = about.Facts };
            }
            if (key == null || !key.StartsWith(_PagePrefix, StringComparison.Ordinal)) throw new ArgumentException("'" + key + "' is not a Confluence item key.");

            ConfluenceContent page = await client.GetPageAsync(key.Substring(_PagePrefix.Length), token).ConfigureAwait(false);
            string title = page.Title ?? page.Id;
            CrawlFactBuilder facts = new CrawlFactBuilder(plan.Id, "Confluence page", key, keySpace + ".page", page.Id, title);
            facts.ContainedIn(await client.GetContainersAsync(keySpace, page.ParentType, page.ParentId, page.SpaceId, token).ConfigureAwait(false));
            facts.CreatedBy("atlassian", page.AuthorId, await client.GetUserNameAsync(page.AuthorId, token).ConfigureAwait(false));
            return new ResolvedContent
            {
                Bytes = CrawlHtml.Document(title, ConfluenceStorageFormat.ToHtml(page.Body?.Storage?.Value)),
                DeclaredDocumentType = "Html",
                Facts = facts.Facts
            };
        }

        #endregion

        #region Private-Methods

        private static void Add(Dictionary<string, CrawledObject> found, ConfluenceClient client, ConfluenceAttachment file, string pageId)
        {
            string title = file.Title ?? file.Id;
            found[_AttachmentPrefix + file.Id] = new CrawledObject
            {
                Key = _AttachmentPrefix + file.Id,
                Uri = client.Address(file.Links?.Base, file.WebuiLink) ?? client.Address(null, "/pages/viewpageattachments.action?pageId=" + pageId),
                FilterPath = "attachments/" + title,
                Title = title,
                ContentType = file.MediaType,
                SizeBytes = file.FileSize,
                ModifiedUtc = Time(file.Version?.CreatedAt),
                VersionToken = Version(file.Version) + "|" + pageId
            };
        }

        private static string Version(ConfluenceVersion? version)
        {
            return "v" + (version?.Number ?? 0).ToString(CultureInfo.InvariantCulture);
        }

        private static DateTime? Time(string? text)
        {
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset value) ? value.UtcDateTime : null;
        }

        private static ConfluenceCrawlSettings Settings(CrawlPlan plan)
        {
            return plan?.Confluence ?? throw new ArgumentException("A Confluence plan needs confluence settings.");
        }

        #endregion
    }
}
