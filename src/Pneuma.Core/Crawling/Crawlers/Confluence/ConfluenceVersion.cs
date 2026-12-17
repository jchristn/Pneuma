namespace Pneuma.Core.Crawling.Crawlers.Confluence
{
    /// <summary>A version of a Confluence item.</summary>
    public class ConfluenceVersion
    {
        #region Public-Members

        /// <summary>Version number.</summary>
        public int Number { get; set; } = 0;

        /// <summary>When it was saved.</summary>
        public string? CreatedAt { get; set; } = null;

        /// <summary>Account id of who saved it.</summary>
        public string? AuthorId { get; set; } = null;

        #endregion
    }
}
