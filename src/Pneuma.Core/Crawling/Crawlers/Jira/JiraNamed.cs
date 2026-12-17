namespace Pneuma.Core.Crawling.Crawlers.Jira
{
    /// <summary>Something with an id and a name: a project, status, or type.</summary>
    public class JiraNamed
    {
        #region Public-Members

        /// <summary>Id.</summary>
        public string? Id { get; set; } = null;

        /// <summary>Key, for a project.</summary>
        public string? Key { get; set; } = null;

        /// <summary>Name.</summary>
        public string? Name { get; set; } = null;

        #endregion
    }
}
