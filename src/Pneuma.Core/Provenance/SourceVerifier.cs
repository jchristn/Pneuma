namespace Pneuma.Core.Provenance
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Ingestion.Enums;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Ingestion.Models;
    using Pneuma.Core.Integrations.Abstractions;
    using Pneuma.Core.Observability;
    using Pneuma.Core.Storage;

    /// <summary>
    /// Re-hashes the stored copy of each source a subject ingested and compares it with the SHA-256 recorded on the job and
    /// on the graph Source node.
    /// </summary>
    public class SourceVerifier
    {
        #region Private-Members

        private readonly DatabaseDriverBase _Db;
        private readonly IBlobStore _Blobs;
        private readonly IGraphRepositoryFactory _GraphFactory;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the verifier.</summary>
        /// <param name="db">Database driver.</param>
        /// <param name="blobs">Blob store holding source copies.</param>
        /// <param name="graphFactory">Per-tenant graph repository factory.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public SourceVerifier(DatabaseDriverBase db, IBlobStore blobs, IGraphRepositoryFactory graphFactory)
        {
            _Db = db ?? throw new ArgumentNullException(nameof(db));
            _Blobs = blobs ?? throw new ArgumentNullException(nameof(blobs));
            _GraphFactory = graphFactory ?? throw new ArgumentNullException(nameof(graphFactory));
        }

        #endregion

        #region Public-Methods

        /// <summary>Verify one page of a subject's completed jobs, newest first.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="skip">Jobs to skip.</param>
        /// <param name="maxResults">Jobs to verify (1 to 500).</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The report for the page.</returns>
        public async Task<SourceVerificationReport> VerifySubjectAsync(string tenantId, string subjectId, int skip, int maxResults, CancellationToken token = default)
        {
            if (String.IsNullOrWhiteSpace(tenantId)) throw new ArgumentNullException(nameof(tenantId));
            if (String.IsNullOrWhiteSpace(subjectId)) throw new ArgumentNullException(nameof(subjectId));
            int page = Math.Clamp(maxResults, 1, 500);
            int offset = Math.Max(0, skip);

            List<IngestionJob> jobs = (await _Db.IngestionJobs.EnumerateAsync(tenantId, IngestionStatusEnum.Completed, token).ConfigureAwait(false))
                .Where(j => String.Equals(j.SubjectId, subjectId, StringComparison.Ordinal))
                .OrderByDescending(j => j.CompletedUtc ?? j.CreatedUtc)
                .ThenByDescending(j => j.Id, StringComparer.Ordinal)
                .ToList();

            SourceVerificationReport report = new SourceVerificationReport
            {
                SubjectId = subjectId,
                Skip = offset,
                MaxResults = page,
                TotalRecords = jobs.Count
            };

            IGraphRepository graph = await _GraphFactory.ForTenantAsync(tenantId, token).ConfigureAwait(false);
            foreach (IngestionJob job in jobs.Skip(offset).Take(page))
            {
                token.ThrowIfCancellationRequested();
                SourceVerificationResult result = await VerifyJobAsync(graph, job, token).ConfigureAwait(false);
                report.Results.Add(result);
                report.Checked++;
                switch (result.Status)
                {
                    case ProvenanceStatusEnum.Match: report.Matched++; break;
                    case ProvenanceStatusEnum.Mismatch: report.Mismatched++; break;
                    case ProvenanceStatusEnum.NotRecorded: report.NotRecorded++; break;
                    default: report.Missing++; break;
                }
            }

            report.EndOfResults = offset + report.Checked >= jobs.Count;
            foreach (IGrouping<ProvenanceStatusEnum, SourceVerificationResult> group in report.Results.GroupBy(r => r.Status))
            {
                PneumaMetrics.RecordProvenanceVerifications(group.Key.ToString(), group.Count());
            }
            return report;
        }

        /// <summary>Verify one job's source.</summary>
        /// <param name="graph">The tenant's graph repository.</param>
        /// <param name="job">The job.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The result.</returns>
        public async Task<SourceVerificationResult> VerifyJobAsync(IGraphRepository graph, IngestionJob job, CancellationToken token = default)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            if (job == null) throw new ArgumentNullException(nameof(job));

            SourceVerificationResult result = new SourceVerificationResult
            {
                JobId = job.Id,
                LinkId = job.LinkId,
                SourceUrl = job.SourceUrl,
                RecordedSha256 = job.SourceSha256
            };

            Dictionary<string, string> tags = new Dictionary<string, string>
            {
                { Ontology.TagAssertedByJob, job.Id },
                { Ontology.TagNodeType, Ontology.NodeSource }
            };
            List<GraphNode> sources = await graph.SearchNodesByTagsAsync(tags, 1, token).ConfigureAwait(false);
            GraphNode? source = sources.FirstOrDefault();
            if (source != null)
            {
                result.SourceNodeId = source.Id;
                if (source.Tags != null && source.Tags.TryGetValue(Ontology.TagSha256, out string? graphHash)) result.GraphSha256 = graphHash;
            }

            if (!String.IsNullOrEmpty(job.BlobKey))
            {
                byte[]? bytes = await _Blobs.ReadAsync(job.BlobKey!, token).ConfigureAwait(false);
                if (bytes != null) result.ActualSha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            }

            if (String.IsNullOrEmpty(result.RecordedSha256)) result.Status = ProvenanceStatusEnum.NotRecorded;
            else if (String.IsNullOrEmpty(result.ActualSha256)) result.Status = ProvenanceStatusEnum.MissingBlob;
            else if (String.IsNullOrEmpty(result.GraphSha256)) result.Status = ProvenanceStatusEnum.MissingNode;
            else if (String.Equals(result.RecordedSha256, result.ActualSha256, StringComparison.OrdinalIgnoreCase)
                && String.Equals(result.RecordedSha256, result.GraphSha256, StringComparison.OrdinalIgnoreCase)) result.Status = ProvenanceStatusEnum.Match;
            else result.Status = ProvenanceStatusEnum.Mismatch;

            return result;
        }

        #endregion
    }
}
