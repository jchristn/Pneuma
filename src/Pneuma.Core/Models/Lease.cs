namespace Pneuma.Core.Models
{
    using System;

    /// <summary>
    /// A named, time-limited lease held by one server instance, so that work only one instance should do at a time
    /// (sealing the audit chain, applying schema migrations) is done by exactly one of several replicas.
    /// </summary>
    public class Lease
    {
        #region Public-Members

        /// <summary>Lease name, such as "audit-chain-sealer".</summary>
        public string Name
        {
            get { return _Name; }
            set { if (String.IsNullOrWhiteSpace(value)) throw new ArgumentNullException(nameof(Name)); _Name = value; }
        }

        /// <summary>The instance identifier of the current holder.</summary>
        public string Holder { get; set; } = String.Empty;

        /// <summary>When the lease lapses unless the holder renews it.</summary>
        public DateTime ExpiresUtc { get; set; } = DateTime.UtcNow;

        /// <summary>When the lease was last acquired or renewed.</summary>
        public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

        #endregion

        #region Private-Members

        private string _Name = "lease";

        #endregion
    }
}
