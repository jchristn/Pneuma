namespace Pneuma.Core.Ingestion.Stages
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Ingestion.Enums;
    using Pneuma.Core.Ingestion.Models;
    using Pneuma.Core.Ingestion.Prompts;
    using Pneuma.Core.Integrations;
    using Pneuma.Core.Integrations.Models;
    using Pneuma.Core.Observability;

    /// <summary>
    /// Summarizes each substantive cell, several cells per model call (the ingestion's SummarizationBatchSize), with bounded
    /// per-job concurrency over the batches. Short fragments (below the effective minimum cell length) are skipped so a
    /// large document does not fire a model call per trivial cell; a cell the batched reply does not validly summarize is
    /// summarized on its own; a single cell's failure is logged and skipped (non-fatal) while cancellation still propagates.
    /// </summary>
    public class SummarizationStage : IStage
    {
        #region Private-Members

        private readonly StageDependencies _Deps;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the stage.</summary>
        /// <param name="deps">Shared stage dependencies.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="deps"/> is null.</exception>
        public SummarizationStage(StageDependencies deps)
        {
            _Deps = deps ?? throw new ArgumentNullException(nameof(deps));
        }

        #endregion

        #region Public-Members

        /// <inheritdoc />
        public IngestionStageEnum Stage => IngestionStageEnum.Summarization;

        #endregion

        #region Public-Methods

        /// <inheritdoc />
        public async Task ExecuteAsync(StageContext context, CancellationToken token)
        {
            IngestionJob job = context.Job;
            if (!context.UsesModel)
            {
                context.Message = "Summarization skipped: the source is mapped without a model.";
                return;
            }
            List<ExtractedCell> cells = context.Cells;
            List<string> cellNodeIds = context.Merge.CellNodeIds;

            ResolvedPrompt summarizeResolved = await new PromptResolver(_Deps.Db).ResolveAsync(job.TenantId, job.SubjectId, "cell.summarize", null, token).ConfigureAwait(false);
            string? summarizationPrompt = String.IsNullOrWhiteSpace(summarizeResolved.EffectiveContent) ? null : summarizeResolved.EffectiveContent;

            // Effective per-subject tuning (subject override falling back to the system default).
            int minCellLength = _Deps.Concurrency.EffectiveSummarizationMinCellLength(job.SubjectId);
            int summarizationConcurrency = _Deps.Concurrency.EffectiveSummarizationConcurrency(job.SubjectId);

            // Only summarize cells with enough substance to be worth a model call — short fragments (headings,
            // captions, single list items) are skipped so a large document does not fire a model call per trivial cell.
            List<int> targets = new List<int>();
            for (int i = 0; i < cells.Count; i++)
            {
                string? text = cells[i]?.Text;
                if (!String.IsNullOrWhiteSpace(text) && text!.Trim().Length >= minCellLength) targets.Add(i);
            }

            List<CellSummary> summaries = new List<CellSummary>();
            job.Completeness.SummariesAttempted = targets.Count;
            string? firstSummaryError = null;
            if (targets.Count > 0)
            {
                // Several cells per model call (SummarizationBatchSize, and at most SummaryBatching.MaxBatchCharacters of text),
                // with bounded per-job concurrency over the batches (Task.WhenAll gated by a semaphore). A cell whose summary
                // fails is non-fatal — logged, counted, and skipped — so one bad cell cannot thrash the whole job; cancellation
                // still propagates.
                List<string> targetTexts = new List<string>(targets.Count);
                foreach (int cellIndex in targets) targetTexts.Add(cells[cellIndex].Text);
                List<List<int>> batches = SummaryBatching.Plan(targetTexts, _Deps.SummarizationBatchSize, SummaryBatching.MaxBatchCharacters);

                CellSummary?[] produced = new CellSummary?[targets.Count];
                using (SemaphoreSlim gate = new SemaphoreSlim(summarizationConcurrency, summarizationConcurrency))
                {
                    List<Task> tasks = new List<Task>(batches.Count);
                    foreach (List<int> batch in batches)
                    {
                        List<int> slots = batch;
                        tasks.Add(Task.Run(async () =>
                        {
                            await gate.WaitAsync(token).ConfigureAwait(false);
                            try
                            {
                                List<string> texts = new List<string>(slots.Count);
                                foreach (int slot in slots) texts.Add(targetTexts[slot]);
                                List<SummaryResult> results;
                                try
                                {
                                    results = await _Deps.Processor.SummarizeBatchAsync(texts, summarizationPrompt, job.CompletionEndpointId, token).ConfigureAwait(false);
                                }
                                catch (OperationCanceledException)
                                {
                                    throw;
                                }
                                catch (Exception e)
                                {
                                    // The whole batch failed: each of its cells counts as a failed summary, as a per-cell failure would.
                                    results = new List<SummaryResult>(slots.Count);
                                    foreach (int slot in slots) results.Add(new SummaryResult { Error = e.Message });
                                }

                                for (int k = 0; k < slots.Count; k++)
                                {
                                    int resultIndex = slots[k];
                                    int cellIndex = targets[resultIndex];
                                    SummaryResult? result = k < results.Count ? results[k] : null;
                                    if (result == null) continue;
                                    if (result.Error != null)
                                    {
                                        _Deps.Logging.Warn("[SummarizationStage] summarization of a cell failed (skipped): " + result.Error);
                                        job.Completeness.IncrementSummariesFailed();
                                        Interlocked.CompareExchange(ref firstSummaryError, result.Error, null);
                                        continue;
                                    }
                                    if (!String.IsNullOrWhiteSpace(result.Summary))
                                    {
                                        produced[resultIndex] = new CellSummary
                                        {
                                            CellNodeId = (cellNodeIds != null && cellIndex < cellNodeIds.Count) ? cellNodeIds[cellIndex] : String.Empty,
                                            Text = result.Summary
                                        };
                                    }
                                }
                            }
                            finally
                            {
                                gate.Release();
                            }
                        }, token));
                    }
                    await Task.WhenAll(tasks).ConfigureAwait(false);
                }

                foreach (CellSummary? summary in produced)
                {
                    if (summary != null) summaries.Add(summary);
                }
            }

            if (job.Completeness.SummariesFailed > 0)
            {
                context.AddWarning(job.Completeness.SummariesFailed.ToString(CultureInfo.InvariantCulture) + " of " + targets.Count.ToString(CultureInfo.InvariantCulture) +
                    " cell summaries failed and were skipped (first error: " + firstSummaryError + ").");
                PneumaMetrics.RecordIngestionPartial("Summarization", "summary");
            }

            context.Summaries = summaries;
            context.Message = "Summarization complete — produced " + summaries.Count + " summary(ies) from " + cells.Count + " cell(s).";
        }

        #endregion
    }
}
