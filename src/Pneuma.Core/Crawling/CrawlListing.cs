namespace Pneuma.Core.Crawling
{
    using System.Collections.Generic;

    /// <summary>
    /// What an <see cref="IIncrementalCrawler"/> found: either everything the source holds, or only what changed since the
    /// state it was given, with the objects that are gone named explicitly.
    /// </summary>
    public class CrawlListing
    {
        #region Public-Members

        /// <summary>
        /// True when <see cref="Objects"/> is everything in scope, so a tracked object that is not listed is gone. False
        /// when only changes are listed: an unlisted object is unchanged unless <see cref="RemovedKeys"/> names it.
        /// </summary>
        public bool IsComplete { get; set; } = true;

        /// <summary>The objects listed. Never null.</summary>
        public List<CrawledObject> Objects
        {
            get { return _Objects; }
            set { _Objects = value ?? new List<CrawledObject>(); }
        }

        /// <summary>Keys of tracked objects that are no longer in the source (or left the plan's scope). Never null.</summary>
        public HashSet<string> RemovedKeys
        {
            get { return _RemovedKeys; }
            set { _RemovedKeys = value ?? new HashSet<string>(); }
        }

        /// <summary>The state the next run should start from. It is saved only when this run succeeds. Never null.</summary>
        public Dictionary<string, string> State
        {
            get { return _State; }
            set { _State = value ?? new Dictionary<string, string>(); }
        }

        #endregion

        #region Private-Members

        private List<CrawledObject> _Objects = new List<CrawledObject>();
        private HashSet<string> _RemovedKeys = new HashSet<string>(System.StringComparer.Ordinal);
        private Dictionary<string, string> _State = new Dictionary<string, string>(System.StringComparer.Ordinal);

        #endregion
    }
}
