namespace Test.Shared.Support
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Text.Json;
    using System.Threading.Tasks;
    using WatsonWebserver;
    using WatsonWebserver.Core;

    /// <summary>
    /// A loopback REST service whose answers come from a handler, with scripted faults in front of it. Records every
    /// request. Thread-safe: one request is handled at a time.
    /// </summary>
    public class StubApi : IDisposable
    {
        #region Public-Members

        /// <summary>Base URL, for example <c>http://127.0.0.1:50123</c>.</summary>
        public string BaseUrl { get; }

        /// <summary>Answers a request; null answers 404.</summary>
        public Func<StubApiRequest, StubPage?> Handler { get; set; } = request => null;

        #endregion

        #region Private-Members

        private static readonly JsonSerializerOptions _Json = new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
        private readonly object _Lock = new object();
        private readonly List<StubApiRequest> _Requests = new List<StubApiRequest>();
        private readonly List<KeyValuePair<string, StubPage>> _Faults = new List<KeyValuePair<string, StubPage>>();
        private readonly Webserver _Server;
        private bool _Disposed = false;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Start the service on a free loopback port.</summary>
        public StubApi()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            BaseUrl = "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture);
            _Server = new Webserver(new WebserverSettings("127.0.0.1", port, false), RouteAsync);
            _Server.Start();
        }

        #endregion

        #region Public-Methods

        /// <summary>A JSON answer.</summary>
        /// <param name="body">The object to serialize.</param>
        /// <param name="status">HTTP status.</param>
        /// <returns>The answer.</returns>
        public static StubPage Json(object body, int status = 200)
        {
            return new StubPage { Status = status, ContentType = "application/json", Body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(body, _Json)) };
        }

        /// <summary>Answer the next requests whose path contains a fragment with an error instead of the handler.</summary>
        /// <param name="pathFragment">Fragment of the path.</param>
        /// <param name="status">HTTP status.</param>
        /// <param name="times">How many requests.</param>
        /// <param name="retryAfterSeconds">Retry-After in seconds, or null to send none.</param>
        public void Fail(string pathFragment, int status, int times = 1, int? retryAfterSeconds = null)
        {
            StubPage page = Json(new { error = new { code = "stub" + status.ToString(CultureInfo.InvariantCulture), message = "Scripted failure." } }, status);
            if (retryAfterSeconds != null) page.Headers["Retry-After"] = retryAfterSeconds.Value.ToString(CultureInfo.InvariantCulture);
            lock (_Lock)
            {
                for (int i = 0; i < times; i++) _Faults.Add(new KeyValuePair<string, StubPage>(pathFragment, page));
            }
        }

        /// <summary>Requests received whose path contains a fragment.</summary>
        /// <param name="pathFragment">Fragment of the path.</param>
        /// <returns>The requests, oldest first.</returns>
        public List<StubApiRequest> Requests(string pathFragment)
        {
            lock (_Lock) { return _Requests.Where(r => r.Path.Contains(pathFragment, StringComparison.Ordinal)).ToList(); }
        }

        /// <summary>Forget the recorded requests and any scripted failures left.</summary>
        public void Reset()
        {
            lock (_Lock)
            {
                _Requests.Clear();
                _Faults.Clear();
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        #endregion

        #region Private-Methods

        private async Task RouteAsync(HttpContextBase ctx)
        {
            string raw = ctx.Request.Url.RawWithQuery ?? "/";
            int split = raw.IndexOf('?');
            StubApiRequest request = new StubApiRequest
            {
                Method = ctx.Request.Method.ToString().ToUpperInvariant(),
                PathAndQuery = raw,
                Path = split < 0 ? raw : raw.Substring(0, split),
                Query = Parse(split < 0 ? String.Empty : raw.Substring(split + 1)),
                Authorization = ctx.Request.Headers.Get("Authorization")
            };
            if (request.Method == "POST") request.Body = ctx.Request.DataAsString ?? String.Empty;
            request.Form = Parse(request.Body);

            StubPage page;
            lock (_Lock)
            {
                _Requests.Add(request);
                int fault = _Faults.FindIndex(f => request.Path.Contains(f.Key, StringComparison.Ordinal));
                if (fault >= 0)
                {
                    page = _Faults[fault].Value;
                    _Faults.RemoveAt(fault);
                }
                else
                {
                    page = Handler(request) ?? Json(new { error = new { code = "notFound", message = "No such resource." } }, 404);
                }
            }
            ctx.Response.StatusCode = page.Status;
            ctx.Response.ContentType = page.ContentType;
            foreach (KeyValuePair<string, string> header in page.Headers) ctx.Response.Headers.Add(header.Key, header.Value);
            await ctx.Response.Send(page.Body).ConfigureAwait(false);
        }

        private static Dictionary<string, string> Parse(string text)
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string pair in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int equals = pair.IndexOf('=');
                string name = equals < 0 ? pair : pair.Substring(0, equals);
                values[WebUtility.UrlDecode(name)] = equals < 0 ? String.Empty : WebUtility.UrlDecode(pair.Substring(equals + 1));
            }
            return values;
        }

        /// <summary>Dispose resources.</summary>
        /// <param name="disposing">True when called from <see cref="Dispose()"/>.</param>
        protected virtual void Dispose(bool disposing)
        {
            if (_Disposed) return;
            if (disposing)
            {
                try { _Server.Stop(); }
                catch (ObjectDisposedException) { }
                _Server.Dispose();
            }
            _Disposed = true;
        }

        #endregion
    }
}
