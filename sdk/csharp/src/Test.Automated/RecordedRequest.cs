namespace Test.Automated
{
    using System;

    /// <summary>A request captured by <see cref="RecordingHandler"/>.</summary>
    public class RecordedRequest
    {
        /// <summary>HTTP method.</summary>
        public string Method { get; set; } = string.Empty;

        /// <summary>Path and query string (escaped).</summary>
        public string PathAndQuery { get; set; } = string.Empty;

        /// <summary>Request body, if any.</summary>
        public string? Body { get; set; } = null;
    }
}
