namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System;
    using System.Net;
    using System.Net.Http;
    using System.Threading.Tasks;
    using Pneuma.Core.Integrations.Implementations;

    /// <summary>Connectivity test layers shared by the REST crawlers.</summary>
    internal static class RestConnectivity
    {
        #region Public-Methods

        /// <summary>Run one layer and record how it went.</summary>
        /// <param name="result">The result to add to.</param>
        /// <param name="name">Layer name.</param>
        /// <param name="success">Message on success.</param>
        /// <param name="advice">What to check on failure.</param>
        /// <param name="action">The check.</param>
        /// <returns>True when it passed.</returns>
        internal static async Task<bool> StepAsync(ConnectivityResult result, string name, string success, string advice, Func<Task> action)
        {
            try
            {
                await action().ConfigureAwait(false);
                return result.Add(name, true, success);
            }
            catch (Exception e) when (IsExpected(e))
            {
                return result.Add(name, false, e.Message + " " + advice);
            }
        }

        /// <summary>
        /// Make the first signed-in call and record two layers: "api" (the service answered) and "auth" (it accepted the
        /// credentials).
        /// </summary>
        /// <param name="result">The result to add to.</param>
        /// <param name="service">The service's name.</param>
        /// <param name="advice">What to check when the credentials are refused.</param>
        /// <param name="call">The call.</param>
        /// <returns>True when both passed.</returns>
        internal static async Task<bool> SignInAsync(ConnectivityResult result, string service, string advice, Func<Task> call)
        {
            try
            {
                await call().ConfigureAwait(false);
                result.Add("api", true, service + " answered.");
                return result.Add("auth", true, "Signed in.");
            }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.BadRequest || e.StatusCode == HttpStatusCode.Unauthorized || e.StatusCode == HttpStatusCode.Forbidden)
            {
                result.Add("api", true, service + " answered.");
                return result.Add("auth", false, e.Message + " " + advice);
            }
            catch (Exception e) when (IsExpected(e))
            {
                return result.Add("api", false, e.Message + " Check the base URL, and that this server can reach it.");
            }
        }

        #endregion

        #region Private-Methods

        private static bool IsExpected(Exception e)
        {
            return e is HttpRequestException || e is FetchBlockedException || e is InvalidOperationException || e is ArgumentException || e is TaskCanceledException { InnerException: TimeoutException };
        }

        #endregion
    }
}
