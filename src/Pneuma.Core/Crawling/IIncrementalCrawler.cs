namespace Pneuma.Core.Crawling
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// A crawler that can ask its source for changes. The framework keeps the crawler's state (a delta link, a watermark)
    /// between runs and hands it back; the crawler itself stays stateless. With no state it lists everything.
    /// </summary>
    public interface IIncrementalCrawler : ICrawler
    {
        /// <summary>List the source: everything when <paramref name="state"/> is empty, otherwise what changed since it was saved.</summary>
        /// <param name="plan">The plan with its secrets decrypted.</param>
        /// <param name="state">The state returned by the last successful run, or empty.</param>
        /// <param name="baseline">The objects the plan tracks.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The listing.</returns>
        Task<CrawlListing> ListAsync(CrawlPlan plan, IReadOnlyDictionary<string, string> state, IReadOnlyCollection<CrawlObject> baseline, CancellationToken token);
    }
}
