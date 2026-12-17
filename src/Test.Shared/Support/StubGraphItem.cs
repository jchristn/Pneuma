namespace Test.Shared.Support
{
    /// <summary>A file or folder in a <see cref="StubSharePoint"/> library.</summary>
    public class StubGraphItem
    {
        #region Public-Members

        /// <summary>Item id.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Drive id.</summary>
        public string DriveId { get; set; } = string.Empty;

        /// <summary>Parent item id; empty for a root.</summary>
        public string ParentId { get; set; } = string.Empty;

        /// <summary>Name.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Content; null for a folder.</summary>
        public string? Content { get; set; } = null;

        /// <summary>Revision of the content.</summary>
        public int ContentVersion { get; set; } = 1;

        /// <summary>When it last changed, as a position in the change log.</summary>
        public int Sequence { get; set; } = 0;

        /// <summary>True once deleted.</summary>
        public bool Deleted { get; set; } = false;

        #endregion
    }
}
