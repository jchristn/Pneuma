namespace Pneuma.Core.Provenance
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Helpers;
    using Pneuma.Core.Models;
    using Pneuma.Core.Observability;
    using SyslogLogging;

    /// <summary>
    /// Seals new audit records into the hash chain. Only the instance holding the <see cref="LeaseName"/> lease seals, so
    /// several replicas writing audit records at once still produce one unbroken chain.
    /// </summary>
    public class AuditChainSealer : IDisposable
    {
        #region Public-Members

        /// <summary>Name of the lease the sealing instance holds.</summary>
        public const string LeaseName = "audit-chain-sealer";

        #endregion

        #region Private-Members

        private const string _Header = "[AuditChainSealer] ";
        private readonly DatabaseDriverBase _Db;
        private readonly AuditSettings _Settings;
        private readonly LoggingModule _Logging;
        private readonly SemaphoreSlim _PassLock = new SemaphoreSlim(1, 1);
        private CancellationTokenSource? _Cts = null;
        private Task? _Loop = null;
        private bool _Disposed = false;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the sealer.</summary>
        /// <param name="db">Database driver.</param>
        /// <param name="settings">Audit settings.</param>
        /// <param name="logging">Logging module.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public AuditChainSealer(DatabaseDriverBase db, AuditSettings settings, LoggingModule logging)
        {
            _Db = db ?? throw new ArgumentNullException(nameof(db));
            _Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _Logging = logging ?? throw new ArgumentNullException(nameof(logging));
        }

        #endregion

        #region Public-Methods

        /// <summary>Start the background sealing loop. Does nothing when sealing is disabled or the loop is running.</summary>
        /// <param name="token">Token that stops the loop.</param>
        public void Start(CancellationToken token)
        {
            if (!_Settings.SealerEnabled || _Loop != null) return;
            _Cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            CancellationToken loopToken = _Cts.Token;
            _Loop = Task.Run(() => RunLoopAsync(loopToken), loopToken);
        }

        /// <summary>
        /// Run one sealing pass now: take or renew the lease, then seal unsealed records in order until none are left or the
        /// batch size is reached.
        /// </summary>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Number of records sealed; 0 when another instance holds the lease.</returns>
        public async Task<int> SealPassAsync(CancellationToken token = default)
        {
            await _PassLock.WaitAsync(token).ConfigureAwait(false);
            try
            {
                DateTime leaseUntil = DateTime.UtcNow.AddSeconds(Math.Max(30, _Settings.SealIntervalSeconds * 6));
                bool held = await _Db.Leases.TryAcquireAsync(LeaseName, InstanceIdentity.Id, leaseUntil, token).ConfigureAwait(false);
                PneumaMetrics.RecordLeaseAcquisition(LeaseName, held ? "acquired" : "busy");
                if (!held) return 0;

                List<AuditRecord> pending = await _Db.Audit.EnumerateUnsealedAsync(_Settings.SealBatchSize, token).ConfigureAwait(false);
                if (pending.Count == 0) return 0;

                AuditRecord? last = await _Db.Audit.ReadLastSealedAsync(token).ConfigureAwait(false);
                long sequence = last?.Sequence ?? 0;
                string previousHash = last?.Hash ?? AuditChainHasher.GenesisHash;
                int sealedCount = 0;

                foreach (AuditRecord record in pending)
                {
                    token.ThrowIfCancellationRequested();
                    record.Sequence = sequence + 1;
                    record.PreviousHash = previousHash;
                    record.SealedUtc = DateTime.UtcNow;
                    record.Hash = AuditChainHasher.Compute(record);
                    if (!await _Db.Audit.SealAsync(record, token).ConfigureAwait(false)) continue;
                    sequence = record.Sequence.Value;
                    previousHash = record.Hash;
                    sealedCount++;
                }

                PneumaMetrics.RecordAuditSealed(sealedCount);
                return sealedCount;
            }
            finally
            {
                _PassLock.Release();
            }
        }

        /// <summary>Stop the loop and release resources.</summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        #endregion

        #region Private-Methods

        /// <summary>Dispose resources.</summary>
        /// <param name="disposing">True when called from Dispose.</param>
        protected virtual void Dispose(bool disposing)
        {
            if (_Disposed) return;
            _Disposed = true;
            if (disposing)
            {
                try
                {
                    _Cts?.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
                _Cts?.Dispose();
                _PassLock.Dispose();
            }
        }

        private async Task RunLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    int sealedCount = await SealPassAsync(token).ConfigureAwait(false);
                    // A full batch means more are waiting: go again without sleeping.
                    if (sealedCount >= _Settings.SealBatchSize) continue;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception e)
                {
                    _Logging.Warn(_Header + "sealing pass failed: " + e.Message);
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(_Settings.SealIntervalSeconds), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        #endregion
    }
}
