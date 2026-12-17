namespace Pneuma.Core.Crawling
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Models;

    /// <summary>
    /// Compares a source's listing with a plan's baseline and decides what to do with each object. Pure: nothing is
    /// read or written, so a run and a preview plan the same way.
    /// </summary>
    public static class CrawlDeltaPlanner
    {
        #region Public-Methods

        /// <summary>Plan a run from a complete listing.</summary>
        /// <param name="plan">The plan (filter, flags, and deletion limit).</param>
        /// <param name="listed">What the source lists now.</param>
        /// <param name="baseline">The plan's crawl objects from earlier runs.</param>
        /// <returns>The planned actions.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public static CrawlDelta Compute(CrawlPlan plan, IEnumerable<CrawledObject> listed, IEnumerable<CrawlObject> baseline)
        {
            if (listed == null) throw new ArgumentNullException(nameof(listed));
            if (baseline == null) throw new ArgumentNullException(nameof(baseline));
            return Compute(plan, new CrawlSourceListing
            {
                Listing = new CrawlListing { Objects = listed.ToList() },
                Baseline = baseline.ToList()
            });
        }

        /// <summary>Plan a run from a complete or incremental listing.</summary>
        /// <param name="plan">The plan (filter, flags, and deletion limit).</param>
        /// <param name="source">The listing, the plan's tracked objects, and their links.</param>
        /// <returns>The planned actions.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public static CrawlDelta Compute(CrawlPlan plan, CrawlSourceListing source)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (source == null) throw new ArgumentNullException(nameof(source));
            List<CrawledObject> listed = source.Listing.Objects;
            List<CrawlObject> baseline = source.Baseline;

            Dictionary<string, CrawlObject> known = new Dictionary<string, CrawlObject>(StringComparer.Ordinal);
            foreach (CrawlObject obj in baseline)
            {
                if (!known.ContainsKey(obj.ExternalKey)) known[obj.ExternalKey] = obj;
            }

            CrawlDelta delta = new CrawlDelta();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> kept = new HashSet<string>(StringComparer.Ordinal);

            foreach (CrawledObject obj in listed)
            {
                if (obj == null || obj.IsFolder || String.IsNullOrEmpty(obj.Key)) continue;
                if (!seen.Add(obj.Key)) continue;
                delta.Enumerated++;
                delta.BytesEnumerated += Math.Max(0L, obj.SizeBytes);

                CrawlObject? prior;
                known.TryGetValue(obj.Key, out prior);

                string? reason = CrawlFilterMatcher.Reject(plan.Filter, obj);
                if (reason == null && plan.Filter.MaxObjects > 0 && kept.Count >= plan.Filter.MaxObjects) reason = "Over the plan's object limit (" + plan.Filter.MaxObjects + ").";
                if (reason != null)
                {
                    delta.Items.Add(new CrawlDeltaItem { Key = obj.Key, Action = CrawlActionEnum.Skip, Source = obj, Baseline = prior, Detail = reason });
                    continue;
                }
                kept.Add(obj.Key);

                if (prior == null || prior.LinkId == null)
                {
                    if (plan.ProcessAdditions) delta.Items.Add(new CrawlDeltaItem { Key = obj.Key, Action = CrawlActionEnum.Add, Source = obj, Baseline = prior });
                    else delta.Items.Add(new CrawlDeltaItem { Key = obj.Key, Action = CrawlActionEnum.Skip, Source = obj, Baseline = prior, Detail = "Additions are off." });
                    continue;
                }

                if (Changed(prior.VersionToken, obj.VersionToken))
                {
                    if (plan.ProcessUpdates) delta.Items.Add(new CrawlDeltaItem { Key = obj.Key, Action = CrawlActionEnum.Update, Source = obj, Baseline = prior });
                    else delta.Items.Add(new CrawlDeltaItem { Key = obj.Key, Action = CrawlActionEnum.Skip, Source = obj, Baseline = prior, Detail = "Updates are off." });
                    continue;
                }

                if (prior.Status == CrawlObjectStatusEnum.Failed && plan.RetryFailedObjects)
                {
                    delta.Items.Add(new CrawlDeltaItem { Key = obj.Key, Action = CrawlActionEnum.Retry, Source = obj, Baseline = prior });
                    continue;
                }

                string? renamed = plan.ProcessUpdates ? Renamed(source, prior, obj) : null;
                delta.Items.Add(new CrawlDeltaItem
                {
                    Key = obj.Key,
                    Action = renamed == null ? CrawlActionEnum.Unchanged : CrawlActionEnum.Metadata,
                    Source = obj,
                    Baseline = prior,
                    Detail = renamed
                });
            }

            List<CrawlObject> unlisted = new List<CrawlObject>();
            if (!source.Listing.IsComplete)
            {
                // Only changes were listed: an object that was not mentioned is still there.
                unlisted = known.Values.Where(o => !seen.Contains(o.ExternalKey) && !source.Listing.RemovedKeys.Contains(o.ExternalKey)).ToList();
                foreach (CrawlObject obj in unlisted)
                {
                    CrawlActionEnum action = CrawlActionEnum.Unchanged;
                    if (obj.Status == CrawlObjectStatusEnum.Missing) action = CrawlActionEnum.Missing;
                    else if (obj.Status == CrawlObjectStatusEnum.Failed && plan.RetryFailedObjects && obj.LinkId != null) action = CrawlActionEnum.Retry;
                    delta.Items.Add(new CrawlDeltaItem { Key = obj.ExternalKey, Action = action, Baseline = obj });
                }
            }
            HashSet<string> present = new HashSet<string>(unlisted.Select(o => o.ExternalKey), StringComparer.Ordinal);

            List<CrawlObject> gone = known.Values.Where(o => !kept.Contains(o.ExternalKey) && !present.Contains(o.ExternalKey)).OrderBy(o => o.ExternalKey, StringComparer.Ordinal).ToList();
            if (plan.ProcessDeletions)
            {
                int linked = known.Values.Count(o => o.LinkId != null);
                int deleting = gone.Count(o => o.LinkId != null);
                if (linked > 0 && deleting > 0 && plan.MaxDeletionFraction < 1.0 && (double)deleting / linked > plan.MaxDeletionFraction) delta.DeletionsHeld = true;
                foreach (CrawlObject obj in gone)
                {
                    delta.Items.Add(new CrawlDeltaItem { Key = obj.ExternalKey, Action = CrawlActionEnum.Delete, Baseline = obj });
                }
            }
            else
            {
                foreach (CrawlObject obj in gone)
                {
                    delta.Items.Add(new CrawlDeltaItem { Key = obj.ExternalKey, Action = CrawlActionEnum.Missing, Baseline = obj });
                }
            }
            return delta;
        }

        /// <summary>
        /// True when an object changed: its version token differs, or either side has none (a source without version
        /// tokens re-ingests every run, and unchanged content then completes early by content hash).
        /// </summary>
        /// <param name="prior">The stored token.</param>
        /// <param name="current">The listed token.</param>
        /// <returns>True when changed.</returns>
        public static bool Changed(string? prior, string? current)
        {
            if (String.IsNullOrEmpty(prior) || String.IsNullOrEmpty(current)) return true;
            return !String.Equals(prior, current, StringComparison.Ordinal);
        }

        #endregion

        #region Private-Methods

        private static string? Renamed(CrawlSourceListing source, CrawlObject prior, CrawledObject obj)
        {
            SubjectLink? link;
            if (prior.LinkId == null || !source.Links.TryGetValue(prior.LinkId, out link)) return null;
            bool title = !String.IsNullOrWhiteSpace(obj.Title) && !String.Equals(obj.Title, link.Title, StringComparison.Ordinal);
            bool uri = !String.IsNullOrEmpty(obj.Uri) && !String.Equals(obj.Uri, link.Url, StringComparison.Ordinal);
            if (title) return "Renamed from " + link.Title + " without a content change.";
            return uri ? "Moved without a content change." : null;
        }

        #endregion
    }
}
