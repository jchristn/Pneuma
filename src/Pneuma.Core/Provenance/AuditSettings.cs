namespace Pneuma.Core.Provenance
{
    using System;

    /// <summary>Settings for sealing audit records into the tamper-evident hash chain.</summary>
    public class AuditSettings
    {
        #region Public-Members

        /// <summary>When true (the default), this instance competes for the sealer lease and seals new audit records.</summary>
        public bool SealerEnabled { get; set; } = true;

        /// <summary>Seconds between sealing passes (1 to 300, default 5).</summary>
        public int SealIntervalSeconds
        {
            get { return _SealIntervalSeconds; }
            set { _SealIntervalSeconds = Math.Clamp(value, 1, 300); }
        }

        /// <summary>Most records sealed in one pass (10 to 10000, default 500).</summary>
        public int SealBatchSize
        {
            get { return _SealBatchSize; }
            set { _SealBatchSize = Math.Clamp(value, 10, 10000); }
        }

        #endregion

        #region Private-Members

        private int _SealIntervalSeconds = 5;
        private int _SealBatchSize = 500;

        #endregion
    }
}
