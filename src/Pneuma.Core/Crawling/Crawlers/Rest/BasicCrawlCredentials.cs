namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System;
    using System.Net.Http.Headers;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>HTTP Basic credentials: a user name with a password, or an email address with an API token.</summary>
    public class BasicCrawlCredentials : ICrawlCredentials
    {
        #region Private-Members

        private readonly string _Parameter;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="username">User name or email address.</param>
        /// <param name="secret">Password or API token.</param>
        public BasicCrawlCredentials(string? username, string? secret)
        {
            _Parameter = Convert.ToBase64String(Encoding.UTF8.GetBytes((username ?? String.Empty).Trim() + ":" + (secret ?? String.Empty)));
        }

        #endregion

        #region Public-Methods

        /// <inheritdoc />
        public Task<AuthenticationHeaderValue> GetAsync(CancellationToken token)
        {
            return Task.FromResult(new AuthenticationHeaderValue("Basic", _Parameter));
        }

        /// <inheritdoc />
        public bool Invalidate()
        {
            return false;
        }

        #endregion
    }
}
