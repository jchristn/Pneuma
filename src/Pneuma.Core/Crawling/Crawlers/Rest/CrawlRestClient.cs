namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Net.Http;
    using System.Net.Http.Headers;
    using System.Runtime.CompilerServices;
    using System.Text;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Integrations.Implementations;
    using Pneuma.Core.Serialization;

    /// <summary>
    /// REST calls for crawlers, over <see cref="CrawlHttpClient"/>: credentials with one refresh on a 401, bounded retries
    /// of throttled (429) and briefly unavailable answers that honor Retry-After, typed JSON, and paging. Thread-safe.
    /// </summary>
    public class CrawlRestClient
    {
        #region Public-Members

        /// <summary>Retry policy.</summary>
        public CrawlRestRetryPolicy Retry { get; }

        #endregion

        #region Private-Members

        private readonly CrawlHttpClient _Http;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="http">Crawler HTTP client.</param>
        /// <param name="retry">Retry policy, or null for the defaults.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="http"/> is null.</exception>
        public CrawlRestClient(CrawlHttpClient http, CrawlRestRetryPolicy? retry = null)
        {
            _Http = http ?? throw new ArgumentNullException(nameof(http));
            Retry = retry ?? new CrawlRestRetryPolicy();
        }

        #endregion

        #region Public-Methods

        /// <summary>Send a request, retrying as the policy allows.</summary>
        /// <param name="request">The request.</param>
        /// <param name="token">Cancellation token; also ends a wait between attempts.</param>
        /// <returns>The successful response.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        /// <exception cref="CrawlRestException">Thrown when the service answers with an error, or is still throttling after the last retry.</exception>
        public async Task<CrawlHttpResponse> SendAsync(CrawlRestRequest request, CancellationToken token)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            bool refreshed = false;
            int attempt = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                CrawlHttpResponse response;
                using (HttpRequestMessage message = new HttpRequestMessage(request.Method, request.Url))
                {
                    message.Headers.TryAddWithoutValidation("Accept", request.Accept);
                    if (request.Credentials != null)
                    {
                        AuthenticationHeaderValue header = await request.Credentials.GetAsync(token).ConfigureAwait(false);
                        message.Headers.Authorization = header;
                    }
                    if (request.Form != null) message.Content = new FormUrlEncodedContent(request.Form);
                    else if (request.JsonBody != null) message.Content = new StringContent(request.JsonBody, Encoding.UTF8, "application/json");
                    response = await _Http.SendAsync(message, token).ConfigureAwait(false);
                }

                if (response.StatusCode >= 200 && response.StatusCode < 300) return response;

                if (response.StatusCode == 401 && !refreshed && request.Credentials != null && request.Credentials.Invalidate())
                {
                    refreshed = true;
                    continue;
                }

                string extra = String.Empty;
                if (TransientRetryHandler.IsTransientStatus(response.StatusCode))
                {
                    TimeSpan? wait = Retry.DelayFor(attempt, response.RetryAfter);
                    if (wait != null && attempt < Retry.MaxRetries)
                    {
                        attempt++;
                        await Task.Delay(wait.Value, token).ConfigureAwait(false);
                        continue;
                    }
                    extra = wait == null
                        ? " The service asked to wait " + Math.Ceiling(response.RetryAfter!.Value.TotalSeconds).ToString(CultureInfo.InvariantCulture) + " seconds, longer than a run waits."
                        : " Gave up after " + (attempt + 1).ToString(CultureInfo.InvariantCulture) + " attempts.";
                }
                throw Failure(request, response, extra);
            }
        }

        /// <summary>Send a request and read its JSON answer.</summary>
        /// <typeparam name="T">The answer's type.</typeparam>
        /// <param name="request">The request.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The answer.</returns>
        /// <exception cref="CrawlRestException">Thrown when the service answers with an error.</exception>
        /// <exception cref="InvalidOperationException">Thrown when a successful answer is not the expected JSON (a sign-in page, for example).</exception>
        public async Task<T> SendJsonAsync<T>(CrawlRestRequest request, CancellationToken token) where T : class
        {
            CrawlHttpResponse response = await SendAsync(request, token).ConfigureAwait(false);
            T? value = null;
            try
            {
                value = Json.Deserialize<T>(Encoding.UTF8.GetString(response.Bytes));
            }
            catch (JsonException)
            {
            }
            if (value == null) throw new InvalidOperationException(Describe(request) + " did not answer with the expected JSON. Check the base URL.");
            return value;
        }

        /// <summary>GET a URL and read its JSON answer.</summary>
        /// <typeparam name="T">The answer's type.</typeparam>
        /// <param name="url">Absolute URL.</param>
        /// <param name="credentials">Credentials, or null for none.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The answer.</returns>
        /// <exception cref="CrawlRestException">Thrown when the service answers with an error.</exception>
        public Task<T> GetAsync<T>(string url, ICrawlCredentials? credentials, CancellationToken token) where T : class
        {
            return SendJsonAsync<T>(new CrawlRestRequest { Url = url, Credentials = credentials }, token);
        }

        /// <summary>
        /// Read pages until one names no next page. A next link must stay on the first URL's host, so credentials never
        /// follow a link elsewhere, and must not repeat, so a faulty service cannot loop forever.
        /// </summary>
        /// <typeparam name="TPage">A page's type.</typeparam>
        /// <param name="firstUrl">The first page's URL.</param>
        /// <param name="next">The next page's URL (absolute or relative) from a page, or null at the end.</param>
        /// <param name="credentials">Credentials, or null for none.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The pages.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when a next link leaves the host or repeats.</exception>
        public async IAsyncEnumerable<TPage> GetPagesAsync<TPage>(string firstUrl, Func<TPage, string?> next, ICrawlCredentials? credentials, [EnumeratorCancellation] CancellationToken token) where TPage : class
        {
            if (firstUrl == null) throw new ArgumentNullException(nameof(firstUrl));
            if (next == null) throw new ArgumentNullException(nameof(next));
            HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal);
            string? url = firstUrl;
            while (url != null)
            {
                if (!visited.Add(url)) throw new InvalidOperationException("The service returned a page link that was already read.");
                TPage page = await GetAsync<TPage>(url, credentials, token).ConfigureAwait(false);
                yield return page;
                string? link = next(page);
                url = String.IsNullOrWhiteSpace(link) ? null : SameHost(firstUrl, link!);
            }
        }

        /// <summary>Resolve a link a service returned and require it to stay on the service's host.</summary>
        /// <param name="baseUrl">A URL on the service.</param>
        /// <param name="link">The link, absolute or relative.</param>
        /// <returns>The absolute link.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the link is invalid or leaves the host.</exception>
        public static string SameHost(string baseUrl, string link)
        {
            Uri root = new Uri(baseUrl, UriKind.Absolute);
            Uri? target;
            if (!Uri.TryCreate(root, link, out target)
                || !String.Equals(target.GetLeftPart(UriPartial.Authority), root.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The service returned a link to another host; it was not followed with the plan's credentials.");
            return target.AbsoluteUri;
        }

        #endregion

        #region Private-Methods

        private static string Describe(CrawlRestRequest request)
        {
            Uri? uri;
            string shown = Uri.TryCreate(request.Url, UriKind.Absolute, out uri) ? uri.GetLeftPart(UriPartial.Path) : "the URL";
            return request.Method.Method + " " + shown;
        }

        private static CrawlRestException Failure(CrawlRestRequest request, CrawlHttpResponse response, string extra)
        {
            CrawlRestErrorDetail detail = CrawlRestErrorReader.Read(response.Bytes);
            string reason = detail.Message ?? detail.Code ?? String.Empty;
            if (detail.Code != null && detail.Message != null) reason = detail.Code + ": " + detail.Message;
            return new CrawlRestException(
                Describe(request) + " returned " + response.StatusCode.ToString(CultureInfo.InvariantCulture) + (reason.Length > 0 ? " (" + reason + ")" : String.Empty) + "." + extra,
                response.StatusCode, detail.Code, response.Location);
        }

        #endregion
    }
}
