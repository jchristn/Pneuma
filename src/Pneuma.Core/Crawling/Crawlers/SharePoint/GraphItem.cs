namespace Pneuma.Core.Crawling.Crawlers.SharePoint
{
    using System;
    using System.Text.Json.Serialization;

    /// <summary>A file or folder in a document library.</summary>
    public class GraphItem
    {
        #region Public-Members

        /// <summary>Item id; it survives renames and moves.</summary>
        public string Id { get; set; } = String.Empty;

        /// <summary>Name. Missing on most deleted items.</summary>
        public string? Name { get; set; } = null;

        /// <summary>Size in bytes.</summary>
        public long Size { get; set; } = 0;

        /// <summary>Changes only when the content changes. Delta queries on SharePoint leave it out.</summary>
        public string? CTag { get; set; } = null;

        /// <summary>Address in the browser.</summary>
        public string? WebUrl { get; set; } = null;

        /// <summary>When it last changed.</summary>
        public DateTime? LastModifiedDateTime { get; set; } = null;

        /// <summary>Set for a file.</summary>
        public GraphFile? File { get; set; } = null;

        /// <summary>Set for a folder.</summary>
        public GraphFacet? Folder { get; set; } = null;

        /// <summary>Set for the drive's root folder.</summary>
        public GraphFacet? Root { get; set; } = null;

        /// <summary>Set when the item was deleted.</summary>
        public GraphFacet? Deleted { get; set; } = null;

        /// <summary>Set for a package such as a OneNote notebook, which is not a file.</summary>
        public GraphFacet? Package { get; set; } = null;

        /// <summary>Where the item lives.</summary>
        public GraphParent? ParentReference { get; set; } = null;

        /// <summary>A short-lived, pre-authorized address on another host. It must be requested without credentials.</summary>
        [JsonPropertyName("@microsoft.graph.downloadUrl")]
        public string? DownloadUrl { get; set; } = null;

        #endregion
    }
}
