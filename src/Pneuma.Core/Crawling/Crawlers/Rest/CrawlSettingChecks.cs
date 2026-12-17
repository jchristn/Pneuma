namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    /// <summary>Checks of settings shared by the REST crawlers.</summary>
    internal static class CrawlSettingChecks
    {
        #region Public-Methods

        /// <summary>True for an absolute http or https URL.</summary>
        /// <param name="url">The text.</param>
        /// <returns>True when usable as a base URL.</returns>
        internal static bool IsBaseUrl(string? url)
        {
            Uri? uri;
            return Uri.TryCreate(url?.Trim(), UriKind.Absolute, out uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
        }

        /// <summary>A list setting without blanks, surrounding spaces, or repeats.</summary>
        /// <param name="values">The values.</param>
        /// <returns>The entries.</returns>
        internal static List<string> Entries(List<string> values)
        {
            return values.Where(v => !String.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>True for a key made of letters, digits, and the marks that services allow in one, safe inside a query.</summary>
        /// <param name="key">The key.</param>
        /// <returns>True when safe.</returns>
        internal static bool IsKey(string key)
        {
            return key.Length > 0 && key.Length <= 255 && key.All(c => Char.IsAsciiLetterOrDigit(c) || c == '_' || c == '-' || c == '.' || c == '~');
        }

        /// <summary>The host (and port) of a base URL, which separates the keys of one site from those of another.</summary>
        /// <param name="baseUrl">The base URL.</param>
        /// <returns>The host in lower case.</returns>
        internal static string HostOf(string baseUrl)
        {
            return new Uri(baseUrl.Trim(), UriKind.Absolute).Authority.ToLowerInvariant();
        }

        #endregion
    }
}
