namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System;
    using System.Net;
    using System.Text;

    /// <summary>Builds the HTML documents that application records become.</summary>
    internal static class CrawlHtml
    {
        #region Public-Methods

        /// <summary>A document with its title as the first heading.</summary>
        /// <param name="title">Title text.</param>
        /// <param name="body">Body HTML.</param>
        /// <returns>The document as UTF-8.</returns>
        internal static byte[] Document(string title, string body)
        {
            string escaped = Escape(title);
            return Encoding.UTF8.GetBytes("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>" + escaped + "</title></head><body><h1>" + escaped + "</h1>\n" + body + "\n</body></html>");
        }

        /// <summary>Escape text for HTML.</summary>
        /// <param name="text">The text.</param>
        /// <returns>The escaped text.</returns>
        internal static string Escape(string? text)
        {
            return WebUtility.HtmlEncode(text ?? String.Empty);
        }

        /// <summary>Add a "name: value" line; a blank value adds nothing.</summary>
        /// <param name="html">The HTML so far.</param>
        /// <param name="name">Name.</param>
        /// <param name="value">Value text.</param>
        internal static void Line(StringBuilder html, string name, string? value)
        {
            if (!String.IsNullOrWhiteSpace(value)) html.Append("<p>").Append(Escape(name)).Append(": ").Append(Escape(value.Trim()).Replace("\n", "<br>", StringComparison.Ordinal)).Append("</p>\n");
        }

        #endregion
    }
}
