namespace Pneuma.Core.Ingestion.Stages
{
    using System;
    using System.Globalization;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Ingestion.Enums;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Ingestion.Models;
    using Pneuma.Core.Models;

    /// <summary>
    /// Fetches the source bytes for the job's URL, persists them as the source artifact, and performs
    /// re-ingestion delta detection: if the fetched bytes are byte-for-byte identical to what the link last
    /// ingested successfully (matching content hash), the job can be completed immediately without re-running
    /// the expensive downstream stages. Sets <see cref="StageContext.CompleteEarly"/> in that case.
    /// </summary>
    public class ContentRetrievalStage : IStage
    {
        #region Private-Members

        private readonly StageDependencies _Deps;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the stage.</summary>
        /// <param name="deps">Shared stage dependencies.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="deps"/> is null.</exception>
        public ContentRetrievalStage(StageDependencies deps)
        {
            _Deps = deps ?? throw new ArgumentNullException(nameof(deps));
        }

        #endregion

        #region Public-Members

        /// <inheritdoc />
        public IngestionStageEnum Stage => IngestionStageEnum.ContentRetrieval;

        #endregion

        #region Public-Methods

        /// <inheritdoc />
        public async Task ExecuteAsync(StageContext context, CancellationToken token)
        {
            IngestionJob job = context.Job;

            // Content comes from where the link says: a URL (through the fetch-safety policy), pushed content in the blob
            // store, or a crawl plan's crawler.
            SubjectLink? existingLink = await _Deps.Db.SubjectLinks.ReadAsync(job.TenantId, job.LinkId, token).ConfigureAwait(false);
            ResolvedContent resolved = await _Deps.Resolver.ResolveAsync(existingLink, job.SourceUrl, token).ConfigureAwait(false);
            byte[] data = resolved.Bytes;
            context.SourceBytes = data;
            context.DeclaredDocumentType = resolved.DeclaredDocumentType;
            context.Facts = resolved.Facts;
            context.UsesModel = resolved.UsesModel;
            await _Deps.Journal.TryStoreAsync("source", () => _Deps.Artifacts.PutSourceAsync(job.LinkId, data, existingLink?.ContentType, token), token).ConfigureAwait(false);

            // Delta detection: hash the fetched bytes and, if identical to what the link last ingested successfully,
            // signal the orchestrator to complete immediately and skip the expensive downstream work. Re-processing
            // identical content is deterministic, so skipping is safe. This keys on the link having been ingested
            // before (it has a live version and a hash), not on its status: the link is Processing while its job runs,
            // and refreshes and crawls set it to Submitted first. A manual re-ingest clears the hash to force a full run.
            context.ContentHash = ComputeContentHash(data);
            if (context.Facts != null) context.ContentHash = StructuredFingerprint.Combine(context.ContentHash, context.Facts, context.UsesModel);
            if (existingLink != null
                && existingLink.LastIngestedUtc.HasValue
                && !String.IsNullOrEmpty(existingLink.ContentHash)
                && String.Equals(existingLink.ContentHash, context.ContentHash, StringComparison.Ordinal))
            {
                context.CompleteEarly = true;
            }

            context.Message = "Content retrieval complete — fetched " + data.Length + " byte(s) from " + job.SourceUrl + ".";
        }

        #endregion

        #region Private-Methods

        private static string ComputeContentHash(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(data ?? Array.Empty<byte>());
                StringBuilder builder = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) builder.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return builder.ToString();
            }
        }

        #endregion
    }
}
