namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;

    /// <summary>A SQL crawl plan's settings cannot be used. The message is safe to show: it never contains the connection string.</summary>
    public class SqlSettingsException : ArgumentException
    {
        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="message">What is wrong.</param>
        public SqlSettingsException(string message) : base(message)
        {
        }

        #endregion
    }
}
