namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System;
    using System.Linq;
    using System.Text;
    using System.Text.Json;
    using Pneuma.Core.Serialization;

    /// <summary>Reads a service's own reason out of an error answer.</summary>
    public static class CrawlRestErrorReader
    {
        #region Private-Members

        private const int _MaxMessage = 400;

        #endregion

        #region Public-Methods

        /// <summary>Read an error answer. An unrecognized body gives an empty detail.</summary>
        /// <param name="body">The answer's body.</param>
        /// <returns>The code and message, as far as they could be read.</returns>
        public static CrawlRestErrorDetail Read(byte[] body)
        {
            CrawlRestErrorDetail none = new CrawlRestErrorDetail();
            if (body == null || body.Length == 0) return none;
            string text = Encoding.UTF8.GetString(body);
            if (!text.TrimStart().StartsWith("{", StringComparison.Ordinal)) return none;

            CrawlRestErrorBody? general = TryParse<CrawlRestErrorBody>(text);
            if (general != null)
            {
                if (general.Error != null) return Trim(general.Error.Code, Join(general.Error.Message, general.Error.Detail));
                if (general.ErrorMessages != null && general.ErrorMessages.Any()) return Trim(null, String.Join(" ", general.ErrorMessages));
                if (!String.IsNullOrWhiteSpace(general.Message)) return Trim(null, general.Message);
            }
            CrawlOAuthErrorBody? oauth = TryParse<CrawlOAuthErrorBody>(text);
            return oauth == null ? none : Trim(oauth.Error, oauth.ErrorDescription);
        }

        #endregion

        #region Private-Methods

        private static T? TryParse<T>(string text) where T : class
        {
            try
            {
                return Json.Deserialize<T>(text);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string? Join(string? message, string? detail)
        {
            return String.IsNullOrWhiteSpace(detail) ? message : (message + " " + detail).Trim();
        }

        private static CrawlRestErrorDetail Trim(string? code, string? message)
        {
            string? oneLine = message == null ? null : message.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (oneLine != null && oneLine.Length > _MaxMessage) oneLine = oneLine.Substring(0, _MaxMessage) + "...";
            return new CrawlRestErrorDetail { Code = String.IsNullOrWhiteSpace(code) ? null : code, Message = String.IsNullOrWhiteSpace(oneLine) ? null : oneLine };
        }

        #endregion
    }
}
