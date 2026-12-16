namespace Pneuma.Core.Ingestion.Stages
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Security.Cryptography;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Graph.Resolution;
    using Pneuma.Core.Ingestion.Enums;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Ingestion.Models;
    using Pneuma.Core.Integrations.Abstractions;
    using Pneuma.Core.Integrations.Models;
    using Pneuma.Core.Models;
    using Pneuma.Core.Observability;

    /// <summary>
    /// Merges the candidate subgraph into the tenant's knowledge graph: creates and links the Source node, does
    /// best-effort entity resolution on the candidate nodes, and materializes a Cell node per non-empty extracted
    /// cell (so retrieval hits can resolve back to a graph node). The resulting per-cell node ids are aligned
    /// one-to-one with the cells for the downstream summarization/chunking steps.
    /// </summary>
    public class GraphMergeStage : IStage
    {
        #region Private-Members

        private readonly StageDependencies _Deps;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the stage.</summary>
        /// <param name="deps">Shared stage dependencies.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="deps"/> is null.</exception>
        public GraphMergeStage(StageDependencies deps)
        {
            _Deps = deps ?? throw new ArgumentNullException(nameof(deps));
        }

        #endregion

        #region Public-Members

        /// <inheritdoc />
        public IngestionStageEnum Stage => IngestionStageEnum.GraphMerge;

        #endregion

        #region Public-Methods

        /// <inheritdoc />
        public async Task ExecuteAsync(StageContext context, CancellationToken token)
        {
            IngestionJob job = context.Job;
            CandidateSubgraph subgraph = context.Subgraph;
            List<ExtractedCell> cells = context.Cells;

            IGraphRepository graph = await _Deps.GraphFactory.ForTenantAsync(job.TenantId, token).ConfigureAwait(false);
            await graph.EnsureGraphAsync(token).ConfigureAwait(false);

            GraphNode source = new GraphNode
            {
                NodeType = Ontology.NodeSource,
                Name = job.SourceUrl,
                CanonicalName = job.SourceUrl,
                Labels = new List<string> { Ontology.NodeSource }
            };
            source.Tags[Ontology.TagTenantId] = job.TenantId;
            source.Tags[Ontology.TagSubjectId] = job.SubjectId;
            source.Tags[Ontology.TagNodeType] = Ontology.NodeSource;
            source.Tags[Ontology.TagAssertedByJob] = job.Id;
            if (context.SourceBytes != null && context.SourceBytes.Length > 0)
            {
                // Tamper-evident provenance: the hash of the bytes as ingested, on both the job record and the Source node,
                // so the stored copy can be re-hashed and compared later.
                job.SourceSha256 = Convert.ToHexString(SHA256.HashData(context.SourceBytes)).ToLowerInvariant();
                source.Tags[Ontology.TagSha256] = job.SourceSha256;
            }
            // Operator-supplied labels/tags also ride on the source graph node for provenance (labels as graph
            // labels, tags as graph tags), guarding the ontology's own reserved tag keys.
            IngestionMetadata.ApplyUserGraphMetadata(source, job);
            GraphNode createdSource = await graph.CreateNodeAsync(source, token).ConfigureAwait(false);

            if (context.Suppressions == null)
            {
                context.Suppressions = await GraphSuppressionSet.LoadAsync(_Deps.Db, job.TenantId, job.SubjectId, token).ConfigureAwait(false);
            }
            SubgraphMerger merger = new SubgraphMerger(graph) { Suppressions = context.Suppressions, UseAliases = _Deps.EntityResolution.Enabled };
            NodeMergeResult nodeMerge = await merger.MergeNodesAsync(subgraph, job.TenantId, job.SubjectId, createdSource.Id, job.Id, token).ConfigureAwait(false);
            await RecordResolutionsAsync(context, nodeMerge, token).ConfigureAwait(false);
            MergeResult merge = new MergeResult
            {
                NodeIds = nodeMerge.NodeIds,
                RefToId = nodeMerge.RefToId,
                SourceNodeId = createdSource.Id
            };
            if (!merge.NodeIds.Contains(createdSource.Id)) merge.NodeIds.Insert(0, createdSource.Id);
            if (nodeMerge.SuppressedCount > 0)
            {
                PneumaMetrics.RecordGraphSuppressedCandidates("Node", nodeMerge.SuppressedCount);
                context.AddWarning(nodeMerge.SuppressedCount + " extracted node(s) skipped because a curator deleted them.");
            }

            // Materialize each cell as a Cell node linked to the source. The list is aligned one-to-one with the
            // input cells (empty string for a cell with no text) so summarization/chunking can look a chunk's
            // originating cell node up by index.
            List<string> cellNodeIds = new List<string>(cells != null ? cells.Count : 0);
            if (cells != null)
            {
                foreach (ExtractedCell cell in cells)
                {
                    token.ThrowIfCancellationRequested();
                    if (String.IsNullOrWhiteSpace(cell.Text))
                    {
                        cellNodeIds.Add(String.Empty);
                        continue;
                    }
                    string cellNodeId = await CreateCellNodeAsync(job, graph, createdSource.Id, cell.Text, token).ConfigureAwait(false);
                    if (String.IsNullOrEmpty(cellNodeId)) job.Completeness.IncrementCellNodesFailed();
                    else job.Completeness.IncrementCellNodesCreated();
                    cellNodeIds.Add(cellNodeId);
                    if (!String.IsNullOrEmpty(cellNodeId)) merge.NodeIds.Add(cellNodeId);
                }
            }
            merge.CellNodeIds = cellNodeIds;
            if (job.Completeness.CellNodesFailed > 0)
            {
                // Chunks of a cell without a node fall back to the Source node, so the text stays searchable; only
                // its cell-level provenance is lost.
                context.AddWarning(job.Completeness.CellNodesFailed.ToString(CultureInfo.InvariantCulture) + " cell node(s) could not be created; their chunks are linked to the source node instead.");
                PneumaMetrics.RecordIngestionPartial("GraphMerge", "cell_node");
            }

            context.Merge = merge;
            job.GraphNodeIds = merge.NodeIds;
            context.Message = "Knowledge-graph insertion complete — inserted/linked " + merge.NodeIds.Count + " node(s), including a cell node per extracted cell.";
        }

        #endregion

        #region Private-Methods

        /// <summary>
        /// Store the entity resolution outcomes now that node ids are known: a queued or Distinct pair records the node created
        /// for its candidate. Rows an earlier attempt of this job wrote (and no person has decided) are replaced. Best-effort.
        /// </summary>
        private async Task RecordResolutionsAsync(StageContext context, NodeMergeResult nodeMerge, CancellationToken token)
        {
            if (!_Deps.EntityResolution.Enabled) return;
            IngestionJob job = context.Job;
            try
            {
                await _Deps.Db.EntityResolutions.DeleteByJobAsync(job.TenantId, job.Id, true, token).ConfigureAwait(false);
                foreach (PendingEntityResolution pending in context.EntityResolutions)
                {
                    EntityResolution record = pending.Record;
                    if (pending.NeedsCreatedNode)
                    {
                        string? createdId;
                        if (String.IsNullOrEmpty(pending.CandidateRef) || !nodeMerge.RefToId.TryGetValue(pending.CandidateRef, out createdId)) continue;
                        // The merge found the matched node after all (another job named it meanwhile): nothing left to review.
                        if (String.Equals(createdId, record.MatchedNodeId, StringComparison.Ordinal)) continue;
                        record.CreatedNodeId = createdId;
                    }
                    record.CreatedUtc = DateTime.UtcNow;
                    record.LastUpdateUtc = record.CreatedUtc;
                    await _Deps.Db.EntityResolutions.CreateAsync(record, token).ConfigureAwait(false);
                    PneumaMetrics.RecordEntityResolution(record.Method.ToString(), record.Decision.ToString());
                }
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                _Deps.Logging.Warn("[GraphMergeStage] could not record entity resolution outcomes: " + e.Message);
                context.AddWarning("Entity resolution outcomes could not be recorded (" + e.Message + "); the review queue may be incomplete.");
            }
        }

        private async Task<string> CreateCellNodeAsync(IngestionJob job, IGraphRepository graph, string sourceNodeId, string text, CancellationToken token)
        {
            try
            {
                // A Cell node is the graph's unit of source content: it holds the cell's extracted text and links
                // to its source. Its finer-grained chunks are not graph nodes — they live only in RecallDB and
                // point back here via litegraphNodeId.
                GraphNode cellNode = new GraphNode
                {
                    NodeType = Ontology.NodeCell,
                    Name = text.Length > 80 ? text.Substring(0, 80) : text,
                    Content = text,
                    Labels = new List<string> { Ontology.NodeCell }
                };
                cellNode.Tags[Ontology.TagTenantId] = job.TenantId;
                cellNode.Tags[Ontology.TagSubjectId] = job.SubjectId;
                cellNode.Tags[Ontology.TagNodeType] = Ontology.NodeCell;
                cellNode.Tags[Ontology.TagAssertedByJob] = job.Id;
                if (!String.IsNullOrEmpty(sourceNodeId)) cellNode.Tags[Ontology.TagSourceId] = sourceNodeId;

                GraphNode created = await graph.CreateNodeAsync(cellNode, token).ConfigureAwait(false);
                if (!String.IsNullOrEmpty(created.Id) && !String.IsNullOrEmpty(sourceNodeId))
                {
                    GraphEdge edge = new GraphEdge
                    {
                        FromNodeId = sourceNodeId,
                        ToNodeId = created.Id,
                        EdgeType = Ontology.EdgeHasCell
                    };
                    edge.Tags[Ontology.TagAssertedByJob] = job.Id;
                    await graph.CreateEdgeAsync(edge, token).ConfigureAwait(false);
                }
                return created.Id;
            }
            catch (Exception exception)
            {
                _Deps.Logging.Warn("[GraphMergeStage] cell node creation failed: " + exception.Message);
                return String.Empty;
            }
        }

        #endregion
    }
}
