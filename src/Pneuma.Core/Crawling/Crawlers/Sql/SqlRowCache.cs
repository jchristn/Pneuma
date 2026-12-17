namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;

    /// <summary>
    /// Rows of stored procedures, held in memory for a few minutes. Rows are ingested one at a time and a procedure cannot be
    /// asked for a single row, so without this every row would run it again.
    /// </summary>
    internal sealed class SqlRowCache
    {
        #region Private-Members

        private const long _MaxWindowSize = 64L * 1024 * 1024;
        private const long _MaxTotalSize = 256L * 1024 * 1024;

        private static readonly TimeSpan _Lifetime = TimeSpan.FromMinutes(10);

        private readonly object _Lock = new object();
        private readonly Dictionary<string, SqlRowWindow> _Windows = new Dictionary<string, SqlRowWindow>(StringComparer.Ordinal);
        private readonly Timer _Sweep;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        internal SqlRowCache()
        {
            _Sweep = new Timer(_ => RemoveExpired(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        }

        #endregion

        #region Public-Methods

        /// <summary>An empty window to fill.</summary>
        /// <returns>The window.</returns>
        internal static SqlRowWindow NewWindow()
        {
            return new SqlRowWindow(_MaxWindowSize);
        }

        /// <summary>A held row, or null.</summary>
        /// <param name="source">What identifies the plan's result.</param>
        /// <param name="key">The row's key.</param>
        /// <returns>The row, or null when it is not held.</returns>
        internal SqlRow? Find(string source, string key)
        {
            lock (_Lock)
            {
                if (!_Windows.TryGetValue(source, out SqlRowWindow? window) || IsExpired(window)) return null;
                return window.Rows.TryGetValue(key, out SqlRow? row) ? row : null;
            }
        }

        /// <summary>Hold a window in place of the source's previous one, dropping the oldest windows when there is too much.</summary>
        /// <param name="source">What identifies the plan's result.</param>
        /// <param name="window">The window.</param>
        internal void Save(string source, SqlRowWindow window)
        {
            lock (_Lock)
            {
                _Windows[source] = window;
                while (_Windows.Count > 1 && _Windows.Values.Sum(w => w.Size) > _MaxTotalSize)
                    _Windows.Remove(_Windows.Where(w => w.Value != window).OrderBy(w => w.Value.ReadUtc).First().Key);
            }
        }

        #endregion

        #region Private-Methods

        private static bool IsExpired(SqlRowWindow window)
        {
            return DateTime.UtcNow - window.ReadUtc > _Lifetime;
        }

        private void RemoveExpired()
        {
            lock (_Lock)
            {
                foreach (string source in _Windows.Where(w => IsExpired(w.Value)).Select(w => w.Key).ToList()) _Windows.Remove(source);
            }
        }

        #endregion
    }
}
