namespace Pneuma.Core.Crawling.Crawlers.Jira
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Net;
    using System.Runtime.CompilerServices;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling.Crawlers.Rest;

    /// <summary>The Jira Cloud calls a crawl makes, for one plan's site and credentials.</summary>
    internal class JiraClient
    {
        #region Private-Members

        private const int _PageSize = 100;

        private readonly CrawlRestClient _Rest;
        private readonly string _Site;
        private readonly BasicCrawlCredentials _Credentials;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="rest">REST client.</param>
        /// <param name="settings">Plan settings.</param>
        internal JiraClient(CrawlRestClient rest, JiraCrawlSettings settings)
        {
            _Rest = rest;
            _Site = settings.BaseUrl.Trim().TrimEnd('/');
            _Credentials = new BasicCrawlCredentials(settings.Email.Trim(), settings.ApiToken);
        }

        #endregion

        #region Public-Methods

        /// <summary>The signed-in account.</summary>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The account.</returns>
        internal Task<JiraUser> GetMyselfAsync(CancellationToken token)
        {
            return _Rest.GetAsync<JiraUser>(_Site + "/rest/api/3/myself", _Credentials, token);
        }

        /// <summary>Find a project by key.</summary>
        /// <param name="key">Project key.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The project.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the account cannot see such a project.</exception>
        internal async Task<JiraNamed> GetProjectAsync(string key, CancellationToken token)
        {
            try
            {
                return await _Rest.GetAsync<JiraNamed>(_Site + "/rest/api/3/project/" + Uri.EscapeDataString(key), _Credentials, token).ConfigureAwait(false);
            }
            catch (CrawlRestException e) when (e.StatusCode == HttpStatusCode.NotFound || e.StatusCode == HttpStatusCode.Forbidden)
            {
                throw new InvalidOperationException("Project '" + key + "' does not exist, or this account cannot read it.", e);
            }
        }

        /// <summary>Find issues.</summary>
        /// <param name="jql">The query.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The issues, with their summary and last change.</returns>
        internal async IAsyncEnumerable<JiraIssue> SearchAsync(string jql, [EnumeratorCancellation] CancellationToken token)
        {
            string first = _Site + "/rest/api/3/search/jql?fields=summary,updated&maxResults=" + _PageSize.ToString(CultureInfo.InvariantCulture) + "&jql=" + Uri.EscapeDataString(jql);
            await foreach (JiraSearchPage page in _Rest.GetPagesAsync<JiraSearchPage>(first, p => String.IsNullOrEmpty(p.NextPageToken) ? null : first + "&nextPageToken=" + Uri.EscapeDataString(p.NextPageToken), _Credentials, token).ConfigureAwait(false))
            {
                foreach (JiraIssue issue in page.Issues) yield return issue;
            }
        }

        /// <summary>Read an issue.</summary>
        /// <param name="id">Issue id.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The issue, with HTML text.</returns>
        internal Task<JiraIssue> GetIssueAsync(string id, CancellationToken token)
        {
            return _Rest.GetAsync<JiraIssue>(_Site + "/rest/api/3/issue/" + Uri.EscapeDataString(id) + "?expand=renderedFields&fields=summary,description,issuetype,status,priority,resolution,components,labels,project,parent,creator,reporter,assignee,updated", _Credentials, token);
        }

        /// <summary>Read every comment on an issue, oldest first.</summary>
        /// <param name="id">Issue id.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The comments, with HTML text.</returns>
        internal async Task<List<JiraComment>> GetCommentsAsync(string id, CancellationToken token)
        {
            List<JiraComment> comments = new List<JiraComment>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            int start = 0;
            while (true)
            {
                JiraCommentPage page = await _Rest.GetAsync<JiraCommentPage>(_Site + "/rest/api/3/issue/" + Uri.EscapeDataString(id) + "/comment?orderBy=created&expand=renderedBody&maxResults=" + _PageSize.ToString(CultureInfo.InvariantCulture) + "&startAt=" + start.ToString(CultureInfo.InvariantCulture), _Credentials, token).ConfigureAwait(false);
                foreach (JiraComment comment in page.Comments)
                {
                    if (seen.Add(comment.Id)) comments.Add(comment);
                }
                start += page.Comments.Count;
                // The total can change while reading, so an empty page ends it too.
                if (page.Comments.Count == 0 || start >= page.Total) return comments;
            }
        }

        /// <summary>The browser address of an issue.</summary>
        /// <param name="key">Issue key.</param>
        /// <returns>The address.</returns>
        internal string Address(string key)
        {
            return _Site + "/browse/" + Uri.EscapeDataString(key);
        }

        #endregion
    }
}
