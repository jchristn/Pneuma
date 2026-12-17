namespace Pneuma.Core.Crawling.Crawlers.Confluence
{
    using System;
    using System.Text.RegularExpressions;
    using Pneuma.Core.Crawling.Crawlers.Rest;

    /// <summary>
    /// Turns Confluence storage format into HTML that any parser reads: code and link text move out of CDATA sections,
    /// which HTML parsers drop, and macro settings go.
    /// </summary>
    internal static class ConfluenceStorageFormat
    {
        #region Private-Members

        private static readonly TimeSpan _Timeout = TimeSpan.FromSeconds(5);
        private static readonly Regex _Code = new Regex(@"<ac:plain-text-body>\s*<!\[CDATA\[(.*?)\]\]>\s*</ac:plain-text-body>", RegexOptions.Singleline | RegexOptions.Compiled, _Timeout);
        private static readonly Regex _Data = new Regex(@"<!\[CDATA\[(.*?)\]\]>", RegexOptions.Singleline | RegexOptions.Compiled, _Timeout);
        private static readonly Regex _Setting = new Regex(@"<ac:parameter\b[^>]*?(?:/>|>.*?</ac:parameter>)", RegexOptions.Singleline | RegexOptions.Compiled, _Timeout);
        private static readonly Regex _BareLink = new Regex(@"<ac:link\b[^>]*>\s*<ri:page\b[^>]*?ri:content-title=""([^""]*)""[^>]*?(?:/>|>\s*</ri:page>)\s*</ac:link>", RegexOptions.Singleline | RegexOptions.Compiled, _Timeout);
        private static readonly Regex _Tag = new Regex(@"</?(?:ac|ri|at):[^>]*>", RegexOptions.Singleline | RegexOptions.Compiled, _Timeout);

        #endregion

        #region Public-Methods

        /// <summary>Convert storage format to HTML.</summary>
        /// <param name="storage">The storage format, or null.</param>
        /// <returns>The HTML.</returns>
        internal static string ToHtml(string? storage)
        {
            if (String.IsNullOrEmpty(storage)) return String.Empty;
            string html = _Code.Replace(storage, m => "<pre>" + CrawlHtml.Escape(m.Groups[1].Value) + "</pre>");
            html = _Data.Replace(html, m => CrawlHtml.Escape(m.Groups[1].Value));
            html = _Setting.Replace(html, String.Empty);
            html = _BareLink.Replace(html, "$1");
            return _Tag.Replace(html, String.Empty);
        }

        #endregion
    }
}
