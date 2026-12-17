namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System.Net.Http.Headers;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>Supplies the Authorization header for a REST API.</summary>
    public interface ICrawlCredentials
    {
        /// <summary>The header to send, obtaining or refreshing a token when one is needed.</summary>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The header value.</returns>
        Task<AuthenticationHeaderValue> GetAsync(CancellationToken token);

        /// <summary>Forget a header the service refused.</summary>
        /// <returns>True when a fresh one can be obtained, so the request is worth repeating once.</returns>
        bool Invalidate();
    }
}
