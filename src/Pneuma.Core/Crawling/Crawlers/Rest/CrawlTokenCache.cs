namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System;
    using System.Collections.Concurrent;
    using System.Security.Cryptography;
    using System.Text;

    /// <summary>
    /// Access tokens shared by a crawler's calls, so opening a thousand files does not sign in a thousand times. Keys are
    /// hashes of the credentials; no secret is held. Thread-safe.
    /// </summary>
    public class CrawlTokenCache
    {
        #region Private-Members

        private readonly ConcurrentDictionary<string, CachedCrawlToken> _Tokens = new ConcurrentDictionary<string, CachedCrawlToken>(StringComparer.Ordinal);

        #endregion

        #region Public-Methods

        /// <summary>A key for a set of credentials.</summary>
        /// <param name="parts">What identifies them: token URL, client id, secret, scope.</param>
        /// <returns>The key.</returns>
        public static string KeyFor(params string?[] parts)
        {
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(String.Join("\u001f", parts ?? Array.Empty<string?>()))));
        }

        /// <summary>A token that is still good, or null.</summary>
        /// <param name="key">The key.</param>
        /// <returns>The token, or null.</returns>
        public string? Get(string key)
        {
            CachedCrawlToken? cached;
            return _Tokens.TryGetValue(key, out cached) && cached.RefreshUtc > DateTime.UtcNow ? cached.AccessToken : null;
        }

        /// <summary>Keep a token. It is used for nine tenths of its life.</summary>
        /// <param name="key">The key.</param>
        /// <param name="accessToken">The token.</param>
        /// <param name="expiresInSeconds">Seconds until it expires.</param>
        public void Set(string key, string accessToken, int expiresInSeconds)
        {
            DateTime now = DateTime.UtcNow;
            foreach (System.Collections.Generic.KeyValuePair<string, CachedCrawlToken> pair in _Tokens)
            {
                if (pair.Value.RefreshUtc <= now) _Tokens.TryRemove(pair.Key, out CachedCrawlToken? _);
            }
            _Tokens[key] = new CachedCrawlToken { AccessToken = accessToken, RefreshUtc = now.AddSeconds(Math.Max(0, expiresInSeconds) * 0.9) };
        }

        /// <summary>Forget a token.</summary>
        /// <param name="key">The key.</param>
        public void Remove(string key)
        {
            _Tokens.TryRemove(key, out CachedCrawlToken? _);
        }

        #endregion
    }
}
