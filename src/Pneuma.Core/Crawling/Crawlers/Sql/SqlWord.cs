namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;

    /// <summary>An unquoted word of a query.</summary>
    internal sealed class SqlWord
    {
        #region Public-Members

        /// <summary>The word in upper case.</summary>
        internal string Text { get; set; } = String.Empty;

        /// <summary>How many parentheses it is inside.</summary>
        internal int Depth { get; set; } = 0;

        /// <summary>True when it begins a statement.</summary>
        internal bool StartsStatement { get; set; } = false;

        #endregion
    }
}
