namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Integrations;
    using Pneuma.Core.Models;
    using Pneuma.Core.Observability;
    using PolyPrompt.Clients;
    using PolyPrompt.Models;
    using SyslogLogging;

    /// <summary>
    /// Asks a subject's completion model, in one call per batch, which existing node (if any) each extracted mention is,
    /// with the <c>entity.resolve</c> prompt as the system prompt, and reads the answers with
    /// <see cref="EntityJudgeParser.ParseBatch"/>. A failed call makes every mention of the batch unsure; an unreadable
    /// entry makes only its mention unsure.
    /// </summary>
    public class ModelEntityJudge : IEntityJudge
    {
        #region Public-Members

        /// <summary>The seeded content of the <c>entity.resolve</c> prompt, used when the prompt resolves to nothing.</summary>
        public const string DefaultPrompt =
            "You decide whether names extracted from a document refer to entities already in a knowledge graph, which is to say " +
            "whether they are the same real-world entity. You are given numbered mentions. Each mention has its name, its type, " +
            "and an excerpt of what the document says about it, followed by a few lettered options: entities already in the " +
            "graph, each with its type, other names, description, and related entities. For each mention, choose the option " +
            "that is the same entity, answer \"none\" when the context shows it is none of the options, or \"unsure\" when the " +
            "context is not enough to tell. Answer with ONLY a JSON array, no other text, with one object per mention: " +
            "[{\"mention\": 1, \"choice\": \"A\" | \"B\" | \"none\" | \"unsure\", \"confidence\": a number from 0 to 1, " +
            "\"reason\": \"one short sentence\"}]. Choose an option only when the context shows it is the same entity, for " +
            "example the same person written with a title, initials, or life dates, an abbreviation or acronym of the same " +
            "organization, or a spelling variant. Answer \"none\" when the context shows the mention differs from every option, " +
            "for example two people with similar names, a parent company and a subsidiary, or different editions, versions, or " +
            "generations. Judge each mention on its own.";

        /// <summary>
        /// The <c>entity.resolve</c> prompt seeded before the judge took mentions in batches (one yes/no pair per call). A stored
        /// copy equal to this text is replaced with <see cref="DefaultPrompt"/> on boot; an edited copy is left alone.
        /// </summary>
        public const string PreviousPrompt =
            "You decide whether two names in a knowledge graph refer to the same real-world entity. You are given a mention " +
            "extracted from a document (with what the document says about it) and an entity already in the graph (with its " +
            "other names, description, and related entities). Answer with ONLY a JSON object, no other text: " +
            "{\"same\": \"yes\" | \"no\" | \"unsure\", \"confidence\": a number from 0 to 1, \"reason\": \"one short sentence\"}. " +
            "Say \"yes\" only when the context shows they are the same entity, for example the same person written with a title, " +
            "initials, or life dates, an abbreviation or acronym of the same organization, or a spelling variant. Say \"no\" when " +
            "the context shows they are different, for example two people with similar names, a parent company and a subsidiary, " +
            "or different editions, versions, or generations. Say \"unsure\" when the context is not enough to tell.";

        /// <summary>The output tokens allowed for a batch: a base plus this many per mention.</summary>
        public const int MaxTokensPerMention = 96;

        /// <summary>The output tokens allowed for any batch, whatever its size.</summary>
        public const int MaxTokensPerCall = 4096;

        /// <summary>The prompt key.</summary>
        public const string PromptKey = "entity.resolve";

        #endregion

        #region Private-Members

        private readonly ModelRunner _Runner;
        private readonly string? _ApiKey;
        private readonly string _SystemPrompt;
        private readonly LoggingModule _Logging;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the judge.</summary>
        /// <param name="runner">The completion model runner.</param>
        /// <param name="apiKey">The runner's decrypted API key, if any.</param>
        /// <param name="systemPrompt">The resolved <c>entity.resolve</c> prompt; blank uses <see cref="DefaultPrompt"/>.</param>
        /// <param name="logging">Logging module.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="runner"/> or <paramref name="logging"/> is null.</exception>
        public ModelEntityJudge(ModelRunner runner, string? apiKey, string? systemPrompt, LoggingModule logging)
        {
            _Runner = runner ?? throw new ArgumentNullException(nameof(runner));
            _Logging = logging ?? throw new ArgumentNullException(nameof(logging));
            _ApiKey = apiKey;
            _SystemPrompt = String.IsNullOrWhiteSpace(systemPrompt) ? DefaultPrompt : systemPrompt!;
        }

        #endregion

        #region Public-Methods

        /// <inheritdoc />
        public async Task<List<EntityJudgeVerdict>> JudgeBatchAsync(EntityJudgeBatchRequest request, CancellationToken token = default)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (request.Mentions.Count == 0) return new List<EntityJudgeVerdict>();

            CompletionClientBase client = ModelClientFactory.Create(_Runner, _ApiKey, _Logging);
            CompletionOptions options = new CompletionOptions
            {
                Temperature = 0.0,
                MaxTokens = MaxTokensFor(request.Mentions.Count),
                SystemPrompt = _SystemPrompt
            };

            Stopwatch sw = Stopwatch.StartNew();
            string outcome = "ok";
            try
            {
                ChatResponse response = await client.ChatAsync(request.ToUserPrompt(), options, token).ConfigureAwait(false);
                if (response == null || !response.Success || String.IsNullOrWhiteSpace(response.Text))
                {
                    outcome = "error";
                    return AllUnsure(request, "The model did not answer" + (String.IsNullOrWhiteSpace(response?.Error) ? "." : ": " + response!.Error));
                }
                return EntityJudgeParser.ParseBatch(response.Text, request);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                outcome = "cancelled";
                throw;
            }
            catch (Exception e)
            {
                outcome = "error";
                _Logging.Warn("[ModelEntityJudge] model call failed: " + e.Message);
                return AllUnsure(request, "The model call failed: " + e.Message);
            }
            finally
            {
                sw.Stop();
                PneumaMetrics.RecordIntegration("polyprompt", "entity_resolve", outcome, sw.Elapsed.TotalSeconds);
            }
        }

        /// <summary>The output token budget for a batch of a given size.</summary>
        /// <param name="mentions">The number of mentions in the batch.</param>
        /// <returns>The budget: 128 plus <see cref="MaxTokensPerMention"/> per mention, at most <see cref="MaxTokensPerCall"/>.</returns>
        public static int MaxTokensFor(int mentions)
        {
            return Math.Min(MaxTokensPerCall, 128 + MaxTokensPerMention * Math.Max(1, mentions));
        }

        #endregion

        #region Private-Methods

        private static List<EntityJudgeVerdict> AllUnsure(EntityJudgeBatchRequest request, string reason)
        {
            List<EntityJudgeVerdict> verdicts = new List<EntityJudgeVerdict>(request.Mentions.Count);
            for (int i = 0; i < request.Mentions.Count; i++) verdicts.Add(EntityJudgeVerdict.Unsure(reason));
            return verdicts;
        }

        #endregion
    }
}
