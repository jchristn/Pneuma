namespace Test.Shared.Support
{
    using System;
    using System.Collections.Generic;

    /// <summary>A request received by a <see cref="StubApi"/>.</summary>
    public class StubApiRequest
    {
        #region Public-Members

        /// <summary>HTTP method, upper case.</summary>
        public string Method { get; set; } = "GET";

        /// <summary>Path without the query, as sent.</summary>
        public string Path { get; set; } = "/";

        /// <summary>Path with the query, as sent.</summary>
        public string PathAndQuery { get; set; } = "/";

        /// <summary>Decoded query parameters.</summary>
        public Dictionary<string, string> Query { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Decoded form fields, when the body is a form.</summary>
        public Dictionary<string, string> Form { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The body as text.</summary>
        public string Body { get; set; } = String.Empty;

        /// <summary>The Authorization header, or null.</summary>
        public string? Authorization { get; set; } = null;

        #endregion

        #region Public-Methods

        /// <summary>A query parameter, or a default.</summary>
        /// <param name="name">Name.</param>
        /// <param name="fallback">Value when absent.</param>
        /// <returns>The value.</returns>
        public string Param(string name, string fallback = "")
        {
            string? value;
            return Query.TryGetValue(name, out value) ? value : fallback;
        }

        #endregion
    }
}
