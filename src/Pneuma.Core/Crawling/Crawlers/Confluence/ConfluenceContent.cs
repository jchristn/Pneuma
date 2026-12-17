namespace Pneuma.Core.Crawling.Crawlers.Confluence
{
    using System.Text.Json.Serialization;

    /// <summary>A Confluence page or folder.</summary>
    public class ConfluenceContent
    {
        #region Public-Members

        /// <summary>Id.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Title.</summary>
        public string? Title { get; set; } = null;

        /// <summary>Status; "current" when published.</summary>
        public string? Status { get; set; } = null;

        /// <summary>The space it is in.</summary>
        public string? SpaceId { get; set; } = null;

        /// <summary>What contains it, or null at the top of the space.</summary>
        public string? ParentId { get; set; } = null;

        /// <summary>page, folder, whiteboard, database, or embed.</summary>
        public string? ParentType { get; set; } = null;

        /// <summary>Account id of who created it.</summary>
        public string? AuthorId { get; set; } = null;

        /// <summary>Current version.</summary>
        public ConfluenceVersion? Version { get; set; } = null;

        /// <summary>Body, when asked for.</summary>
        public ConfluenceBody? Body { get; set; } = null;

        /// <summary>Links.</summary>
        [JsonPropertyName("_links")]
        public ConfluenceLinks? Links { get; set; } = null;

        #endregion
    }
}
