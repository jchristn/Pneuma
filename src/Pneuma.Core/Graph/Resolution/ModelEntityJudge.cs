namespace Pneuma.Core.Graph.Resolution
{
    using System;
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
    /// Asks a subject's completion model whether two entities are the same, with the <c>entity.resolve</c> prompt as the
    /// system prompt, and reads the answer with <see cref="EntityJudgeParser"/>. A failed or unreadable call is unsure.
    /// </summary>
    public class ModelEntityJudge : IEntityJudge
    {
        #region Public-Members

        /// <summary>The seeded content of the <c>entity.resolve</c> prompt, used when the prompt resolves to nothing.</summary>
        public const string DefaultPrompt =
            "You decide whether two names in a knowledge graph refer to the same real-world entity. You are given a mention " +
            "extracted from a document (with what the document says about it) and an entity already in the graph (with its " +
            "other names, description, and related entities). Answer with ONLY a JSON object, no other text: " +
            "{\"same\": \"yes\" | \"no\" | \"unsure\", \"confidence\": a number from 0 to 1, \"reason\": \"one short sentence\"}. " +
            "Say \"yes\" only when the context shows they are the same entity, for example the same person written with a title, " +
            "initials, or life dates, an abbreviation or acronym of the same organization, or a spelling variant. Say \"no\" when " +
            "the context shows they are different, for example two people with similar names, a parent company and a subsidiary, " +
            "or different editions, versions, or generations. Say \"unsure\" when the context is not enough to tell.";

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
        public async Task<EntityJudgeVerdict> JudgeAsync(EntityJudgeRequest request, CancellationToken token = default)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            CompletionClientBase client = ModelClientFactory.Create(_Runner, _ApiKey, _Logging);
            CompletionOptions options = new CompletionOptions
            {
                Temperature = 0.0,
                MaxTokens = 256,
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
                    return EntityJudgeVerdict.Unsure("The model did not answer" + (String.IsNullOrWhiteSpace(response?.Error) ? "." : ": " + response!.Error));
                }
                return EntityJudgeParser.Parse(response.Text);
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
                return EntityJudgeVerdict.Unsure("The model call failed: " + e.Message);
            }
            finally
            {
                sw.Stop();
                PneumaMetrics.RecordIntegration("polyprompt", "entity_resolve", outcome, sw.Elapsed.TotalSeconds);
            }
        }

        #endregion
    }
}
