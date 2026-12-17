namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System;

    /// <summary>Something in an application that contains crawled objects: a space, a project, a category, or a parent page.</summary>
    internal class CrawlContainer
    {
        #region Public-Members

        /// <summary>Graph node type.</summary>
        internal string NodeType { get; }

        /// <summary>What the id identifies.</summary>
        internal string KeySpace { get; }

        /// <summary>Id in the application.</summary>
        internal string Id { get; }

        /// <summary>Name.</summary>
        internal string Name { get; }

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="nodeType">Graph node type.</param>
        /// <param name="keySpace">What the id identifies.</param>
        /// <param name="id">Id in the application.</param>
        /// <param name="name">Name; blank uses the id.</param>
        internal CrawlContainer(string nodeType, string keySpace, string id, string? name)
        {
            NodeType = nodeType;
            KeySpace = keySpace;
            Id = id;
            Name = String.IsNullOrWhiteSpace(name) ? id : name.Trim();
        }

        #endregion
    }
}
