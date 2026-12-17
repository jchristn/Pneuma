namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Collections.Generic;
    using System.Security.Cryptography;
    using System.Text;

    /// <summary>One row of a query result.</summary>
    internal class SqlRow
    {
        #region Public-Members

        /// <summary>Column names, in order.</summary>
        internal List<string> Columns { get; } = new List<string>();

        #endregion

        #region Private-Members

        private readonly Dictionary<string, object?> _Values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

        #endregion

        #region Public-Methods

        /// <summary>Add a column.</summary>
        /// <param name="column">Column name.</param>
        /// <param name="value">Its value; DBNull becomes null.</param>
        internal void Add(string column, object? value)
        {
            Columns.Add(column);
            _Values[column] = value is DBNull ? null : value;
        }

        /// <summary>A column's value, or null.</summary>
        /// <param name="column">Column name, in any case.</param>
        /// <returns>The value; null when it is null or there is no such column.</returns>
        internal object? Value(string? column)
        {
            if (String.IsNullOrWhiteSpace(column)) return null;
            return _Values.TryGetValue(column.Trim(), out object? value) ? value : null;
        }

        /// <summary>A column's value as trimmed text, or null when it is null or blank.</summary>
        /// <param name="column">Column name, in any case.</param>
        /// <returns>The text, or null.</returns>
        internal string? Text(string? column)
        {
            string text = SqlValue.Text(Value(column)).Trim();
            return text.Length == 0 ? null : text;
        }

        /// <summary>A hash of every column and value, for a query without a version column.</summary>
        /// <returns>A short hexadecimal hash.</returns>
        internal string Hash()
        {
            using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                foreach (string column in Columns)
                {
                    object? value = _Values[column];
                    Append(hash, Encoding.UTF8.GetBytes(column));
                    Append(hash, value as byte[] ?? (value == null ? null : Encoding.UTF8.GetBytes(SqlValue.Text(value))));
                }
                return Convert.ToHexString(hash.GetHashAndReset(), 0, 16).ToLowerInvariant();
            }
        }

        #endregion

        #region Private-Methods

        private static void Append(IncrementalHash hash, byte[]? bytes)
        {
            hash.AppendData(BitConverter.GetBytes(bytes == null ? -1 : bytes.Length));
            if (bytes != null) hash.AppendData(bytes);
        }

        #endregion
    }
}
