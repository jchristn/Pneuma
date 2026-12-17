namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;

    /// <summary>A column of a query result.</summary>
    internal class SqlColumn
    {
        /// <summary>The name, as the database spells it.</summary>
        internal string Name { get; set; } = String.Empty;

        /// <summary>The .NET type its values arrive as.</summary>
        internal Type Type { get; set; } = typeof(string);

        /// <summary>The database's name for the type.</summary>
        internal string DatabaseType { get; set; } = String.Empty;
    }
}
