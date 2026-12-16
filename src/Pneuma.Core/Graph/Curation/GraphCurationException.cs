namespace Pneuma.Core.Graph.Curation
{
    using System;

    /// <summary>A graph curation request that cannot be carried out, with the HTTP status and error code it maps to.</summary>
    public class GraphCurationException : Exception
    {
        #region Public-Members

        /// <summary>HTTP status code: 400 (bad input), 404 (not found), or 409 (conflict).</summary>
        public int StatusCode { get; }

        /// <summary>Short error code, such as "ReservedTag" or "Superseded".</summary>
        public string Error { get; }

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the exception.</summary>
        /// <param name="statusCode">HTTP status code.</param>
        /// <param name="error">Short error code.</param>
        /// <param name="message">What went wrong, in words.</param>
        public GraphCurationException(int statusCode, string error, string message) : base(message)
        {
            StatusCode = statusCode;
            Error = String.IsNullOrWhiteSpace(error) ? "BadRequest" : error;
        }

        #endregion
    }
}
