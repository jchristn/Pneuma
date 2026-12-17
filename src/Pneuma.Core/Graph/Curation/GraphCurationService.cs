namespace Pneuma.Core.Graph.Curation
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph.Resolution;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Integrations.Abstractions;
    using Pneuma.Core.Models;
    using Pneuma.Core.Observability;
    using Pneuma.Core.Serialization;

    /// <summary>
    /// Changes a subject's knowledge graph on a person's behalf: creates, changes, and deletes nodes and edges, records each
    /// change as a <see cref="GraphEdit"/>, suppresses deleted facts so ingestion does not bring them back, and reverts
    /// edits. Callers authorize first; this service enforces tenant and subject scoping and the graph's own rules.
    /// </summary>
    public class GraphCurationService
    {
        #region Public-Members

        /// <summary>Longest node name accepted (the graph store's limit).</summary>
        public const int MaxNameLength = 128;

        /// <summary>Longest canonical name, node type, or edge type accepted.</summary>
        public const int MaxKeyLength = 512;

        /// <summary>Longest node content accepted.</summary>
        public const int MaxContentLength = 100000;

        /// <summary>Most tags accepted on one element.</summary>
        public const int MaxTags = 100;

        /// <summary>Most labels accepted on one node.</summary>
        public const int MaxLabels = 50;

        /// <summary>Node types Pneuma creates and maintains itself; the editor cannot change them.</summary>
        public static readonly IReadOnlyCollection<string> SystemNodeTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Ontology.NodeSource, Ontology.NodeCell, Ontology.NodeChunk, Ontology.NodeCommunitySummary
        };

        /// <summary>Edge types that join system nodes; the editor cannot create, change, or delete them.</summary>
        public static readonly IReadOnlyCollection<string> StructuralEdgeTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Ontology.EdgeDerivedFromSource, Ontology.EdgeHasCell, Ontology.EdgeHasChunk
        };

        /// <summary>Tag keys Pneuma manages; the editor's tags cannot set them.</summary>
        public static readonly IReadOnlyCollection<string> ReservedTagKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Ontology.TagTenantId, Ontology.TagSubjectId, Ontology.TagNodeType, Ontology.TagCanonicalName, Ontology.TagSourceId,
            Ontology.TagRights, Ontology.TagAuthority, Ontology.TagConfidence, Ontology.TagAssertedByJob, Ontology.TagWeight,
            Ontology.TagCorroborationCount, Ontology.TagCommunityId, Ontology.TagMemberCount, Ontology.TagAssertedBy,
            Ontology.TagTaxonomyConcept, Ontology.TagOntologyVersion, Ontology.TagCurated, Ontology.TagCuratedBy,
            Ontology.TagCuratedUtc, Ontology.TagLastEditId, Ontology.TagSha256, Ontology.TagValidFrom, Ontology.TagValidTo,
            Ontology.TagObservedUtc, Ontology.TagSupersededBy, Ontology.TagStructured, Ontology.TagStructuredJob,
            Ontology.TagPlaceholder, Ontology.TagAssertionKey, Ontology.TagAssertionShared, Ontology.TagCrawlPlanId, Ontology.TagSourceObject, Ontology.TagSourceKey
        };

        #endregion

        #region Private-Members

        private readonly DatabaseDriverBase _Db;
        private readonly IGraphRepositoryFactory _GraphFactory;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the service.</summary>
        /// <param name="db">Database driver.</param>
        /// <param name="graphFactory">Per-tenant graph repository factory.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public GraphCurationService(DatabaseDriverBase db, IGraphRepositoryFactory graphFactory)
        {
            _Db = db ?? throw new ArgumentNullException(nameof(db));
            _GraphFactory = graphFactory ?? throw new ArgumentNullException(nameof(graphFactory));
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// True when Pneuma manages the tag key: one of <see cref="ReservedTagKeys"/>, the <c>aliases</c> list, or an
        /// <c>alias.</c> lookup key entity resolution maintains.
        /// </summary>
        /// <param name="key">Tag key.</param>
        /// <returns>True when the key is reserved.</returns>
        public static bool IsReservedTagKey(string? key)
        {
            if (String.IsNullOrEmpty(key)) return false;
            return ReservedTagKeys.Contains(key) || String.Equals(key, Ontology.TagAliases, StringComparison.OrdinalIgnoreCase) || EntityAliases.IsAliasTag(key) || ExternalIdentity.IsIdentityTag(key);
        }

        /// <summary>The subject a node belongs to, for authorization before an edit.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="nodeId">Node identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The subject identifier, or null when the node is not found or carries no subject.</returns>
        public async Task<string?> SubjectOfNodeAsync(string tenantId, string nodeId, CancellationToken token = default)
        {
            if (String.IsNullOrWhiteSpace(nodeId)) return null;
            IGraphRepository graph = await GraphAsync(tenantId, token).ConfigureAwait(false);
            GraphNode? node = await graph.ReadNodeAsync(nodeId, token).ConfigureAwait(false);
            return node == null ? null : TagValue(node.Tags, Ontology.TagSubjectId);
        }

        /// <summary>The subject an edge belongs to (that of its source node), for authorization before an edit.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="edgeId">Edge identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The subject identifier, or null when the edge is not found.</returns>
        public async Task<string?> SubjectOfEdgeAsync(string tenantId, string edgeId, CancellationToken token = default)
        {
            if (String.IsNullOrWhiteSpace(edgeId)) return null;
            IGraphRepository graph = await GraphAsync(tenantId, token).ConfigureAwait(false);
            GraphEdge? edge = await graph.ReadEdgeAsync(edgeId, token).ConfigureAwait(false);
            if (edge == null) return null;
            GraphNode? from = await graph.ReadNodeAsync(edge.FromNodeId, token).ConfigureAwait(false);
            return from == null ? null : TagValue(from.Tags, Ontology.TagSubjectId);
        }

        /// <summary>Add a node.</summary>
        /// <param name="actor">Who is making the change.</param>
        /// <param name="request">The node to add.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The created node.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        /// <exception cref="GraphCurationException">Thrown for bad input (400), an unknown subject (404), or a duplicate (409).</exception>
        public async Task<GraphNode> CreateNodeAsync(GraphCurationActor actor, GraphNodeCreateRequest request, CancellationToken token = default)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (request == null) throw new ArgumentNullException(nameof(request));

            if (String.IsNullOrWhiteSpace(request.SubjectId)) throw new GraphCurationException(400, "BadRequest", "subjectId is required.");
            Subject? subject = await _Db.Subjects.ReadAsync(actor.TenantId, request.SubjectId, token).ConfigureAwait(false);
            if (subject == null) throw new GraphCurationException(404, "NotFound", "Subject not found.");

            string nodeType = RequireNodeType(request.NodeType);
            string name = RequireName(request.Name);
            string canonical = OptionalKey(request.CanonicalName, "canonicalName") ?? name;
            ValidateContent(request.Content);
            Dictionary<string, string> userTags = ValidateTags(request.Tags);

            IGraphRepository graph = await GraphAsync(actor.TenantId, token).ConfigureAwait(false);
            GraphNode? duplicate = await graph.FindNodeByCanonicalAsync(nodeType, canonical, request.SubjectId, token).ConfigureAwait(false);
            if (duplicate != null)
            {
                throw new GraphCurationException(409, "Duplicate", "A " + nodeType + " node named '" + canonical + "' already exists in this subject (" + duplicate.Id + ").");
            }

            GraphEdit edit = NewEdit(actor, request.SubjectId, GraphEntityKindEnum.Node, GraphEditOperationEnum.Create, request.Reason);
            GraphNode node = new GraphNode
            {
                NodeType = nodeType,
                Name = name,
                CanonicalName = canonical,
                Content = String.IsNullOrEmpty(request.Content) ? null : request.Content,
                Labels = BuildLabels(request.Labels, nodeType)
            };
            foreach (KeyValuePair<string, string> tag in userTags) node.Tags[tag.Key] = tag.Value;
            node.Tags[Ontology.TagTenantId] = actor.TenantId;
            node.Tags[Ontology.TagSubjectId] = request.SubjectId;
            node.Tags[Ontology.TagNodeType] = nodeType;
            node.Tags[Ontology.TagCanonicalName] = canonical;
            node.Tags[Ontology.TagConfidence] = "1.000";
            MarkCurated(node.Tags, actor, edit);

            GraphNode created = await graph.CreateNodeAsync(node, token).ConfigureAwait(false);
            edit.EntityId = created.Id;
            edit.AfterJson = Json.Serialize(new GraphNodeSnapshot { Node = created });

            // A person adding the fact back overrides an earlier suppression of it.
            await LiftNodeSuppressionsAsync(actor.TenantId, request.SubjectId, nodeType, canonical, token).ConfigureAwait(false);
            await SaveEditAsync(actor, edit, "Created " + nodeType + " node '" + name + "'", token).ConfigureAwait(false);
            return created;
        }

        /// <summary>Change a node.</summary>
        /// <param name="actor">Who is making the change.</param>
        /// <param name="nodeId">Node identifier.</param>
        /// <param name="request">The changes.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The changed node.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        /// <exception cref="GraphCurationException">Thrown for bad input (400), an unknown node (404), a system node or a collision (409).</exception>
        public async Task<GraphNode> UpdateNodeAsync(GraphCurationActor actor, string nodeId, GraphNodeUpdateRequest request, CancellationToken token = default)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (request == null) throw new ArgumentNullException(nameof(request));

            IGraphRepository graph = await GraphAsync(actor.TenantId, token).ConfigureAwait(false);
            GraphNode node = await RequireEditableNodeAsync(graph, nodeId, token).ConfigureAwait(false);
            string subjectId = TagValue(node.Tags, Ontology.TagSubjectId)!;
            string before = Json.Serialize(new GraphNodeSnapshot { Node = node });

            string nodeType = request.NodeType == null ? node.NodeType : RequireNodeType(request.NodeType);
            string name = request.Name == null ? node.Name : RequireName(request.Name);
            string canonical = request.CanonicalName == null
                ? (node.CanonicalName ?? node.Name)
                : (OptionalKey(request.CanonicalName, "canonicalName") ?? name);
            if (request.Content != null) ValidateContent(request.Content);
            Dictionary<string, string>? userTags = request.Tags == null ? null : ValidateTags(request.Tags);

            bool keyChanged = !String.Equals(nodeType, node.NodeType, StringComparison.Ordinal)
                || !String.Equals(canonical, node.CanonicalName ?? node.Name, StringComparison.Ordinal);
            if (keyChanged)
            {
                GraphNode? duplicate = await graph.FindNodeByCanonicalAsync(nodeType, canonical, subjectId, token).ConfigureAwait(false);
                if (duplicate != null && !String.Equals(duplicate.Id, node.Id, StringComparison.Ordinal))
                {
                    throw new GraphCurationException(409, "Duplicate", "A " + nodeType + " node named '" + canonical + "' already exists in this subject (" + duplicate.Id + ").");
                }
            }

            GraphEdit edit = NewEdit(actor, subjectId, GraphEntityKindEnum.Node, GraphEditOperationEnum.Update, request.Reason);
            edit.EntityId = node.Id;
            edit.BeforeJson = before;

            string oldType = node.NodeType;
            node.NodeType = nodeType;
            node.Name = name;
            node.CanonicalName = canonical;
            if (request.Content != null) node.Content = request.Content.Length == 0 ? null : request.Content;
            List<string> labels = request.Labels ?? node.Labels ?? new List<string>();
            if (request.Labels == null && !String.Equals(oldType, nodeType, StringComparison.Ordinal)) labels = labels.Where(l => !String.Equals(l, oldType, StringComparison.Ordinal)).ToList();
            node.Labels = BuildLabels(labels, nodeType);
            if (userTags != null) ReplaceUserTags(node.Tags, userTags);
            node.Tags[Ontology.TagNodeType] = nodeType;
            node.Tags[Ontology.TagCanonicalName] = canonical;
            MarkCurated(node.Tags, actor, edit);

            GraphNode updated = await graph.UpdateNodeAsync(node, token).ConfigureAwait(false);
            edit.AfterJson = Json.Serialize(new GraphNodeSnapshot { Node = updated });
            await SaveEditAsync(actor, edit, "Changed node '" + name + "'", token).ConfigureAwait(false);
            return updated;
        }

        /// <summary>Delete a node and its edges.</summary>
        /// <param name="actor">Who is making the change.</param>
        /// <param name="nodeId">Node identifier.</param>
        /// <param name="suppress">When true, ingestion will not re-create the node.</param>
        /// <param name="reason">Why the node is being deleted.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The delete edit.</returns>
        /// <exception cref="ArgumentNullException">Thrown when actor is null.</exception>
        /// <exception cref="GraphCurationException">Thrown for an unknown node (404) or a system node (409).</exception>
        public async Task<GraphEdit> DeleteNodeAsync(GraphCurationActor actor, string nodeId, bool suppress, string? reason, CancellationToken token = default)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));

            IGraphRepository graph = await GraphAsync(actor.TenantId, token).ConfigureAwait(false);
            GraphNode node = await RequireEditableNodeAsync(graph, nodeId, token).ConfigureAwait(false);
            string subjectId = TagValue(node.Tags, Ontology.TagSubjectId)!;
            List<GraphEdge> edges = await graph.GetEdgesAsync(node.Id, token).ConfigureAwait(false);

            GraphEdit edit = NewEdit(actor, subjectId, GraphEntityKindEnum.Node, GraphEditOperationEnum.Delete, reason);
            edit.EntityId = node.Id;
            edit.BeforeJson = Json.Serialize(new GraphNodeSnapshot { Node = node, Edges = edges });

            await graph.DeleteNodeAsync(node.Id, token).ConfigureAwait(false);

            if (suppress)
            {
                await _Db.GraphSuppressions.CreateAsync(new GraphSuppression
                {
                    TenantId = actor.TenantId,
                    SubjectId = subjectId,
                    EntityKind = GraphEntityKindEnum.Node,
                    NodeType = node.NodeType,
                    CanonicalName = node.CanonicalName ?? node.Name,
                    EditId = edit.Id,
                    CreatedByUserId = actor.UserId
                }, token).ConfigureAwait(false);
            }

            await SaveEditAsync(actor, edit, "Deleted node '" + node.Name + "'" + (suppress ? " (suppressed)" : String.Empty), token).ConfigureAwait(false);
            return edit;
        }

        /// <summary>Add a relationship.</summary>
        /// <param name="actor">Who is making the change.</param>
        /// <param name="request">The relationship to add.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The created edge.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        /// <exception cref="GraphCurationException">Thrown for bad input (400), an unknown node (404), or a duplicate (409).</exception>
        public async Task<GraphEdge> CreateEdgeAsync(GraphCurationActor actor, GraphEdgeCreateRequest request, CancellationToken token = default)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (String.IsNullOrWhiteSpace(request.FromNodeId) || String.IsNullOrWhiteSpace(request.ToNodeId))
            {
                throw new GraphCurationException(400, "BadRequest", "fromNodeId and toNodeId are required.");
            }
            if (String.Equals(request.FromNodeId, request.ToNodeId, StringComparison.Ordinal))
            {
                throw new GraphCurationException(400, "BadRequest", "A relationship needs two different nodes.");
            }
            string edgeType = RequireEdgeType(request.EdgeType);
            double confidence = ValidateConfidence(request.Confidence) ?? 1.0;
            Dictionary<string, string> userTags = ValidateTags(request.Tags);
            string? validFrom = ValidateBound(request.ValidFrom, "validFrom");
            string? validTo = ValidateBound(request.ValidTo, "validTo");
            TemporalPeriod period = ValidatePeriod(validFrom, validTo);

            IGraphRepository graph = await GraphAsync(actor.TenantId, token).ConfigureAwait(false);
            GraphNode from = await RequireNodeAsync(graph, request.FromNodeId, token).ConfigureAwait(false);
            GraphNode to = await RequireNodeAsync(graph, request.ToNodeId, token).ConfigureAwait(false);
            string subjectId = TagValue(from.Tags, Ontology.TagSubjectId)!;
            if (!String.Equals(subjectId, TagValue(to.Tags, Ontology.TagSubjectId), StringComparison.Ordinal))
            {
                throw new GraphCurationException(400, "CrossSubject", "Both nodes must belong to the same subject.");
            }

            List<GraphEdge> existing = await graph.GetEdgesAsync(from.Id, token).ConfigureAwait(false);
            GraphEdge? duplicate = existing.FirstOrDefault(e => String.Equals(e.FromNodeId, from.Id, StringComparison.Ordinal)
                && String.Equals(e.ToNodeId, to.Id, StringComparison.Ordinal)
                && String.Equals(e.EdgeType, edgeType, StringComparison.Ordinal)
                && TemporalPeriod.FromTags(e.Tags).Overlaps(period));
            if (duplicate != null)
            {
                throw new GraphCurationException(409, "Duplicate", "That relationship already exists for an overlapping period (" + duplicate.Id + ").");
            }

            GraphEdit edit = NewEdit(actor, subjectId, GraphEntityKindEnum.Edge, GraphEditOperationEnum.Create, request.Reason);
            GraphEdge edge = new GraphEdge
            {
                EdgeType = edgeType,
                FromNodeId = from.Id,
                ToNodeId = to.Id
            };
            foreach (KeyValuePair<string, string> tag in userTags) edge.Tags[tag.Key] = tag.Value;
            SetConfidence(edge.Tags, confidence);
            edge.Tags[Ontology.TagCorroborationCount] = "1";
            edge.Tags[Ontology.TagObservedUtc] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            SetBound(edge.Tags, Ontology.TagValidFrom, validFrom);
            SetBound(edge.Tags, Ontology.TagValidTo, validTo);
            MarkCurated(edge.Tags, actor, edit);

            GraphEdge created = await graph.CreateEdgeAsync(edge, token).ConfigureAwait(false);
            edit.EntityId = created.Id;
            edit.AfterJson = Json.Serialize(created);
            await LiftEdgeSuppressionsAsync(actor.TenantId, subjectId, from.Id, to.Id, edgeType, token).ConfigureAwait(false);
            await SaveEditAsync(actor, edit, "Created " + edgeType + " relationship", token).ConfigureAwait(false);
            return created;
        }

        /// <summary>Change a relationship.</summary>
        /// <param name="actor">Who is making the change.</param>
        /// <param name="edgeId">Edge identifier.</param>
        /// <param name="request">The changes.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The changed edge.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        /// <exception cref="GraphCurationException">Thrown for bad input (400), an unknown edge (404), a structural edge or a collision (409).</exception>
        public async Task<GraphEdge> UpdateEdgeAsync(GraphCurationActor actor, string edgeId, GraphEdgeUpdateRequest request, CancellationToken token = default)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (request == null) throw new ArgumentNullException(nameof(request));

            IGraphRepository graph = await GraphAsync(actor.TenantId, token).ConfigureAwait(false);
            GraphEdge edge = await RequireEditableEdgeAsync(graph, edgeId, token).ConfigureAwait(false);
            string subjectId = await RequireEdgeSubjectAsync(graph, edge, token).ConfigureAwait(false);
            string before = Json.Serialize(edge);

            string edgeType = request.EdgeType == null ? edge.EdgeType : RequireEdgeType(request.EdgeType);
            double? confidence = ValidateConfidence(request.Confidence);
            Dictionary<string, string>? userTags = request.Tags == null ? null : ValidateTags(request.Tags);
            string? validFrom = request.ValidFrom == null ? TagValue(edge.Tags, Ontology.TagValidFrom) : ValidateBound(request.ValidFrom, "validFrom");
            string? validTo = request.ValidTo == null ? TagValue(edge.Tags, Ontology.TagValidTo) : ValidateBound(request.ValidTo, "validTo");
            TemporalPeriod period = ValidatePeriod(validFrom, validTo);
            bool periodChanged = request.ValidFrom != null || request.ValidTo != null;

            if (!String.Equals(edgeType, edge.EdgeType, StringComparison.Ordinal) || periodChanged)
            {
                List<GraphEdge> siblings = await graph.GetEdgesAsync(edge.FromNodeId, token).ConfigureAwait(false);
                GraphEdge? duplicate = siblings.FirstOrDefault(e => !String.Equals(e.Id, edge.Id, StringComparison.Ordinal)
                    && String.Equals(e.FromNodeId, edge.FromNodeId, StringComparison.Ordinal)
                    && String.Equals(e.ToNodeId, edge.ToNodeId, StringComparison.Ordinal)
                    && String.Equals(e.EdgeType, edgeType, StringComparison.Ordinal)
                    && TemporalPeriod.FromTags(e.Tags).Overlaps(period));
                if (duplicate != null) throw new GraphCurationException(409, "Duplicate", "That relationship already exists for an overlapping period (" + duplicate.Id + ").");
            }

            GraphEdit edit = NewEdit(actor, subjectId, GraphEntityKindEnum.Edge, GraphEditOperationEnum.Update, request.Reason);
            edit.EntityId = edge.Id;
            edit.BeforeJson = before;

            edge.EdgeType = edgeType;
            if (userTags != null) ReplaceUserTags(edge.Tags, userTags);
            if (confidence.HasValue) SetConfidence(edge.Tags, confidence.Value);
            SetBound(edge.Tags, Ontology.TagValidFrom, validFrom);
            SetBound(edge.Tags, Ontology.TagValidTo, validTo);
            if (String.IsNullOrEmpty(validTo)) edge.Tags.Remove(Ontology.TagSupersededBy);
            MarkCurated(edge.Tags, actor, edit);

            GraphEdge updated = await graph.UpdateEdgeAsync(edge, token).ConfigureAwait(false);
            edit.AfterJson = Json.Serialize(updated);
            await SaveEditAsync(actor, edit, "Changed " + edgeType + " relationship", token).ConfigureAwait(false);
            return updated;
        }

        /// <summary>Delete a relationship.</summary>
        /// <param name="actor">Who is making the change.</param>
        /// <param name="edgeId">Edge identifier.</param>
        /// <param name="suppress">When true, ingestion will not re-create the relationship.</param>
        /// <param name="reason">Why the relationship is being deleted.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The delete edit.</returns>
        /// <exception cref="ArgumentNullException">Thrown when actor is null.</exception>
        /// <exception cref="GraphCurationException">Thrown for an unknown edge (404) or a structural edge (409).</exception>
        public async Task<GraphEdit> DeleteEdgeAsync(GraphCurationActor actor, string edgeId, bool suppress, string? reason, CancellationToken token = default)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));

            IGraphRepository graph = await GraphAsync(actor.TenantId, token).ConfigureAwait(false);
            GraphEdge edge = await RequireEditableEdgeAsync(graph, edgeId, token).ConfigureAwait(false);
            string subjectId = await RequireEdgeSubjectAsync(graph, edge, token).ConfigureAwait(false);

            GraphEdit edit = NewEdit(actor, subjectId, GraphEntityKindEnum.Edge, GraphEditOperationEnum.Delete, reason);
            edit.EntityId = edge.Id;
            edit.BeforeJson = Json.Serialize(edge);

            await graph.DeleteEdgeAsync(edge.Id, token).ConfigureAwait(false);

            if (suppress)
            {
                await _Db.GraphSuppressions.CreateAsync(new GraphSuppression
                {
                    TenantId = actor.TenantId,
                    SubjectId = subjectId,
                    EntityKind = GraphEntityKindEnum.Edge,
                    FromNodeId = edge.FromNodeId,
                    ToNodeId = edge.ToNodeId,
                    EdgeType = edge.EdgeType,
                    EditId = edit.Id,
                    CreatedByUserId = actor.UserId
                }, token).ConfigureAwait(false);
            }

            await SaveEditAsync(actor, edit, "Deleted " + edge.EdgeType + " relationship" + (suppress ? " (suppressed)" : String.Empty), token).ConfigureAwait(false);
            return edit;
        }

        /// <summary>
        /// Merge a node into another node of the same subject: its relationships (entity and provenance) move onto the
        /// remaining node, relationships that would duplicate one the remaining node has are folded into it, relationships
        /// between the two nodes are dropped, its names become aliases of the remaining node, and it is deleted. Recorded as
        /// a Merge edit on the remaining node and as a Manual entity resolution outcome.
        /// </summary>
        /// <param name="actor">Who is making the change.</param>
        /// <param name="nodeId">The node to merge (it is deleted).</param>
        /// <param name="request">The node to merge into, and why.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The merge edit.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        /// <exception cref="GraphCurationException">Thrown for bad input (400), an unknown node (404), or a system node or another subject's node (409).</exception>
        public async Task<GraphEdit> MergeNodesAsync(GraphCurationActor actor, string nodeId, GraphNodeMergeRequest request, CancellationToken token = default)
        {
            return await MergeNodesAsync(actor, nodeId, request, true, token).ConfigureAwait(false);
        }

        /// <summary>Merge a node into another node of the same subject (see the other overload).</summary>
        /// <param name="actor">Who is making the change.</param>
        /// <param name="nodeId">The node to merge (it is deleted).</param>
        /// <param name="request">The node to merge into, and why.</param>
        /// <param name="recordOutcome">True to record a Manual entity resolution outcome; false when the caller records its own.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The merge edit.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        /// <exception cref="GraphCurationException">Thrown for bad input (400), an unknown node (404), or a system node or another subject's node (409).</exception>
        public async Task<GraphEdit> MergeNodesAsync(GraphCurationActor actor, string nodeId, GraphNodeMergeRequest request, bool recordOutcome, CancellationToken token = default)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (String.IsNullOrWhiteSpace(request.IntoNodeId)) throw new GraphCurationException(400, "BadRequest", "intoNodeId is required.");
            if (String.Equals(request.IntoNodeId, nodeId, StringComparison.Ordinal)) throw new GraphCurationException(400, "BadRequest", "A node cannot be merged into itself.");

            IGraphRepository graph = await GraphAsync(actor.TenantId, token).ConfigureAwait(false);

            // Lock both nodes (in a fixed order) so ingestion does not add aliases or edges to them mid-merge.
            string first = String.CompareOrdinal(nodeId, request.IntoNodeId) < 0 ? nodeId : request.IntoNodeId!;
            string second = String.Equals(first, nodeId, StringComparison.Ordinal) ? request.IntoNodeId! : nodeId;
            using (await EntityResolutionLocks.AcquireAsync(EntityResolutionLocks.NodeKey(actor.TenantId, first), token).ConfigureAwait(false))
            using (await EntityResolutionLocks.AcquireAsync(EntityResolutionLocks.NodeKey(actor.TenantId, second), token).ConfigureAwait(false))
            {
                GraphNode source = await RequireEditableNodeAsync(graph, nodeId, token).ConfigureAwait(false);
                GraphNode target = await RequireEditableNodeAsync(graph, request.IntoNodeId!, token).ConfigureAwait(false);
                string subjectId = TagValue(source.Tags, Ontology.TagSubjectId)!;
                if (!String.Equals(subjectId, TagValue(target.Tags, Ontology.TagSubjectId), StringComparison.Ordinal))
                {
                    throw new GraphCurationException(409, "SubjectMismatch", "Both nodes must belong to the same subject.");
                }

                List<GraphEdge> sourceEdges = await graph.GetEdgesAsync(source.Id, token).ConfigureAwait(false);
                List<GraphEdge> targetEdges = await graph.GetEdgesAsync(target.Id, token).ConfigureAwait(false);

                GraphEdit edit = NewEdit(actor, subjectId, GraphEntityKindEnum.Node, GraphEditOperationEnum.Merge, request.Reason);
                edit.EntityId = target.Id;
                edit.BeforeJson = Json.Serialize(new GraphMergeBeforeSnapshot { Source = source, SourceEdges = sourceEdges, Target = target });
                GraphMergeAfterSnapshot after = new GraphMergeAfterSnapshot();

                foreach (GraphEdge original in sourceEdges)
                {
                    if (original == null || String.IsNullOrEmpty(original.Id)) continue;
                    bool fromSource = String.Equals(original.FromNodeId, source.Id, StringComparison.Ordinal);
                    bool toSource = String.Equals(original.ToNodeId, source.Id, StringComparison.Ordinal);
                    string fromId = fromSource ? target.Id : original.FromNodeId;
                    string toId = toSource ? target.Id : original.ToNodeId;

                    // A relationship between the two nodes, or from the merged node to itself, would become a self-loop.
                    if (String.Equals(fromId, toId, StringComparison.Ordinal))
                    {
                        await graph.DeleteEdgeAsync(original.Id, token).ConfigureAwait(false);
                        after.DroppedEdgeIds.Add(original.Id);
                        continue;
                    }

                    GraphEdge? duplicate = targetEdges.FirstOrDefault(e => e != null
                        && String.Equals(e.FromNodeId, fromId, StringComparison.Ordinal)
                        && String.Equals(e.ToNodeId, toId, StringComparison.Ordinal)
                        && String.Equals(e.EdgeType, original.EdgeType, StringComparison.OrdinalIgnoreCase)
                        && String.Equals(TagValue(e.Tags, Ontology.TagValidFrom), TagValue(original.Tags, Ontology.TagValidFrom), StringComparison.Ordinal)
                        && String.Equals(TagValue(e.Tags, Ontology.TagValidTo), TagValue(original.Tags, Ontology.TagValidTo), StringComparison.Ordinal));
                    if (duplicate != null)
                    {
                        if (!StructuralEdgeTypes.Contains(duplicate.EdgeType ?? String.Empty))
                        {
                            Consolidate(duplicate, original);
                            await graph.UpdateEdgeAsync(duplicate, token).ConfigureAwait(false);
                        }
                        await graph.DeleteEdgeAsync(original.Id, token).ConfigureAwait(false);
                        after.ConsolidatedEdgeIds.Add(original.Id);
                        continue;
                    }

                    GraphEdge moved = await RepointEdgeAsync(graph, original, fromId, toId, token).ConfigureAwait(false);
                    targetEdges.Add(moved);
                    after.MovedEdges.Add(new GraphMergeMovedEdge { OriginalId = original.Id, Id = moved.Id });
                    after.MovedEdgeIds.Add(moved.Id);
                }

                // The merged node's names become aliases of the remaining node, so ingestion resolves them there.
                List<string?> names = new List<string?> { source.Name, source.CanonicalName };
                foreach (string alias in EntityAliases.DisplayAliases(source)) names.Add(alias);
                EntityAliases.Add(target, names);
                // Its keys in structured sources too, so the next ingest of those rows updates the remaining node.
                ExternalIdentity.Inherit(target, source);
                MarkCurated(target.Tags, actor, edit);
                GraphNode updatedTarget = await graph.UpdateNodeAsync(target, token).ConfigureAwait(false);

                await graph.DeleteNodeAsync(source.Id, token).ConfigureAwait(false);

                after.Target = updatedTarget;
                edit.AfterJson = Json.Serialize(after);
                await SaveEditAsync(actor, edit, "Merged node '" + source.Name + "' (" + source.Id + ") into '" + target.Name + "'", token).ConfigureAwait(false);

                if (recordOutcome)
                {
                    try
                    {
                        DateTime now = DateTime.UtcNow;
                        await _Db.EntityResolutions.CreateAsync(new EntityResolution
                        {
                            TenantId = actor.TenantId,
                            SubjectId = subjectId,
                            NodeType = source.NodeType,
                            CandidateName = source.Name,
                            NormalizedName = EntityNameNormalizer.Normalize(source.Name),
                            CreatedNodeId = source.Id,
                            MatchedNodeId = target.Id,
                            MatchedNodeName = target.Name,
                            Score = EntityNameSimilarity.Score(source.Name, target.Name),
                            Method = EntityResolutionMethodEnum.Manual,
                            Decision = EntityResolutionDecisionEnum.Merged,
                            Reason = edit.Reason,
                            EditId = edit.Id,
                            DecidedByUserId = actor.UserId,
                            DecidedUtc = now,
                            CreatedUtc = now,
                            LastUpdateUtc = now
                        }, token).ConfigureAwait(false);
                        PneumaMetrics.RecordEntityResolution(EntityResolutionMethodEnum.Manual.ToString(), EntityResolutionDecisionEnum.Merged.ToString());
                    }
                    catch (Exception e) when (!(e is OperationCanceledException))
                    {
                        // The edit record is the authoritative history; the outcome row is a convenience.
                    }
                }
                return edit;
            }
        }

        /// <summary>
        /// Revert an edit: undo a create by deleting, an update by restoring the earlier values, a delete by re-creating the
        /// element (a deleted node gets a new identifier, with those of its edges whose other end still exists).
        /// </summary>
        /// <param name="actor">Who is making the change.</param>
        /// <param name="editId">The edit to revert.</param>
        /// <param name="reason">Why it is being reverted.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The revert edit.</returns>
        /// <exception cref="ArgumentNullException">Thrown when actor is null.</exception>
        /// <exception cref="GraphCurationException">Thrown for an unknown edit (404), or one already reverted, superseded, or not revertible (409).</exception>
        public async Task<GraphEdit> RevertAsync(GraphCurationActor actor, string editId, string? reason, CancellationToken token = default)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            GraphEdit? original = await _Db.GraphEdits.ReadAsync(actor.TenantId, editId, token).ConfigureAwait(false);
            if (original == null) throw new GraphCurationException(404, "NotFound", "Edit not found.");
            if (!String.IsNullOrEmpty(original.RevertedByEditId)) throw new GraphCurationException(409, "AlreadyReverted", "This edit was already reverted by " + original.RevertedByEditId + ".");
            if (!String.IsNullOrEmpty(original.RevertsEditId)) throw new GraphCurationException(409, "NotRevertible", "A revert cannot itself be reverted; make a new change instead.");

            GraphEdit? latest = await _Db.GraphEdits.ReadLatestOpenForEntityAsync(actor.TenantId, original.EntityId, token).ConfigureAwait(false);
            if (latest == null || !String.Equals(latest.Id, original.Id, StringComparison.Ordinal))
            {
                throw new GraphCurationException(409, "Superseded", "A later edit (" + (latest?.Id ?? "unknown") + ") changed this element; revert that one first.");
            }

            IGraphRepository graph = await GraphAsync(actor.TenantId, token).ConfigureAwait(false);
            if (original.Operation == GraphEditOperationEnum.Merge)
            {
                GraphEdit unmerge = await RevertMergeAsync(actor, graph, original, reason, token).ConfigureAwait(false);
                unmerge.RevertsEditId = original.Id;
                await SaveEditAsync(actor, unmerge, "Reverted merge " + original.Id, token).ConfigureAwait(false);
                await _Db.GraphEdits.MarkRevertedAsync(actor.TenantId, original.Id, unmerge.Id, token).ConfigureAwait(false);
                return unmerge;
            }

            GraphEdit revert = original.EntityKind == GraphEntityKindEnum.Node
                ? await RevertNodeAsync(actor, graph, original, reason, token).ConfigureAwait(false)
                : await RevertEdgeAsync(actor, graph, original, reason, token).ConfigureAwait(false);

            revert.RevertsEditId = original.Id;
            await SaveEditAsync(actor, revert, "Reverted edit " + original.Id, token).ConfigureAwait(false);
            await _Db.GraphEdits.MarkRevertedAsync(actor.TenantId, original.Id, revert.Id, token).ConfigureAwait(false);
            if (original.Operation == GraphEditOperationEnum.Delete)
            {
                await _Db.GraphSuppressions.DeleteByEditAsync(actor.TenantId, original.Id, token).ConfigureAwait(false);
            }
            return revert;
        }

        #endregion

        #region Private-Methods

        private async Task<GraphEdit> RevertNodeAsync(GraphCurationActor actor, IGraphRepository graph, GraphEdit original, string? reason, CancellationToken token)
        {
            switch (original.Operation)
            {
                case GraphEditOperationEnum.Create:
                {
                    GraphNode? current = await graph.ReadNodeAsync(original.EntityId, token).ConfigureAwait(false);
                    if (current == null) throw new GraphCurationException(409, "Gone", "The node no longer exists.");
                    List<GraphEdge> edges = await graph.GetEdgesAsync(current.Id, token).ConfigureAwait(false);
                    GraphEdit edit = NewEdit(actor, original.SubjectId, GraphEntityKindEnum.Node, GraphEditOperationEnum.Delete, reason);
                    edit.EntityId = current.Id;
                    edit.BeforeJson = Json.Serialize(new GraphNodeSnapshot { Node = current, Edges = edges });
                    await graph.DeleteNodeAsync(current.Id, token).ConfigureAwait(false);
                    return edit;
                }
                case GraphEditOperationEnum.Update:
                {
                    GraphNodeSnapshot? before = ReadNodeSnapshot(original.BeforeJson);
                    GraphNode? current = await graph.ReadNodeAsync(original.EntityId, token).ConfigureAwait(false);
                    if (before == null || current == null) throw new GraphCurationException(409, "Gone", "The node no longer exists.");
                    GraphEdit edit = NewEdit(actor, original.SubjectId, GraphEntityKindEnum.Node, GraphEditOperationEnum.Update, reason);
                    edit.EntityId = current.Id;
                    edit.BeforeJson = Json.Serialize(new GraphNodeSnapshot { Node = current });
                    GraphNode restored = before.Node;
                    restored.Id = current.Id;
                    MarkCurated(restored.Tags, actor, edit);
                    GraphNode updated = await graph.UpdateNodeAsync(restored, token).ConfigureAwait(false);
                    edit.AfterJson = Json.Serialize(new GraphNodeSnapshot { Node = updated });
                    return edit;
                }
                default:
                {
                    GraphNodeSnapshot? before = ReadNodeSnapshot(original.BeforeJson);
                    if (before == null) throw new GraphCurationException(409, "NotRevertible", "The edit holds no snapshot to restore.");
                    GraphEdit edit = NewEdit(actor, original.SubjectId, GraphEntityKindEnum.Node, GraphEditOperationEnum.Create, reason);
                    string oldId = before.Node.Id;
                    GraphNode node = before.Node;
                    node.Id = String.Empty;
                    MarkCurated(node.Tags, actor, edit);
                    GraphNode created = await graph.CreateNodeAsync(node, token).ConfigureAwait(false);
                    edit.EntityId = created.Id;

                    List<GraphEdge> restoredEdges = new List<GraphEdge>();
                    foreach (GraphEdge oldEdge in before.Edges)
                    {
                        string fromId = String.Equals(oldEdge.FromNodeId, oldId, StringComparison.Ordinal) ? created.Id : oldEdge.FromNodeId;
                        string toId = String.Equals(oldEdge.ToNodeId, oldId, StringComparison.Ordinal) ? created.Id : oldEdge.ToNodeId;
                        string otherId = String.Equals(fromId, created.Id, StringComparison.Ordinal) ? toId : fromId;
                        if (!String.Equals(otherId, created.Id, StringComparison.Ordinal)
                            && await graph.ReadNodeAsync(otherId, token).ConfigureAwait(false) == null) continue;
                        GraphEdge edge = new GraphEdge
                        {
                            EdgeType = oldEdge.EdgeType,
                            FromNodeId = fromId,
                            ToNodeId = toId,
                            Tags = new Dictionary<string, string>(oldEdge.Tags ?? new Dictionary<string, string>(), StringComparer.Ordinal)
                        };
                        restoredEdges.Add(await graph.CreateEdgeAsync(edge, token).ConfigureAwait(false));
                    }

                    edit.AfterJson = Json.Serialize(new GraphNodeSnapshot { Node = created, Edges = restoredEdges });
                    return edit;
                }
            }
        }

        private async Task<GraphEdit> RevertEdgeAsync(GraphCurationActor actor, IGraphRepository graph, GraphEdit original, string? reason, CancellationToken token)
        {
            switch (original.Operation)
            {
                case GraphEditOperationEnum.Create:
                {
                    GraphEdge? current = await graph.ReadEdgeAsync(original.EntityId, token).ConfigureAwait(false);
                    if (current == null) throw new GraphCurationException(409, "Gone", "The relationship no longer exists.");
                    GraphEdit edit = NewEdit(actor, original.SubjectId, GraphEntityKindEnum.Edge, GraphEditOperationEnum.Delete, reason);
                    edit.EntityId = current.Id;
                    edit.BeforeJson = Json.Serialize(current);
                    await graph.DeleteEdgeAsync(current.Id, token).ConfigureAwait(false);
                    return edit;
                }
                case GraphEditOperationEnum.Update:
                {
                    GraphEdge? before = ReadEdgeSnapshot(original.BeforeJson);
                    GraphEdge? current = await graph.ReadEdgeAsync(original.EntityId, token).ConfigureAwait(false);
                    if (before == null || current == null) throw new GraphCurationException(409, "Gone", "The relationship no longer exists.");
                    GraphEdit edit = NewEdit(actor, original.SubjectId, GraphEntityKindEnum.Edge, GraphEditOperationEnum.Update, reason);
                    edit.EntityId = current.Id;
                    edit.BeforeJson = Json.Serialize(current);
                    before.Id = current.Id;
                    before.FromNodeId = current.FromNodeId;
                    before.ToNodeId = current.ToNodeId;
                    MarkCurated(before.Tags, actor, edit);
                    GraphEdge updated = await graph.UpdateEdgeAsync(before, token).ConfigureAwait(false);
                    edit.AfterJson = Json.Serialize(updated);
                    return edit;
                }
                default:
                {
                    GraphEdge? before = ReadEdgeSnapshot(original.BeforeJson);
                    if (before == null) throw new GraphCurationException(409, "NotRevertible", "The edit holds no snapshot to restore.");
                    if (await graph.ReadNodeAsync(before.FromNodeId, token).ConfigureAwait(false) == null
                        || await graph.ReadNodeAsync(before.ToNodeId, token).ConfigureAwait(false) == null)
                    {
                        throw new GraphCurationException(409, "Gone", "One of the relationship's nodes no longer exists.");
                    }
                    GraphEdit edit = NewEdit(actor, original.SubjectId, GraphEntityKindEnum.Edge, GraphEditOperationEnum.Create, reason);
                    before.Id = String.Empty;
                    MarkCurated(before.Tags, actor, edit);
                    GraphEdge created = await graph.CreateEdgeAsync(before, token).ConfigureAwait(false);
                    edit.EntityId = created.Id;
                    edit.AfterJson = Json.Serialize(created);
                    return edit;
                }
            }
        }

        /// <summary>
        /// Undo a merge: re-create the merged node (with a new identifier), move its relationships back, re-create the
        /// relationships between the two nodes, and restore the remaining node's names and tags. Refused (409 NotRevertible)
        /// when the merge folded duplicate relationships together, since their separate weights are gone.
        /// </summary>
        private async Task<GraphEdit> RevertMergeAsync(GraphCurationActor actor, IGraphRepository graph, GraphEdit original, string? reason, CancellationToken token)
        {
            GraphMergeBeforeSnapshot? before = String.IsNullOrWhiteSpace(original.BeforeJson) ? null : Json.Deserialize<GraphMergeBeforeSnapshot>(original.BeforeJson!);
            GraphMergeAfterSnapshot? after = String.IsNullOrWhiteSpace(original.AfterJson) ? null : Json.Deserialize<GraphMergeAfterSnapshot>(original.AfterJson!);
            if (before == null || after == null || before.Source == null || before.Target == null) throw new GraphCurationException(409, "NotRevertible", "The edit holds no snapshot to restore.");
            if (after.ConsolidatedEdgeIds != null && after.ConsolidatedEdgeIds.Count > 0)
            {
                throw new GraphCurationException(409, "NotRevertible", "This merge folded " + after.ConsolidatedEdgeIds.Count + " duplicate relationship(s) together, so it cannot be undone faithfully; split the node by hand instead.");
            }
            GraphNode? current = await graph.ReadNodeAsync(original.EntityId, token).ConfigureAwait(false);
            if (current == null) throw new GraphCurationException(409, "Gone", "The node the merge kept no longer exists.");
            if (current.Tags == null) current.Tags = new Dictionary<string, string>();

            GraphEdit edit = NewEdit(actor, original.SubjectId, GraphEntityKindEnum.Node, GraphEditOperationEnum.Create, reason);
            string oldSourceId = before.Source.Id;
            GraphNode source = before.Source;
            if (source.Tags == null) source.Tags = new Dictionary<string, string>();
            source.Id = String.Empty;
            MarkCurated(source.Tags, actor, edit);
            GraphNode created = await graph.CreateNodeAsync(source, token).ConfigureAwait(false);
            edit.EntityId = created.Id;

            List<GraphEdge> restored = new List<GraphEdge>();
            Dictionary<string, GraphEdge> originals = new Dictionary<string, GraphEdge>(StringComparer.Ordinal);
            foreach (GraphEdge e in before.SourceEdges ?? new List<GraphEdge>())
            {
                if (e != null && !String.IsNullOrEmpty(e.Id)) originals[e.Id] = e;
            }
            foreach (GraphMergeMovedEdge moved in after.MovedEdges ?? new List<GraphMergeMovedEdge>())
            {
                if (!originals.TryGetValue(moved.OriginalId, out GraphEdge? old)) continue;
                GraphEdge? now = await graph.ReadEdgeAsync(moved.Id, token).ConfigureAwait(false);
                if (now == null) continue;
                string fromId = String.Equals(old.FromNodeId, oldSourceId, StringComparison.Ordinal) ? created.Id : now.FromNodeId;
                string toId = String.Equals(old.ToNodeId, oldSourceId, StringComparison.Ordinal) ? created.Id : now.ToNodeId;
                restored.Add(await RepointEdgeAsync(graph, now, fromId, toId, token).ConfigureAwait(false));
            }
            foreach (string droppedId in after.DroppedEdgeIds ?? new List<string>())
            {
                if (!originals.TryGetValue(droppedId, out GraphEdge? old)) continue;
                string fromId = String.Equals(old.FromNodeId, oldSourceId, StringComparison.Ordinal) ? created.Id : old.FromNodeId;
                string toId = String.Equals(old.ToNodeId, oldSourceId, StringComparison.Ordinal) ? created.Id : old.ToNodeId;
                if (await graph.ReadNodeAsync(fromId, token).ConfigureAwait(false) == null || await graph.ReadNodeAsync(toId, token).ConfigureAwait(false) == null) continue;
                restored.Add(await graph.CreateEdgeAsync(new GraphEdge
                {
                    EdgeType = old.EdgeType,
                    FromNodeId = fromId,
                    ToNodeId = toId,
                    Tags = new Dictionary<string, string>(old.Tags ?? new Dictionary<string, string>(), StringComparer.Ordinal)
                }, token).ConfigureAwait(false));
            }

            // The remaining node gets back the names and tags it had before the merge.
            GraphNode target = before.Target;
            if (target.Tags == null) target.Tags = new Dictionary<string, string>();
            target.Id = current.Id;
            MarkCurated(target.Tags, actor, edit);
            await graph.UpdateNodeAsync(target, token).ConfigureAwait(false);

            edit.AfterJson = Json.Serialize(new GraphNodeSnapshot { Node = created, Edges = restored });
            return edit;
        }

        /// <summary>Point a relationship at new ends, in place when the graph store allows it, else by re-creating it.</summary>
        private static async Task<GraphEdge> RepointEdgeAsync(IGraphRepository graph, GraphEdge edge, string fromId, string toId, CancellationToken token)
        {
            if (String.Equals(edge.FromNodeId, fromId, StringComparison.Ordinal) && String.Equals(edge.ToNodeId, toId, StringComparison.Ordinal)) return edge;
            string originalId = edge.Id;
            edge.FromNodeId = fromId;
            edge.ToNodeId = toId;
            if (edge.Tags == null) edge.Tags = new Dictionary<string, string>();
            try
            {
                await graph.UpdateEdgeAsync(edge, token).ConfigureAwait(false);
                GraphEdge? check = await graph.ReadEdgeAsync(originalId, token).ConfigureAwait(false);
                if (check != null && String.Equals(check.FromNodeId, fromId, StringComparison.Ordinal) && String.Equals(check.ToNodeId, toId, StringComparison.Ordinal)) return check;
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                // Fall through to re-creating the relationship.
            }

            GraphEdge copy = new GraphEdge
            {
                EdgeType = edge.EdgeType,
                FromNodeId = fromId,
                ToNodeId = toId,
                Tags = new Dictionary<string, string>(edge.Tags, StringComparer.Ordinal)
            };
            GraphEdge created = await graph.CreateEdgeAsync(copy, token).ConfigureAwait(false);
            await graph.DeleteEdgeAsync(originalId, token).ConfigureAwait(false);
            return created;
        }

        /// <summary>Fold a duplicate relationship into the one that stays: noisy-OR weight, best confidence, summed corroboration.</summary>
        private static void Consolidate(GraphEdge keep, GraphEdge duplicate)
        {
            if (keep.Tags == null) keep.Tags = new Dictionary<string, string>();
            double keepWeight = ReadDouble(keep.Tags, Ontology.TagWeight, ReadDouble(keep.Tags, Ontology.TagConfidence, 0.0));
            double dupWeight = ReadDouble(duplicate.Tags, Ontology.TagWeight, ReadDouble(duplicate.Tags, Ontology.TagConfidence, 0.0));
            double weight = keepWeight + ((1.0 - keepWeight) * dupWeight);
            double confidence = Math.Max(ReadDouble(keep.Tags, Ontology.TagConfidence, 0.0), ReadDouble(duplicate.Tags, Ontology.TagConfidence, 0.0));
            int count = ReadInt(keep.Tags, Ontology.TagCorroborationCount, 1) + ReadInt(duplicate.Tags, Ontology.TagCorroborationCount, 1);
            if (TagValue(keep.Tags, Ontology.TagCurated) == null)
            {
                keep.Tags[Ontology.TagWeight] = Math.Clamp(weight, 0.0, 1.0).ToString("F4", CultureInfo.InvariantCulture);
                keep.Tags[Ontology.TagConfidence] = Math.Clamp(confidence, 0.0, 1.0).ToString("F3", CultureInfo.InvariantCulture);
            }
            keep.Tags[Ontology.TagCorroborationCount] = count.ToString(CultureInfo.InvariantCulture);
        }

        private static double ReadDouble(Dictionary<string, string>? tags, string key, double fallback)
        {
            string? value = TagValue(tags, key);
            return value != null && Double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && !Double.IsNaN(parsed) ? parsed : fallback;
        }

        private static int ReadInt(Dictionary<string, string>? tags, string key, int fallback)
        {
            string? value = TagValue(tags, key);
            return value != null && Int32.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : fallback;
        }

        private async Task<IGraphRepository> GraphAsync(string tenantId, CancellationToken token)
        {
            if (String.IsNullOrWhiteSpace(tenantId)) throw new GraphCurationException(400, "BadRequest", "A tenant is required.");
            return await _GraphFactory.ForTenantAsync(tenantId, token).ConfigureAwait(false);
        }

        private static async Task<GraphNode> RequireNodeAsync(IGraphRepository graph, string nodeId, CancellationToken token)
        {
            if (String.IsNullOrWhiteSpace(nodeId)) throw new GraphCurationException(404, "NotFound", "Node not found.");
            GraphNode? node = await graph.ReadNodeAsync(nodeId, token).ConfigureAwait(false);
            if (node == null || String.IsNullOrEmpty(TagValue(node.Tags, Ontology.TagSubjectId)))
            {
                throw new GraphCurationException(404, "NotFound", "Node not found.");
            }
            if (node.Tags == null) node.Tags = new Dictionary<string, string>();
            if (node.Labels == null) node.Labels = new List<string>();
            return node;
        }

        private static async Task<GraphNode> RequireEditableNodeAsync(IGraphRepository graph, string nodeId, CancellationToken token)
        {
            GraphNode node = await RequireNodeAsync(graph, nodeId, token).ConfigureAwait(false);
            if (SystemNodeTypes.Contains(node.NodeType ?? String.Empty))
            {
                throw new GraphCurationException(409, "SystemNode", node.NodeType + " nodes are maintained by ingestion and cannot be edited.");
            }
            return node;
        }

        private static async Task<GraphEdge> RequireEditableEdgeAsync(IGraphRepository graph, string edgeId, CancellationToken token)
        {
            if (String.IsNullOrWhiteSpace(edgeId)) throw new GraphCurationException(404, "NotFound", "Relationship not found.");
            GraphEdge? edge = await graph.ReadEdgeAsync(edgeId, token).ConfigureAwait(false);
            if (edge == null) throw new GraphCurationException(404, "NotFound", "Relationship not found.");
            if (StructuralEdgeTypes.Contains(edge.EdgeType ?? String.Empty))
            {
                throw new GraphCurationException(409, "SystemEdge", edge.EdgeType + " relationships are maintained by ingestion and cannot be edited.");
            }
            if (edge.Tags == null) edge.Tags = new Dictionary<string, string>();
            return edge;
        }

        private static async Task<string> RequireEdgeSubjectAsync(IGraphRepository graph, GraphEdge edge, CancellationToken token)
        {
            GraphNode from = await RequireNodeAsync(graph, edge.FromNodeId, token).ConfigureAwait(false);
            return TagValue(from.Tags, Ontology.TagSubjectId)!;
        }

        private static string RequireNodeType(string? value)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new GraphCurationException(400, "BadRequest", "nodeType is required.");
            string nodeType = Ontology.CanonicalNodeType(value);
            if (nodeType.Length > MaxKeyLength) throw new GraphCurationException(400, "BadRequest", "nodeType is longer than " + MaxKeyLength + " characters.");
            if (SystemNodeTypes.Contains(nodeType)) throw new GraphCurationException(400, "SystemNode", nodeType + " nodes are created by ingestion, not by hand.");
            return nodeType;
        }

        private static string RequireEdgeType(string? value)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new GraphCurationException(400, "BadRequest", "edgeType is required.");
            string edgeType = Ontology.CanonicalEdgeType(value);
            if (edgeType.Length > MaxKeyLength) throw new GraphCurationException(400, "BadRequest", "edgeType is longer than " + MaxKeyLength + " characters.");
            if (StructuralEdgeTypes.Contains(edgeType)) throw new GraphCurationException(400, "SystemEdge", edgeType + " relationships are created by ingestion, not by hand.");
            return edgeType;
        }

        private static string RequireName(string? value)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new GraphCurationException(400, "BadRequest", "name is required.");
            string name = value.Trim();
            if (name.Length > MaxNameLength) throw new GraphCurationException(400, "BadRequest", "name is longer than " + MaxNameLength + " characters.");
            return name;
        }

        private static string? OptionalKey(string? value, string field)
        {
            if (String.IsNullOrWhiteSpace(value)) return null;
            string key = value.Trim();
            if (key.Length > MaxKeyLength) throw new GraphCurationException(400, "BadRequest", field + " is longer than " + MaxKeyLength + " characters.");
            return key;
        }

        private static void ValidateContent(string? content)
        {
            if (content != null && content.Length > MaxContentLength)
            {
                throw new GraphCurationException(400, "BadRequest", "content is longer than " + MaxContentLength + " characters.");
            }
        }

        private static string? ValidateBound(string? value, string field)
        {
            if (String.IsNullOrWhiteSpace(value)) return null;
            string? normalized = TemporalPeriod.Normalize(value);
            if (normalized == null) throw new GraphCurationException(400, "BadRequest", field + " must be a date: YYYY, YYYY-MM, or YYYY-MM-DD.");
            return normalized;
        }

        private static TemporalPeriod ValidatePeriod(string? validFrom, string? validTo)
        {
            TemporalPeriod period = TemporalPeriod.FromBounds(validFrom, validTo);
            if (period.Start.HasValue && period.End.HasValue && period.Start.Value > period.End.Value)
            {
                throw new GraphCurationException(400, "BadRequest", "validFrom must not be after validTo.");
            }
            return period;
        }

        private static void SetBound(Dictionary<string, string> tags, string key, string? value)
        {
            if (String.IsNullOrEmpty(value)) tags.Remove(key);
            else tags[key] = value!;
        }

        private static double? ValidateConfidence(double? confidence)
        {
            if (!confidence.HasValue) return null;
            if (Double.IsNaN(confidence.Value) || confidence.Value < 0.0 || confidence.Value > 1.0)
            {
                throw new GraphCurationException(400, "BadRequest", "confidence must be between 0 and 1.");
            }
            return confidence.Value;
        }

        private static Dictionary<string, string> ValidateTags(Dictionary<string, string>? tags)
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (tags == null) return result;
            if (tags.Count > MaxTags) throw new GraphCurationException(400, "BadRequest", "At most " + MaxTags + " tags are allowed.");
            foreach (KeyValuePair<string, string> tag in tags)
            {
                if (String.IsNullOrWhiteSpace(tag.Key)) throw new GraphCurationException(400, "BadRequest", "Tag keys cannot be empty.");
                string key = tag.Key.Trim();
                if (IsReservedTagKey(key)) throw new GraphCurationException(400, "ReservedTag", "The tag '" + key + "' is managed by Pneuma and cannot be set.");
                if (key.Length > 128) throw new GraphCurationException(400, "BadRequest", "Tag key '" + key + "' is longer than 128 characters.");
                string value = tag.Value ?? String.Empty;
                if (value.Length > 2048) throw new GraphCurationException(400, "BadRequest", "The value of tag '" + key + "' is longer than 2048 characters.");
                result[key] = value;
            }
            return result;
        }

        private static List<string> BuildLabels(List<string>? labels, string nodeType)
        {
            List<string> result = new List<string> { nodeType };
            if (labels != null)
            {
                foreach (string label in labels)
                {
                    if (String.IsNullOrWhiteSpace(label)) continue;
                    string trimmed = label.Trim();
                    if (trimmed.Length > 256) throw new GraphCurationException(400, "BadRequest", "Label '" + trimmed.Substring(0, 32) + "…' is longer than 256 characters.");
                    if (!result.Contains(trimmed, StringComparer.Ordinal)) result.Add(trimmed);
                }
            }
            if (result.Count > MaxLabels) throw new GraphCurationException(400, "BadRequest", "At most " + MaxLabels + " labels are allowed.");
            return result;
        }

        private static void ReplaceUserTags(Dictionary<string, string> tags, Dictionary<string, string> userTags)
        {
            List<string> remove = tags.Keys.Where(k => !IsReservedTagKey(k)).ToList();
            foreach (string key in remove) tags.Remove(key);
            foreach (KeyValuePair<string, string> tag in userTags) tags[tag.Key] = tag.Value;
        }

        private static void SetConfidence(Dictionary<string, string> tags, double confidence)
        {
            tags[Ontology.TagConfidence] = confidence.ToString("F3", CultureInfo.InvariantCulture);
            tags[Ontology.TagWeight] = confidence.ToString("F4", CultureInfo.InvariantCulture);
        }

        private static void MarkCurated(Dictionary<string, string> tags, GraphCurationActor actor, GraphEdit edit)
        {
            tags[Ontology.TagCurated] = Ontology.CuratedTrue;
            if (!String.IsNullOrEmpty(actor.UserId)) tags[Ontology.TagCuratedBy] = actor.UserId!;
            else tags.Remove(Ontology.TagCuratedBy);
            tags[Ontology.TagCuratedUtc] = edit.CreatedUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            tags[Ontology.TagLastEditId] = edit.Id;
        }

        private static string? TagValue(Dictionary<string, string>? tags, string key)
        {
            if (tags == null) return null;
            return tags.TryGetValue(key, out string? value) && !String.IsNullOrEmpty(value) ? value : null;
        }

        private static GraphEdit NewEdit(GraphCurationActor actor, string subjectId, GraphEntityKindEnum kind, GraphEditOperationEnum operation, string? reason)
        {
            return new GraphEdit
            {
                TenantId = actor.TenantId,
                SubjectId = subjectId,
                EntityKind = kind,
                Operation = operation,
                Reason = String.IsNullOrWhiteSpace(reason) ? null : reason!.Trim(),
                UserId = actor.UserId,
                CreatedUtc = DateTime.UtcNow
            };
        }

        private static GraphNodeSnapshot? ReadNodeSnapshot(string? json)
        {
            if (String.IsNullOrWhiteSpace(json)) return null;
            GraphNodeSnapshot? snapshot = Json.Deserialize<GraphNodeSnapshot>(json!);
            if (snapshot == null || snapshot.Node == null) return null;
            if (snapshot.Node.Tags == null) snapshot.Node.Tags = new Dictionary<string, string>();
            if (snapshot.Node.Labels == null) snapshot.Node.Labels = new List<string>();
            if (snapshot.Edges == null) snapshot.Edges = new List<GraphEdge>();
            return snapshot;
        }

        private static GraphEdge? ReadEdgeSnapshot(string? json)
        {
            if (String.IsNullOrWhiteSpace(json)) return null;
            GraphEdge? edge = Json.Deserialize<GraphEdge>(json!);
            if (edge == null) return null;
            if (edge.Tags == null) edge.Tags = new Dictionary<string, string>();
            return edge;
        }

        private async Task LiftNodeSuppressionsAsync(string tenantId, string subjectId, string nodeType, string canonical, CancellationToken token)
        {
            List<GraphSuppression> all = await _Db.GraphSuppressions.EnumerateBySubjectAsync(tenantId, subjectId, 0, GraphSuppressionSet.MaxSuppressions, token).ConfigureAwait(false);
            foreach (GraphSuppression s in all.Where(s => s.EntityKind == GraphEntityKindEnum.Node
                && String.Equals(s.NodeType, nodeType, StringComparison.OrdinalIgnoreCase)
                && String.Equals(s.CanonicalName, canonical, StringComparison.OrdinalIgnoreCase)))
            {
                await _Db.GraphSuppressions.DeleteAsync(tenantId, s.Id, token).ConfigureAwait(false);
            }
        }

        private async Task LiftEdgeSuppressionsAsync(string tenantId, string subjectId, string fromId, string toId, string edgeType, CancellationToken token)
        {
            List<GraphSuppression> all = await _Db.GraphSuppressions.EnumerateBySubjectAsync(tenantId, subjectId, 0, GraphSuppressionSet.MaxSuppressions, token).ConfigureAwait(false);
            foreach (GraphSuppression s in all.Where(s => s.EntityKind == GraphEntityKindEnum.Edge
                && String.Equals(s.FromNodeId, fromId, StringComparison.Ordinal)
                && String.Equals(s.ToNodeId, toId, StringComparison.Ordinal)
                && String.Equals(s.EdgeType, edgeType, StringComparison.Ordinal)))
            {
                await _Db.GraphSuppressions.DeleteAsync(tenantId, s.Id, token).ConfigureAwait(false);
            }
        }

        private async Task SaveEditAsync(GraphCurationActor actor, GraphEdit edit, string note, CancellationToken token)
        {
            await _Db.GraphEdits.CreateAsync(edit, token).ConfigureAwait(false);
            PneumaMetrics.RecordGraphEdit(String.IsNullOrEmpty(edit.RevertsEditId) ? edit.Operation.ToString() : "Revert", edit.EntityKind.ToString());
            try
            {
                await _Db.Audit.CreateAsync(new AuditRecord
                {
                    EventType = AuditEventTypeEnum.GraphEdit,
                    TenantId = actor.TenantId,
                    UserId = actor.UserId,
                    ResourceId = edit.Id,
                    RequiredResourceType = ResourceTypeEnum.GraphNode,
                    RequiredOperation = edit.Operation == GraphEditOperationEnum.Delete ? OperationTypeEnum.Delete : OperationTypeEnum.Write,
                    HttpMethod = actor.HttpMethod,
                    UrlPath = actor.UrlPath,
                    SourceIp = actor.SourceIp,
                    DenialReason = note + " (" + edit.EntityKind + " " + edit.EntityId + ", subject " + edit.SubjectId + ")" +
                        (String.IsNullOrEmpty(edit.Reason) ? String.Empty : ": " + edit.Reason)
                }, token).ConfigureAwait(false);
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                // Audit is best-effort; the edit record is the authoritative history.
            }
        }

        #endregion
    }
}
