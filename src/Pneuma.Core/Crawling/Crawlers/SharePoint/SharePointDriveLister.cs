namespace Pneuma.Core.Crawling.Crawlers.SharePoint
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Turns one document library's delta into crawled objects. Folder scoping happens here, because delta queries only work
    /// on a library's root, and so does noticing files whose path changed because a folder above them was renamed or moved.
    /// </summary>
    public class SharePointDriveLister
    {
        #region Public-Members

        /// <summary>Item reads in flight for one library.</summary>
        public const int MaxConcurrentReads = 4;

        #endregion

        #region Private-Members

        private readonly SharePointGraphClient _Graph;
        private readonly SharePointDrive _Drive;
        private readonly string _FolderPrefix;
        private readonly HashSet<string> _Tracked;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="graph">Graph client.</param>
        /// <param name="drive">The library.</param>
        /// <param name="folderPath">Only files under this folder; null or empty for all.</param>
        /// <param name="tracked">Keys the plan tracks.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
        public SharePointDriveLister(SharePointGraphClient graph, SharePointDrive drive, string? folderPath, HashSet<string> tracked)
        {
            _Graph = graph ?? throw new ArgumentNullException(nameof(graph));
            _Drive = drive ?? throw new ArgumentNullException(nameof(drive));
            _Tracked = tracked ?? throw new ArgumentNullException(nameof(tracked));
            string folder = (folderPath ?? String.Empty).Replace('\\', '/').Trim().Trim('/');
            _FolderPrefix = folder.Length == 0 ? String.Empty : folder + "/";
        }

        #endregion

        #region Public-Methods

        /// <summary>The key of an item: the drive and item ids, which survive renames and moves.</summary>
        /// <param name="driveId">Drive id.</param>
        /// <param name="itemId">Item id.</param>
        /// <returns>The key.</returns>
        public static string KeyFor(string driveId, string itemId)
        {
            return driveId + "/" + itemId;
        }

        /// <summary>List the library into a listing, and save where the next run starts in the listing's state.</summary>
        /// <param name="state">The plan's state from the last successful run.</param>
        /// <param name="listing">The listing to add to.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>True when the library was enumerated from the beginning.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public async Task<bool> ListAsync(IReadOnlyDictionary<string, string> state, CrawlListing listing, CancellationToken token)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (listing == null) throw new ArgumentNullException(nameof(listing));
            string deltaName = "delta." + _Drive.Id;
            string folderPrefix = "folder." + _Drive.Id + "/";
            string? deltaLink;
            state.TryGetValue(deltaName, out deltaLink);

            SharePointDelta delta = await _Graph.GetDeltaAsync(_Drive.Id, deltaLink, token).ConfigureAwait(false);
            SharePointFolderTree tree = delta.IsFull ? new SharePointFolderTree() : SharePointFolderTree.FromState(state, folderPrefix);
            foreach (GraphItem item in delta.Items.Values.Where(i => i.Folder != null || i.Root != null || i.Deleted != null)) tree.Apply(item);

            List<GraphItem> files = new List<GraphItem>();
            foreach (GraphItem item in delta.Items.Values)
            {
                if (item.Deleted != null) Remove(item.Id, listing);
                else if (item.File != null && item.Package == null) files.Add(item);
            }
            if (!delta.IsFull)
            {
                foreach (string folderId in tree.Relocated())
                {
                    List<GraphItem> children = await _Graph.GetFilesAsync(_Drive.Id, folderId, token).ConfigureAwait(false);
                    foreach (GraphItem child in children.Where(c => !delta.Items.ContainsKey(c.Id)))
                    {
                        if (child.ParentReference == null) child.ParentReference = new GraphParent { Id = folderId };
                        files.Add(child);
                    }
                }
            }

            ConcurrentDictionary<string, GraphItem> details = new ConcurrentDictionary<string, GraphItem>(StringComparer.Ordinal);
            if (delta.IsFull) await ReadFoldersAsync(files, tree, details, token).ConfigureAwait(false);

            ConcurrentBag<CrawledObject> found = new ConcurrentBag<CrawledObject>();
            ConcurrentBag<string> left = new ConcurrentBag<string>();
            ParallelOptions options = new ParallelOptions { MaxDegreeOfParallelism = MaxConcurrentReads, CancellationToken = token };
            await Parallel.ForEachAsync(files, options, async (GraphItem file, CancellationToken ct) =>
            {
                string? folder = tree.PathOf(file.ParentReference?.Id);
                if (folder != null && !InScope(folder, file.Name))
                {
                    left.Add(file.Id);
                    return;
                }

                // SharePoint's delta leaves out the cTag, the only token that tells a content change from a rename, so the
                // item is read for it. Items outside the scope were dropped above and cost nothing.
                GraphItem? full;
                if (!details.TryGetValue(file.Id, out full)) full = file;
                if (String.IsNullOrEmpty(full.CTag) || folder == null)
                {
                    GraphItem? read = await _Graph.GetItemAsync(_Drive.Id, file.Id, ct).ConfigureAwait(false);
                    if (read == null) return;
                    full = read;
                    if (folder == null) folder = PathFromReference(read.ParentReference);
                    if (folder == null || !InScope(folder, full.Name ?? file.Name))
                    {
                        left.Add(file.Id);
                        return;
                    }
                }
                found.Add(ToObject(full, folder));
            }).ConfigureAwait(false);

            listing.Objects.AddRange(found.OrderBy(o => o.FilterPath, StringComparer.Ordinal));
            foreach (string id in left) Remove(id, listing);
            if (delta.IsFull)
            {
                HashSet<string> present = new HashSet<string>(found.Select(o => o.Key), StringComparer.Ordinal);
                foreach (string key in _Tracked.Where(k => k.StartsWith(_Drive.Id + "/", StringComparison.Ordinal) && !present.Contains(k))) listing.RemovedKeys.Add(key);
            }

            listing.State[deltaName] = delta.DeltaLink;
            tree.Save(listing.State, folderPrefix);
            return delta.IsFull;
        }

        #endregion

        #region Private-Methods

        private async Task ReadFoldersAsync(List<GraphItem> files, SharePointFolderTree tree, ConcurrentDictionary<string, GraphItem> details, CancellationToken token)
        {
            // Listing a folder gives the cTag of all its files at once, so a full run does not read every file on its own.
            List<string> folders = files.Where(f => String.IsNullOrEmpty(f.CTag) && !String.IsNullOrEmpty(f.ParentReference?.Id))
                .GroupBy(f => f.ParentReference!.Id!, StringComparer.Ordinal)
                .Where(g => g.Count() > 1)
                .Where(g => { string? path = tree.PathOf(g.Key); return path != null && g.Any(f => InScope(path, f.Name)); })
                .Select(g => g.Key).ToList();
            ParallelOptions options = new ParallelOptions { MaxDegreeOfParallelism = MaxConcurrentReads, CancellationToken = token };
            await Parallel.ForEachAsync(folders, options, async (string folderId, CancellationToken ct) =>
            {
                foreach (GraphItem child in await _Graph.GetFilesAsync(_Drive.Id, folderId, ct).ConfigureAwait(false)) details[child.Id] = child;
            }).ConfigureAwait(false);
        }

        private void Remove(string itemId, CrawlListing listing)
        {
            string key = KeyFor(_Drive.Id, itemId);
            if (_Tracked.Contains(key)) listing.RemovedKeys.Add(key);
        }

        private bool InScope(string folder, string? name)
        {
            string path = Combine(folder, name);
            // SharePoint paths are not case-sensitive.
            return path.StartsWith(_FolderPrefix, StringComparison.OrdinalIgnoreCase) && !BlobCrawlerBase.IsSkippedName(path);
        }

        private CrawledObject ToObject(GraphItem item, string folder)
        {
            string name = item.Name ?? item.Id;
            return new CrawledObject
            {
                Key = KeyFor(_Drive.Id, item.Id),
                FilterPath = _Drive.SiteName + "/" + _Drive.Name + "/" + Combine(folder, name),
                Uri = item.WebUrl,
                Title = name,
                ContentType = item.File?.MimeType ?? CrawlContentTypes.FromName(name),
                SizeBytes = Math.Max(0L, item.Size),
                VersionToken = String.IsNullOrEmpty(item.CTag) ? null : "ctag:" + item.CTag,
                ModifiedUtc = item.LastModifiedDateTime?.ToUniversalTime()
            };
        }

        private static string? PathFromReference(GraphParent? parent)
        {
            // "/drives/{id}/root:/Policies/Current"
            if (parent?.Path == null) return null;
            int root = parent.Path.IndexOf("root:", StringComparison.Ordinal);
            return root < 0 ? null : Uri.UnescapeDataString(parent.Path.Substring(root + 5)).Trim('/');
        }

        private static string Combine(string folder, string? name)
        {
            return folder.Length == 0 ? name ?? String.Empty : folder + "/" + name;
        }

        #endregion
    }
}
