namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Text.RegularExpressions;

    /// <summary>Turns a row into text with a template in which <c>{{column}}</c> stands for a column's value.</summary>
    internal static class SqlTemplate
    {
        #region Private-Members

        private static readonly Regex _Field = new Regex(@"\{\{\s*([^{}]+?)\s*\}\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        #endregion

        #region Public-Methods

        /// <summary>The columns a template uses.</summary>
        /// <param name="template">The template, or null.</param>
        /// <returns>The column names.</returns>
        internal static List<string> Fields(string? template)
        {
            return _Field.Matches(template ?? String.Empty).Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Fill in a template. Values are inserted as they are and are never treated as template text.</summary>
        /// <param name="template">The template; blank lists every column that has a value.</param>
        /// <param name="row">The row.</param>
        /// <returns>The text.</returns>
        internal static string Render(string? template, SqlRow row)
        {
            if (!String.IsNullOrWhiteSpace(template)) return _Field.Replace(template, m => SqlValue.Text(row.Value(m.Groups[1].Value)));
            StringBuilder text = new StringBuilder();
            foreach (string column in row.Columns)
            {
                string? value = row.Text(column);
                if (value != null) text.Append(column).Append(": ").Append(value).Append('\n');
            }
            return text.ToString();
        }

        #endregion
    }
}
