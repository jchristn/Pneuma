namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Collections.Generic;

    /// <summary>Consecutive rows of a stored procedure's result, up to a size, by key.</summary>
    internal sealed class SqlRowWindow
    {
        #region Public-Members

        /// <summary>The rows.</summary>
        internal Dictionary<string, SqlRow> Rows { get; } = new Dictionary<string, SqlRow>(StringComparer.Ordinal);

        /// <summary>Roughly how many bytes of memory the rows take.</summary>
        internal long Size { get; private set; } = 0;

        /// <summary>When the result was read.</summary>
        internal DateTime ReadUtc { get; } = DateTime.UtcNow;

        #endregion

        #region Private-Members

        private readonly long _MaxSize;
        private bool _Full = false;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="maxSize">Most bytes to hold. The first row is always held.</param>
        internal SqlRowWindow(long maxSize)
        {
            _MaxSize = maxSize;
        }

        #endregion

        #region Public-Methods

        /// <summary>Add the next row, unless the window is full.</summary>
        /// <param name="key">The row's key.</param>
        /// <param name="row">The row.</param>
        internal void Add(string key, SqlRow row)
        {
            if (_Full) return;
            long size = SizeOf(row);
            if (Rows.Count > 0 && Size + size > _MaxSize)
            {
                // Later rows are left out even if they would fit, so a reader that moves forward finds them together.
                _Full = true;
                return;
            }
            Rows[key] = row;
            Size += size;
        }

        #endregion

        #region Private-Methods

        private static long SizeOf(SqlRow row)
        {
            long size = 200;
            foreach (string column in row.Columns)
            {
                object? value = row.Value(column);
                size += 100 + (value is string text ? text.Length * 2L : value is byte[] bytes ? bytes.Length : 0);
            }
            return size;
        }

        #endregion
    }
}
