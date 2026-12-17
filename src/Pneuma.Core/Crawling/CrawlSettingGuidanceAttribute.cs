namespace Pneuma.Core.Crawling
{
    using System;

    /// <summary>
    /// Longer guidance for a crawler setting, beyond the help of its <see cref="CrawlSettingAttribute"/>. A setting may have
    /// several, each for one value of another setting (a query's conventions per kind of database).
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
    public sealed class CrawlSettingGuidanceAttribute : Attribute
    {
        #region Public-Members

        /// <summary>Heading.</summary>
        public string Title { get; }

        /// <summary>The points, in order. Text between backticks is code and may span lines.</summary>
        public string[] Lines { get; }

        /// <summary>The setting (camelCase) that decides whether this guidance applies, or null when it always applies.</summary>
        public string? DependsOn { get; set; } = null;

        /// <summary>The value of <see cref="DependsOn"/> with which this guidance applies.</summary>
        public string? DependsOnValue { get; set; } = null;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the attribute.</summary>
        /// <param name="title">Heading.</param>
        /// <param name="lines">The points, in order.</param>
        public CrawlSettingGuidanceAttribute(string title, params string[] lines)
        {
            Title = title ?? String.Empty;
            Lines = lines ?? Array.Empty<string>();
        }

        #endregion
    }
}
