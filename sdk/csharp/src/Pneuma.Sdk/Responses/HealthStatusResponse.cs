namespace Pneuma.Sdk.Responses
{
    using System;
    using System.Text.Json.Serialization;

    /// <summary>Liveness or readiness probe response.</summary>
    public class HealthStatusResponse
    {
        /// <summary>Status: "live", "ready", "starting", or "unavailable".</summary>
        public string Status { get; set; } = string.Empty;

        /// <summary>Why the server is not ready, when it is not.</summary>
        public string? Reason { get; set; } = null;

        /// <summary>HTTP status code the probe returned (200, or 503 when not ready). Not part of the JSON body.</summary>
        [JsonIgnore]
        public int StatusCode { get; set; } = 200;
    }
}
