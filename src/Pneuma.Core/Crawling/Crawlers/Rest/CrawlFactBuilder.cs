namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using Pneuma.Core.Ingestion.Graph;

    /// <summary>
    /// Builds what an application states about one object: its node, what contains it, and who made it. These join what the
    /// model extracts from its text, and follow the subject's ontology and entity resolution like any other fact.
    /// </summary>
    internal class CrawlFactBuilder
    {
        #region Public-Members

        /// <summary>The facts.</summary>
        internal CandidateSubgraph Facts { get; } = new CandidateSubgraph();

        #endregion

        #region Private-Members

        private readonly string _PlanId;
        private readonly string _SourceKey;
        private readonly Dictionary<string, string> _Provenance;
        private readonly CandidateNode _Object;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Start with the object itself, a Work.</summary>
        /// <param name="planId">The plan.</param>
        /// <param name="sourceObject">Where it comes from (a space, project, or table).</param>
        /// <param name="sourceKey">Its crawl key.</param>
        /// <param name="keySpace">What its id identifies.</param>
        /// <param name="id">Its id.</param>
        /// <param name="name">Its name.</param>
        internal CrawlFactBuilder(string planId, string sourceObject, string sourceKey, string keySpace, string id, string name)
        {
            _PlanId = planId;
            _SourceKey = sourceKey;
            _Provenance = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { Ontology.TagCrawlPlanId, planId },
                { Ontology.TagSourceObject, sourceObject },
                { Ontology.TagSourceKey, sourceKey }
            };
            _Object = Node(Ontology.NodeWork, keySpace, id, name);
            _Object.IsPrimary = true;
            _Object.Tags = new Dictionary<string, string>(_Provenance, StringComparer.Ordinal);
        }

        #endregion

        #region Public-Methods

        /// <summary>Set a property of the object; blank values are left out.</summary>
        /// <param name="name">Name.</param>
        /// <param name="value">Value.</param>
        internal void SetProperty(string name, string? value)
        {
            if (!String.IsNullOrWhiteSpace(value)) _Object.Tags[Ontology.PropertyTagPrefix + name] = value.Trim();
        }

        /// <summary>State who made the object. Nothing is stated when the service hides the name.</summary>
        /// <param name="keySpace">What the account id identifies.</param>
        /// <param name="accountId">Account id.</param>
        /// <param name="displayName">Display name.</param>
        internal void CreatedBy(string keySpace, string? accountId, string? displayName)
        {
            if (String.IsNullOrWhiteSpace(accountId) || String.IsNullOrWhiteSpace(displayName)) return;
            Connect(_Object, Node(Ontology.NodePerson, keySpace, accountId, displayName.Trim()), Ontology.EdgeCreatedBy, false);
        }

        /// <summary>State what contains the object, from the closest container outwards.</summary>
        /// <param name="containers">The containers; only those known by name.</param>
        internal void ContainedIn(IEnumerable<CrawlContainer> containers)
        {
            CandidateNode inner = _Object;
            foreach (CrawlContainer container in containers)
            {
                CandidateNode outer = Node(container.NodeType, container.KeySpace, container.Id, container.Name);
                Connect(outer, inner, Ontology.EdgeHasPart, !ReferenceEquals(inner, _Object));
                inner = outer;
            }
        }

        #endregion

        #region Private-Methods

        private CandidateNode Node(string type, string keySpace, string id, string name)
        {
            CandidateNode node = new CandidateNode
            {
                Ref = "crawl:" + Facts.Nodes.Count.ToString(CultureInfo.InvariantCulture),
                NodeType = type,
                Name = name,
                IsStructured = true,
                KeySpace = keySpace,
                ExternalId = id,
                Confidence = 1.0
            };
            Facts.Nodes.Add(node);
            return node;
        }

        private void Connect(CandidateNode from, CandidateNode to, string type, bool isShared)
        {
            Facts.Edges.Add(new CandidateEdge
            {
                FromRef = from.Ref,
                ToRef = to.Ref,
                EdgeType = type,
                Confidence = 1.0,
                IsShared = isShared,
                AssertionKey = isShared ? _PlanId + "/~" + type + "/" + to.KeySpace + ":" + to.ExternalId : _PlanId + "/" + _SourceKey + "#" + type,
                Tags = isShared
                    ? _Provenance.Where(p => p.Key == Ontology.TagCrawlPlanId).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal)
                    : new Dictionary<string, string>(_Provenance, StringComparer.Ordinal)
            });
        }

        #endregion
    }
}
