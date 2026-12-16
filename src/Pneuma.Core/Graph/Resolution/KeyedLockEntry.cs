namespace Pneuma.Core.Graph.Resolution
{
    using System.Threading;

    /// <summary>One keyed lock: its semaphore and how many callers hold or wait for it.</summary>
    internal class KeyedLockEntry
    {
        /// <summary>The semaphore (one holder at a time).</summary>
        internal SemaphoreSlim Semaphore { get; } = new SemaphoreSlim(1, 1);

        /// <summary>Callers holding or waiting for the lock.</summary>
        internal int References { get; set; } = 0;
    }
}
