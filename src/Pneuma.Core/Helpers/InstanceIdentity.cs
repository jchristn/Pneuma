namespace Pneuma.Core.Helpers
{
    using System;
    using System.Security.Cryptography;

    /// <summary>
    /// The identity of this server process among several replicas: the host name plus a random suffix chosen at start.
    /// Used as the holder of database leases.
    /// </summary>
    public static class InstanceIdentity
    {
        #region Public-Members

        /// <summary>This process's instance identifier, such as "pneuma-server-7d9f:3fa94c1b".</summary>
        public static string Id
        {
            get { return _Id; }
        }

        #endregion

        #region Private-Members

        private static readonly string _Id = BuildId();

        #endregion

        #region Private-Methods

        private static string BuildId()
        {
            string host = Environment.MachineName;
            if (String.IsNullOrWhiteSpace(host)) host = "pneuma";
            if (host.Length > 200) host = host.Substring(0, 200);
            return host + ":" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
        }

        #endregion
    }
}
