namespace Test.Automated
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Net.Http;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// An in-memory HTTP handler that records each request the SDK sends and answers with a canned JSON body,
    /// so request building and response deserialization can be checked without a Pneuma server.
    /// </summary>
    public class RecordingHandler : HttpMessageHandler
    {
        /// <summary>Requests recorded, in order.</summary>
        public List<RecordedRequest> Requests { get; } = new List<RecordedRequest>();

        /// <summary>Status code to answer with.</summary>
        public HttpStatusCode ResponseStatus { get; set; } = HttpStatusCode.OK;

        /// <summary>JSON body to answer with.</summary>
        public string ResponseBody { get; set; } = "{}";

        /// <summary>The most recent request.</summary>
        public RecordedRequest Last
        {
            get
            {
                if (Requests.Count == 0) throw new InvalidOperationException("No request was recorded.");
                return Requests[Requests.Count - 1];
            }
        }

        /// <summary>Record the request and return the canned response.</summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The canned response.</returns>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = null;
            if (request.Content != null) body = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            Requests.Add(new RecordedRequest
            {
                Method = request.Method.Method,
                PathAndQuery = request.RequestUri != null ? request.RequestUri.PathAndQuery : string.Empty,
                Body = body
            });

            HttpResponseMessage response = new HttpResponseMessage(ResponseStatus);
            response.Content = new StringContent(ResponseBody, Encoding.UTF8, "application/json");
            return response;
        }
    }
}
