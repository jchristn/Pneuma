namespace Pneuma.Sdk.Responses
{
    using System.Collections.Generic;

    /// <summary>Longer guidance for a crawler setting.</summary>
    public class CrawlSettingGuidance
    {
        /// <summary>Heading.</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>The points, in order. Text between backticks is code and may span lines.</summary>
        public List<string> Lines { get; set; } = new List<string>();

        /// <summary>The field (by name) that decides whether this guidance applies, or null when it always applies.</summary>
        public string? DependsOn { get; set; } = null;

        /// <summary>The value of <see cref="DependsOn"/> with which this guidance applies.</summary>
        public string? DependsOnValue { get; set; } = null;
    }
}
