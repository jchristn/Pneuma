namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using System.Threading;

    /// <summary>Releases a keyed lock taken through <see cref="EntityResolutionLocks.AcquireAsync"/> when disposed (once).</summary>
    internal class KeyedLockHandle : IDisposable
    {
        private readonly string _Key;
        private readonly KeyedLockEntry _Entry;
        private int _Disposed = 0;

        internal KeyedLockHandle(string key, KeyedLockEntry entry)
        {
            _Key = key;
            _Entry = entry;
        }

        /// <summary>Release the lock.</summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>Release the lock.</summary>
        /// <param name="disposing">True when called from <see cref="Dispose()"/>.</param>
        protected virtual void Dispose(bool disposing)
        {
            if (Interlocked.Exchange(ref _Disposed, 1) == 1) return;
            if (disposing) EntityResolutionLocks.Release(_Key, _Entry, true);
        }
    }
}
