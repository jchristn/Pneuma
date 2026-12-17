namespace Pneuma.Core.Crawling
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Models;
    using Pneuma.Core.Serialization;

    /// <summary>
    /// Lists a plan's source for <see cref="CrawlSyncService"/>, giving an incremental crawler the state its last successful
    /// run left. The state is dropped, and everything is listed again, when the plan's settings, filter, or change flags
    /// differ from the ones it was saved under, because objects skipped under the old ones would never be listed again.
    /// Writes nothing.
    /// </summary>
    public class CrawlLister
    {
        #region Public-Members

        /// <summary>State name holding the fingerprint of the settings the state was saved under.</summary>
        public const string ScopeName = "plan.scope";

        #endregion

        #region Private-Members

        private readonly DatabaseDriverBase _Db;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="db">Database driver.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="db"/> is null.</exception>
        public CrawlLister(DatabaseDriverBase db)
        {
            _Db = db ?? throw new ArgumentNullException(nameof(db));
        }

        #endregion

        #region Public-Methods

        /// <summary>Check the plan, then list its source.</summary>
        /// <param name="crawler">The plan's crawler.</param>
        /// <param name="plan">The plan with its secrets decrypted.</param>
        /// <param name="isStored">True when the plan is stored (its tracked objects and state are used); false for a draft.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The listing and what to compare it to.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the plan can no longer run as configured.</exception>
        public async Task<CrawlSourceListing> ListAsync(ICrawler crawler, CrawlPlan plan, bool isStored, CancellationToken token)
        {
            if (crawler == null) throw new ArgumentNullException(nameof(crawler));
            if (plan == null) throw new ArgumentNullException(nameof(plan));

            List<string> problems = await crawler.CheckRunAsync(plan, token).ConfigureAwait(false);
            if (problems.Count > 0) throw new InvalidOperationException(String.Join(" ", problems));

            CrawlSourceListing result = new CrawlSourceListing();
            if (isStored) result.Baseline = await _Db.CrawlObjects.EnumerateByPlanAsync(plan.TenantId, plan.Id, token).ConfigureAwait(false);

            IIncrementalCrawler? incremental = crawler as IIncrementalCrawler;
            if (incremental == null)
            {
                await foreach (CrawledObject obj in crawler.EnumerateAsync(plan, token).ConfigureAwait(false))
                {
                    token.ThrowIfCancellationRequested();
                    result.Listing.Objects.Add(obj);
                }
                return result;
            }

            Dictionary<string, string> stored = isStored
                ? await _Db.CrawlPlanStates.ReadAsync(plan.TenantId, plan.Id, token).ConfigureAwait(false)
                : new Dictionary<string, string>(StringComparer.Ordinal);
            string scope = ScopeOf(plan);
            Dictionary<string, string> usable = new Dictionary<string, string>(StringComparer.Ordinal);
            if (CanResume(plan, stored, scope, result.Baseline))
            {
                foreach (KeyValuePair<string, string> pair in stored.Where(p => p.Key != ScopeName)) usable[pair.Key] = pair.Value;
            }

            result.Listing = await incremental.ListAsync(plan, usable, result.Baseline, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!isStored) return result;

            Dictionary<string, string> next = new Dictionary<string, string>(result.Listing.State, StringComparer.Ordinal);
            next[ScopeName] = scope;
            result.StateChanges = Diff(stored, next);

            if (result.Baseline.Count > 0 && result.Listing.Objects.Count > 0)
            {
                List<SubjectLink> links = await _Db.SubjectLinks.EnumerateByCrawlPlanAsync(plan.TenantId, plan.Id, token).ConfigureAwait(false);
                foreach (SubjectLink link in links) result.Links[link.Id] = link;
            }
            return result;
        }

        /// <summary>A fingerprint of everything that decides which objects a plan lists, keeps, and acts on.</summary>
        /// <param name="plan">The plan.</param>
        /// <returns>A hexadecimal SHA-256.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="plan"/> is null.</exception>
        public static string ScopeOf(CrawlPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            StringBuilder text = new StringBuilder();
            foreach (CrawlPlanSetting row in CrawlSettingsCodec.ToRows(plan))
            {
                if (row.Name == CrawlSettingsCodec.LabelRow || row.Name.StartsWith(CrawlSettingsCodec.TagPrefix, StringComparison.Ordinal)) continue;
                text.Append(row.Name).Append('\u001f').Append(row.Ordinal.ToString(CultureInfo.InvariantCulture)).Append('\u001f').Append(row.Value).Append('\u001e');
            }
            if (plan.Sql?.Mapping != null) text.Append(Json.Serialize(plan.Sql.Mapping)).Append('\u001e');
            text.Append(plan.Filter.MinSizeBytes.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(plan.Filter.MaxSizeBytes.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(plan.ProcessAdditions).Append('|').Append(plan.ProcessUpdates).Append('|').Append(plan.ProcessDeletions);
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
        }

        #endregion

        #region Private-Methods

        private static bool CanResume(CrawlPlan plan, Dictionary<string, string> stored, string scope, List<CrawlObject> baseline)
        {
            string? savedScope;
            if (!stored.TryGetValue(ScopeName, out savedScope) || !String.Equals(savedScope, scope, StringComparison.Ordinal)) return false;
            // Objects over an object limit, and objects whose link was deleted, are only found again by listing everything.
            if (plan.Filter.MaxObjects > 0) return false;
            if (plan.ProcessAdditions && baseline.Any(o => o.LinkId == null)) return false;
            return true;
        }

        private static Dictionary<string, string?> Diff(Dictionary<string, string> stored, Dictionary<string, string> next)
        {
            Dictionary<string, string?> changes = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> pair in next)
            {
                string? current;
                if (!stored.TryGetValue(pair.Key, out current) || !String.Equals(current, pair.Value, StringComparison.Ordinal)) changes[pair.Key] = pair.Value;
            }
            foreach (string name in stored.Keys.Where(k => !next.ContainsKey(k))) changes[name] = null;
            return changes;
        }

        #endregion
    }
}
