namespace Pneuma.Core.Ingestion.Stages
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Graph.Resolution;
    using Pneuma.Core.Ingestion.Enums;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Ingestion.Models;
    using Pneuma.Core.Ingestion.Prompts;
    using Pneuma.Core.Integrations.Abstractions;

    /// <summary>
    /// Resolves the canonicalized candidate entities to the subject's existing nodes before the graph merge: by alias, by name
    /// similarity, and, for names that are similar but not certainly the same, by asking the subject's model in batched
    /// multiple-choice calls which of their best matches each one is, if any. A candidate
    /// resolved to an existing node carries that node's id into the graph merge; doubtful pairs are queued for review, and
    /// pairs judged different are remembered. The stage never fails a job: an error leaves the remaining candidates to the
    /// exact-match merge and adds a warning.
    /// </summary>
    public class EntityResolutionStage : IStage
    {
        #region Private-Members

        private readonly StageDependencies _Deps;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the stage.</summary>
        /// <param name="deps">Shared stage dependencies.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="deps"/> is null.</exception>
        public EntityResolutionStage(StageDependencies deps)
        {
            _Deps = deps ?? throw new ArgumentNullException(nameof(deps));
        }

        #endregion

        #region Public-Members

        /// <inheritdoc />
        public IngestionStageEnum Stage => IngestionStageEnum.EntityResolution;

        #endregion

        #region Public-Methods

        /// <inheritdoc />
        public async Task ExecuteAsync(StageContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            context.EntityResolutions = new List<PendingEntityResolution>();
            EntityResolutionSettings settings = _Deps.EntityResolution;
            if (!settings.Enabled)
            {
                context.Message = "Entity resolution is off; extracted entities resolve by exact canonical name only.";
                return;
            }
            if (context.Subgraph.Nodes.Count == 0)
            {
                context.Message = "Entity resolution complete — no extracted entities to resolve.";
                return;
            }

            IngestionJob job = context.Job;
            try
            {
                IGraphRepository graph = await _Deps.GraphFactory.ForTenantAsync(job.TenantId, token).ConfigureAwait(false);
                if (context.Suppressions == null)
                {
                    context.Suppressions = await GraphSuppressionSet.LoadAsync(_Deps.Db, job.TenantId, job.SubjectId, token).ConfigureAwait(false);
                }
                IEntityJudge? judge = await JudgeAsync(context, settings, token).ConfigureAwait(false);
                EntityResolver resolver = new EntityResolver(graph, _Deps.Db, settings, judge);
                EntityResolutionOutcome outcome = await resolver.ResolveAsync(context.Subgraph, job.TenantId, job.SubjectId, job.Id, context.Cells, context.Suppressions, token).ConfigureAwait(false);
                context.EntityResolutions = outcome.Pending;

                int resolved = outcome.Alias + outcome.Similarity + outcome.Model;
                context.Message = "Entity resolution complete — " + outcome.Exact + " exact match(es); resolved " + resolved + " name variant(s) to existing entities (" +
                    outcome.Alias + " by alias, " + outcome.Similarity + " by name similarity, " + outcome.Model + " confirmed by the model); " +
                    outcome.WithinJob + " folded within the document; " + outcome.Review + " queued for review; " + outcome.Distinct + " judged different; " +
                    outcome.New + " new; " + outcome.ModelCalls + " model call(s).";
                if (outcome.Review > 0)
                {
                    context.AddWarning(outcome.Review + " possible duplicate entit" + (outcome.Review == 1 ? "y was" : "ies were") + " created as new and queued for review (see the subject's entity resolution queue).");
                }
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                _Deps.Logging.Warn("[EntityResolutionStage] entity resolution failed for job " + job.Id + ": " + e.Message);
                context.AddWarning("Entity resolution did not complete (" + e.Message + "); unresolved entities were merged by exact canonical name.");
                context.Message = "Entity resolution skipped after an error; entities resolve by exact canonical name.";
            }
        }

        #endregion

        #region Private-Methods

        private async Task<IEntityJudge?> JudgeAsync(StageContext context, EntityResolutionSettings settings, CancellationToken token)
        {
            if (!settings.UseModel || settings.MaxModelCallsPerJob == 0) return null;
            if (!context.UsesModel) return null;
            if (_Deps.EntityJudge != null) return _Deps.EntityJudge;
            if (context.Classification == null || context.Classification.Runner == null) return null;

            string? prompt = null;
            try
            {
                ResolvedPrompt resolved = await new PromptResolver(_Deps.Db).ResolveAsync(context.Job.TenantId, context.Job.SubjectId, ModelEntityJudge.PromptKey, null, token).ConfigureAwait(false);
                prompt = resolved.EffectiveContent;
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                _Deps.Logging.Warn("[EntityResolutionStage] could not resolve the " + ModelEntityJudge.PromptKey + " prompt; using the default: " + e.Message);
            }
            return new ModelEntityJudge(context.Classification.Runner, context.Classification.ApiKey, prompt, _Deps.Logging);
        }

        #endregion
    }
}
