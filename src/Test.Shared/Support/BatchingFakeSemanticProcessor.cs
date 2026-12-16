namespace Test.Shared.Support
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Integrations;
    using Pneuma.Core.Integrations.Abstractions;
    using Pneuma.Core.Integrations.Models;

    /// <summary>
    /// A semantic processor that behaves like <see cref="FakeSemanticProcessor"/> but summarizes in batches through
    /// <see cref="SummaryBatching"/>, answering each batch with a well-formed reply, and counts batched and single calls.
    /// Texts containing <see cref="FailMarker"/> are left out of batch replies and fail their single-text call.
    /// </summary>
    public class BatchingFakeSemanticProcessor : ISemanticProcessor
    {
        #region Public-Members

        /// <summary>Texts containing this marker get no batched summary and fail their single-text call.</summary>
        public string FailMarker { get; set; } = "[fail]";

        /// <summary>The most texts per batched call.</summary>
        public int MaxCells { get; set; } = SummaryBatching.MaxBatchCells;

        /// <summary>Batched calls made.</summary>
        public int BatchCalls { get { return Volatile.Read(ref _BatchCalls); } }

        /// <summary>Single-text calls made.</summary>
        public int SingleCalls { get { return Volatile.Read(ref _SingleCalls); } }

        #endregion

        #region Private-Members

        private readonly FakeSemanticProcessor _Inner = new FakeSemanticProcessor();
        private int _BatchCalls = 0;
        private int _SingleCalls = 0;

        #endregion

        #region Public-Methods

        /// <inheritdoc />
        public Task<SemanticProcessResult> ProcessAsync(string text, bool summarize, string? summarizationPrompt = null, string? embeddingEndpointId = null, string? completionEndpointId = null, CancellationToken token = default)
        {
            return _Inner.ProcessAsync(text, summarize, summarizationPrompt, embeddingEndpointId, completionEndpointId, token);
        }

        /// <inheritdoc />
        public Task<string> SummarizeAsync(string text, string? summarizationPrompt = null, string? completionEndpointId = null, CancellationToken token = default)
        {
            Interlocked.Increment(ref _SingleCalls);
            if (text != null && text.Contains(FailMarker, StringComparison.Ordinal)) throw new InvalidOperationException("simulated summarize failure");
            return _Inner.SummarizeAsync(text ?? String.Empty, summarizationPrompt, completionEndpointId, token);
        }

        /// <inheritdoc />
        public Task<List<SummaryResult>> SummarizeBatchAsync(IReadOnlyList<string> texts, string? summarizationPrompt = null, string? completionEndpointId = null, CancellationToken token = default)
        {
            return SummaryBatching.ExecuteAsync(
                texts,
                (batch, ct) =>
                {
                    Interlocked.Increment(ref _BatchCalls);
                    List<SummaryBatchReplyItem> reply = new List<SummaryBatchReplyItem>();
                    for (int i = batch.Count - 1; i >= 0; i--)
                    {
                        if (batch[i].Contains(FailMarker, StringComparison.Ordinal)) continue;
                        reply.Add(new SummaryBatchReplyItem { N = i + 1, Summary = "summary of: " + batch[i] });
                    }
                    return Task.FromResult(JsonSerializer.Serialize(reply));
                },
                (text, ct) => SummarizeAsync(text, summarizationPrompt, completionEndpointId, ct),
                MaxCells,
                SummaryBatching.MaxBatchCharacters,
                null,
                token);
        }

        /// <inheritdoc />
        public Task<List<SemanticChunk>> ChunkAsync(string text, ChunkingOptions? options = null, CancellationToken token = default)
        {
            return _Inner.ChunkAsync(text, options, token);
        }

        /// <inheritdoc />
        public Task<List<List<float>>> EmbedAsync(List<string> texts, string? embeddingEndpointId = null, CancellationToken token = default)
        {
            return _Inner.EmbedAsync(texts, embeddingEndpointId, token);
        }

        #endregion
    }
}
