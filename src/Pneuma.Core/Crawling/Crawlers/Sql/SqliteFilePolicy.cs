namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Microsoft.Data.Sqlite;

    /// <summary>Which SQLite files a SQL crawl plan may read: those under the roots the administrator allows, as for local folder plans.</summary>
    public class SqliteFilePolicy
    {
        #region Private-Members

        private readonly LocalFolderCrawler _Roots;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="allowedRoots">The allowed folders (Crawling.AllowedLocalRoots).</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="allowedRoots"/> is null.</exception>
        public SqliteFilePolicy(IEnumerable<string> allowedRoots)
        {
            _Roots = new LocalFolderCrawler(allowedRoots, 0);
        }

        #endregion

        #region Public-Methods

        /// <summary>Why the connection string's file may not be read, or null when it may.</summary>
        /// <param name="builder">The parsed connection string.</param>
        /// <returns>The problem, or null.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is null.</exception>
        public string? Problem(SqliteConnectionStringBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            if (_Roots.AllowedRoots.Count == 0) return "SQLite files are disabled on this server; an administrator allows folders in Crawling.AllowedLocalRoots.";
            string path = (builder.DataSource ?? String.Empty).Trim();
            if (path.Length == 0) return "The connection string has no Data Source.";
            if (builder.Mode == SqliteOpenMode.Memory || path.StartsWith(':') || path.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || path.StartsWith('|')) return "The Data Source must be a file path.";
            if (!Path.IsPathFullyQualified(path)) return "The Data Source must be an absolute path.";
            string full = Path.GetFullPath(path);
            string? folder = Path.GetDirectoryName(full);
            if (folder == null || !_Roots.IsAllowed(folder)) return Outside();
            if (!File.Exists(full)) return "The SQLite file does not exist on the server.";

            // A link inside an allowed root must not lead out of it.
            string? target = new FileInfo(full).ResolveLinkTarget(true)?.FullName;
            if (target != null && !_Roots.IsAllowed(Path.GetDirectoryName(target)!)) return Outside();
            return null;
        }

        #endregion

        #region Private-Methods

        private string Outside()
        {
            return "The SQLite file is not under an allowed root (" + String.Join(", ", _Roots.AllowedRoots) + ").";
        }

        #endregion
    }
}
