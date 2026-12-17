namespace Test.Shared.Support
{
    using System;
    using System.Collections.Generic;

    /// <summary>A page, issue, or record that an application stub serves.</summary>
    public class StubRecord
    {
        #region Public-Members

        /// <summary>Id.</summary>
        public string Id { get; set; } = String.Empty;

        /// <summary>Key or number people use, when it differs from the id.</summary>
        public string Key { get; set; } = String.Empty;

        /// <summary>The space, project, or table it is in.</summary>
        public string Container { get; set; } = String.Empty;

        /// <summary>Title.</summary>
        public string Title { get; set; } = String.Empty;

        /// <summary>Body in the application's format.</summary>
        public string Body { get; set; } = String.Empty;

        /// <summary>Id of what contains it, or null.</summary>
        public string? ParentId { get; set; } = null;

        /// <summary>Type of what contains it.</summary>
        public string ParentType { get; set; } = "page";

        /// <summary>Account id of its author, or null.</summary>
        public string? AuthorId { get; set; } = null;

        /// <summary>Version number.</summary>
        public int Version { get; set; } = 1;

        /// <summary>When it last changed, in UTC.</summary>
        public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow.AddDays(-3);

        /// <summary>Comments.</summary>
        public List<string> Comments { get; set; } = new List<string>();

        #endregion
    }
}
