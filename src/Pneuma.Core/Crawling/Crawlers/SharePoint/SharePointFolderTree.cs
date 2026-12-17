namespace Pneuma.Core.Crawling.Crawlers.SharePoint
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    /// <summary>
    /// The folders of one document library. Delta queries name an item's parent by id and never give a path, and renaming a
    /// folder does not report the files under it, so the tree is kept between runs to work out paths and what a rename touches.
    /// </summary>
    public class SharePointFolderTree
    {
        #region Private-Members

        private const int _MaxDepth = 512;
        private readonly Dictionary<string, SharePointFolder> _Folders = new Dictionary<string, SharePointFolder>(StringComparer.Ordinal);
        private readonly HashSet<string> _Moved = new HashSet<string>(StringComparer.Ordinal);

        #endregion

        #region Public-Methods

        /// <summary>Read the tree out of a plan's state.</summary>
        /// <param name="state">The state.</param>
        /// <param name="prefix">State name prefix of the library's folders.</param>
        /// <returns>The tree.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public static SharePointFolderTree FromState(IReadOnlyDictionary<string, string> state, string prefix)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (prefix == null) throw new ArgumentNullException(nameof(prefix));
            SharePointFolderTree tree = new SharePointFolderTree();
            foreach (KeyValuePair<string, string> pair in state.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal)))
            {
                // "parentId/name": an item id never contains a slash, and neither does a folder name.
                int split = pair.Value.IndexOf('/');
                if (split < 0) continue;
                tree._Folders[pair.Key.Substring(prefix.Length)] = new SharePointFolder { ParentId = pair.Value.Substring(0, split), Name = pair.Value.Substring(split + 1) };
            }
            return tree;
        }

        /// <summary>Write the tree into a plan's state.</summary>
        /// <param name="state">The state to add to.</param>
        /// <param name="prefix">State name prefix of the library's folders.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="state"/> is null.</exception>
        public void Save(Dictionary<string, string> state, string prefix)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            foreach (KeyValuePair<string, SharePointFolder> pair in _Folders) state[prefix + pair.Key] = pair.Value.ParentId + "/" + pair.Value.Name;
        }

        /// <summary>Apply a reported folder: new, renamed, moved, or deleted.</summary>
        /// <param name="item">The folder's item.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="item"/> is null.</exception>
        public void Apply(GraphItem item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            if (item.Deleted != null)
            {
                _Folders.Remove(item.Id);
                return;
            }
            SharePointFolder folder = item.Root != null
                ? new SharePointFolder()
                : new SharePointFolder { ParentId = item.ParentReference?.Id ?? String.Empty, Name = item.Name ?? String.Empty };
            SharePointFolder? known;
            if (_Folders.TryGetValue(item.Id, out known) && (known.ParentId != folder.ParentId || known.Name != folder.Name)) _Moved.Add(item.Id);
            _Folders[item.Id] = folder;
        }

        /// <summary>A folder's path from the library root, "" for the root itself, or null when the folder is not known.</summary>
        /// <param name="folderId">The folder's item id.</param>
        /// <returns>The path without leading or trailing slashes, or null.</returns>
        public string? PathOf(string? folderId)
        {
            List<string> names = new List<string>();
            string? id = folderId;
            for (int depth = 0; depth < _MaxDepth; depth++)
            {
                SharePointFolder? folder;
                if (String.IsNullOrEmpty(id) || !_Folders.TryGetValue(id, out folder)) return null;
                if (folder.ParentId.Length == 0)
                {
                    names.Reverse();
                    return String.Join("/", names);
                }
                names.Add(folder.Name);
                id = folder.ParentId;
            }
            return null;
        }

        /// <summary>Folders that were renamed or moved since the tree was loaded, and every folder under them.</summary>
        /// <returns>Item ids.</returns>
        public HashSet<string> Relocated()
        {
            HashSet<string> result = new HashSet<string>(StringComparer.Ordinal);
            if (_Moved.Count == 0) return result;
            foreach (string id in _Folders.Keys)
            {
                string? current = id;
                for (int depth = 0; depth < _MaxDepth && !String.IsNullOrEmpty(current); depth++)
                {
                    if (_Moved.Contains(current))
                    {
                        result.Add(id);
                        break;
                    }
                    SharePointFolder? folder;
                    current = _Folders.TryGetValue(current, out folder) ? folder.ParentId : null;
                }
            }
            return result;
        }

        #endregion
    }
}
