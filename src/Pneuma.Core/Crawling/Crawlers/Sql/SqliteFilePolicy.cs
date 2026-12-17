namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Collections.Generic;
    using System.IO;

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

        /// <summary>The path in a plan's file setting, which may be a path or a file: URI.</summary>
        /// <param name="filename">The setting.</param>
        /// <returns>The path; empty when the setting is empty or is a URI with a host or options.</returns>
        public static string PathOf(string? filename)
        {
            string text = (filename ?? String.Empty).Trim();
            if (!text.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return text;
            // SQLite reads options such as mode=memory from a URI's query, so a URI may only name a local file.
            if (text.Contains('?') || text.Contains('#')) return String.Empty;
            return Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) && uri.IsFile && uri.Host.Length == 0 ? uri.LocalPath : String.Empty;
        }

        /// <summary>Why a plan's SQLite file may not be read, or null when it may.</summary>
        /// <param name="filename">The plan's file setting.</param>
        /// <returns>The problem, or null.</returns>
        public string? Problem(string? filename)
        {
            if (_Roots.AllowedRoots.Count == 0) return "SQLite files are disabled on this server; an administrator allows folders in Crawling.AllowedLocalRoots.";
            string path = PathOf(filename);
            if (!Path.IsPathFullyQualified(path)) return "The file must be an absolute path on the server, or a file: URI without options.";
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
