namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System;
    using System.Collections.Generic;
    using System.Net.Http;
    using System.Net.Http.Headers;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// A bearer token from an OAuth 2.0 client credentials grant, obtained when first needed, reused until shortly before it
    /// expires, and obtained again when the service refuses it.
    /// </summary>
    public class OAuthCrawlCredentials : ICrawlCredentials
    {
        #region Private-Members

        private readonly CrawlRestClient _Rest;
        private readonly string _TokenUrl;
        private readonly Func<Dictionary<string, string>> _Form;
        private readonly CrawlTokenCache _Cache;
        private readonly string _CacheKey;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="rest">REST client.</param>
        /// <param name="tokenUrl">Token endpoint.</param>
        /// <param name="form">Builds the token request's fields; called for each request, so a signed assertion is always fresh.</param>
        /// <param name="cache">Token cache.</param>
        /// <param name="cacheKey">Key from <see cref="CrawlTokenCache.KeyFor"/> covering every credential.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public OAuthCrawlCredentials(CrawlRestClient rest, string tokenUrl, Func<Dictionary<string, string>> form, CrawlTokenCache cache, string cacheKey)
        {
            _Rest = rest ?? throw new ArgumentNullException(nameof(rest));
            _TokenUrl = tokenUrl ?? throw new ArgumentNullException(nameof(tokenUrl));
            _Form = form ?? throw new ArgumentNullException(nameof(form));
            _Cache = cache ?? throw new ArgumentNullException(nameof(cache));
            _CacheKey = cacheKey ?? throw new ArgumentNullException(nameof(cacheKey));
        }

        #endregion

        #region Public-Methods

        /// <inheritdoc />
        /// <exception cref="CrawlRestException">Thrown when the token endpoint refuses the credentials.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the token endpoint answers without a token.</exception>
        public async Task<AuthenticationHeaderValue> GetAsync(CancellationToken token)
        {
            string? cached = _Cache.Get(_CacheKey);
            if (cached != null) return new AuthenticationHeaderValue("Bearer", cached);

            OAuthTokenResponse answer = await _Rest.SendJsonAsync<OAuthTokenResponse>(
                new CrawlRestRequest { Method = HttpMethod.Post, Url = _TokenUrl, Form = _Form() }, token).ConfigureAwait(false);
            if (String.IsNullOrEmpty(answer.AccessToken)) throw new InvalidOperationException("The token endpoint answered without an access token.");
            _Cache.Set(_CacheKey, answer.AccessToken!, answer.ExpiresIn);
            return new AuthenticationHeaderValue("Bearer", answer.AccessToken);
        }

        /// <inheritdoc />
        public bool Invalidate()
        {
            _Cache.Remove(_CacheKey);
            return true;
        }

        #endregion
    }
}
