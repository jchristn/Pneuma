namespace Pneuma.Core.Crawling.Sql
{
    /// <summary>A column stored as a property of the mapped node.</summary>
    public class SqlPropertyMapping
    {
        #region Public-Members

        /// <summary>The result column.</summary>
        public string Column { get; set; } = string.Empty;

        /// <summary>The property's name; null or empty uses the column name.</summary>
        public string? Name { get; set; } = null;

        #endregion
    }
}
