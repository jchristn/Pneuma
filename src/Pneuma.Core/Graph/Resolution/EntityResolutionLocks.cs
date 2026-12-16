namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Process-wide keyed asynchronous locks that serialize find-or-create of one entity (and alias updates of one node)
    /// across concurrent ingestion jobs in this server. Locks are created on demand and dropped when no one holds or waits
    /// for them. They do not span server replicas.
    /// </summary>
    public static class EntityResolutionLocks
    {
        #region Private-Members

        private static readonly object _Sync = new object();
        private static readonly Dictionary<string, KeyedLockEntry> _Locks = new Dictionary<string, KeyedLockEntry>(StringComparer.Ordinal);

        #endregion

        #region Public-Methods

        /// <summary>The lock key of a node's find-or-create: tenant, subject, node type, and normalized canonical name.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="nodeType">Node type.</param>
        /// <param name="normalizedName">Normalized canonical name.</param>
        /// <returns>The key.</returns>
        public static string EntityKey(string tenantId, string subjectId, string nodeType, string normalizedName)
        {
            return "entity|" + tenantId + "|" + subjectId + "|" + (nodeType ?? String.Empty).ToLowerInvariant() + "|" + normalizedName;
        }

        /// <summary>The lock key of changes to one node's aliases.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="nodeId">Node identifier.</param>
        /// <returns>The key.</returns>
        public static string NodeKey(string tenantId, string nodeId)
        {
            return "node|" + tenantId + "|" + nodeId;
        }

        /// <summary>Wait for and take the lock with the given key. Dispose the result to release it.</summary>
        /// <param name="key">Lock key.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>A handle that releases the lock when disposed.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="key"/> is null or empty.</exception>
        public static async Task<IDisposable> AcquireAsync(string key, CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            KeyedLockEntry entry;
            lock (_Sync)
            {
                if (!_Locks.TryGetValue(key, out KeyedLockEntry? existing))
                {
                    existing = new KeyedLockEntry();
                    _Locks[key] = existing;
                }
                existing.References++;
                entry = existing;
            }

            try
            {
                await entry.Semaphore.WaitAsync(token).ConfigureAwait(false);
            }
            catch
            {
                Release(key, entry, false);
                throw;
            }
            return new KeyedLockHandle(key, entry);
        }

        /// <summary>The number of keys currently held or waited for (for tests).</summary>
        /// <returns>The count.</returns>
        public static int ActiveKeys()
        {
            lock (_Sync)
            {
                return _Locks.Count;
            }
        }

        #endregion

        #region Internal-Methods

        internal static void Release(string key, KeyedLockEntry entry, bool held)
        {
            if (held) entry.Semaphore.Release();
            lock (_Sync)
            {
                entry.References--;
                if (entry.References <= 0)
                {
                    _Locks.Remove(key);
                    entry.Semaphore.Dispose();
                }
            }
        }

        #endregion
    }
}
