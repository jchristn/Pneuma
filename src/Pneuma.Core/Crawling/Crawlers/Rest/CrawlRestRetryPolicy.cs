namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System;

    /// <summary>How a <see cref="CrawlRestClient"/> retries a throttled or briefly unavailable service.</summary>
    public class CrawlRestRetryPolicy
    {
        #region Public-Members

        /// <summary>Retries after the first attempt. Default 5; clamped to [0, 20].</summary>
        public int MaxRetries
        {
            get { return _MaxRetries; }
            set { _MaxRetries = Math.Clamp(value, 0, 20); }
        }

        /// <summary>Wait before the first retry when the service names none; doubles each retry. Default 1 second.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is negative.</exception>
        public TimeSpan BaseDelay
        {
            get { return _BaseDelay; }
            set { if (value < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(BaseDelay)); _BaseDelay = value; }
        }

        /// <summary>
        /// Longest wait between attempts. A service that asks for a longer one (Retry-After) is not retried, because
        /// retrying early would only extend the throttling. Default 5 minutes.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is negative.</exception>
        public TimeSpan MaxDelay
        {
            get { return _MaxDelay; }
            set { if (value < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(MaxDelay)); _MaxDelay = value; }
        }

        #endregion

        #region Private-Members

        private int _MaxRetries = 5;
        private TimeSpan _BaseDelay = TimeSpan.FromSeconds(1);
        private TimeSpan _MaxDelay = TimeSpan.FromMinutes(5);

        #endregion

        #region Public-Methods

        /// <summary>The wait before a retry: what the service asked for, else exponential backoff.</summary>
        /// <param name="attempt">Attempts already made beyond the first (0 for the first retry).</param>
        /// <param name="requested">The service's Retry-After, or null.</param>
        /// <returns>The wait, or null when the service asks for longer than <see cref="MaxDelay"/>.</returns>
        public TimeSpan? DelayFor(int attempt, TimeSpan? requested)
        {
            if (requested != null) return requested.Value > MaxDelay ? null : requested.Value;
            double ms = BaseDelay.TotalMilliseconds * Math.Pow(2, Math.Clamp(attempt, 0, 20));
            return TimeSpan.FromMilliseconds(Math.Min(ms, MaxDelay.TotalMilliseconds));
        }

        #endregion
    }
}
