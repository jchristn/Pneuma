namespace Pneuma.Core.Crawling.Crawlers.Confluence
{
    /// <summary>The body of a Confluence page.</summary>
    public class ConfluenceBody
    {
        #region Public-Members

        /// <summary>The body in storage format (XHTML with Confluence elements).</summary>
        public ConfluenceStorage? Storage { get; set; } = null;

        #endregion
    }
}
