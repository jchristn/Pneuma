namespace Test.Shared.Support
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph.Resolution;

    /// <summary>
    /// An entity judge that answers each mention from a table keyed by the extracted name (or parses a raw reply as the model
    /// judge would), and counts its calls.
    /// </summary>
    public class FakeEntityJudge : IEntityJudge
    {
        private readonly Dictionary<string, EntityJudgeVerdict> _Answers = new Dictionary<string, EntityJudgeVerdict>(StringComparer.OrdinalIgnoreCase);
        private int _Calls = 0;

        /// <summary>Every batch the judge received.</summary>
        public ConcurrentQueue<EntityJudgeBatchRequest> Requests { get; } = new ConcurrentQueue<EntityJudgeBatchRequest>();

        /// <summary>How many times the judge was asked (one per batch).</summary>
        public int Calls { get { return Volatile.Read(ref _Calls); } }

        /// <summary>The answer for names not in the table.</summary>
        public EntityJudgeVerdict Default { get; set; } = EntityJudgeVerdict.Unsure("no answer configured");

        /// <summary>When set, every batch is answered by parsing this text with <see cref="EntityJudgeParser.ParseBatch"/>.</summary>
        public string? RawReply { get; set; } = null;

        /// <summary>When true, every call throws, as a failed model call would.</summary>
        public bool Fail { get; set; } = false;

        /// <summary>Set the answer for an extracted name; a yes picks option A, the best-scoring match.</summary>
        /// <param name="candidateName">The extracted name.</param>
        /// <param name="answer">The answer.</param>
        /// <param name="confidence">The confidence.</param>
        /// <returns>This judge.</returns>
        public FakeEntityJudge Answer(string candidateName, EntityJudgeAnswerEnum answer, double confidence)
        {
            return Answer(candidateName, answer, confidence, answer == EntityJudgeAnswerEnum.Yes ? "A" : null);
        }

        /// <summary>Set the answer for an extracted name, naming the chosen option for a yes.</summary>
        /// <param name="candidateName">The extracted name.</param>
        /// <param name="answer">The answer.</param>
        /// <param name="confidence">The confidence.</param>
        /// <param name="option">The chosen option's label for a yes.</param>
        /// <returns>This judge.</returns>
        public FakeEntityJudge Answer(string candidateName, EntityJudgeAnswerEnum answer, double confidence, string? option)
        {
            _Answers[candidateName] = new EntityJudgeVerdict { Answer = answer, Option = option, Confidence = confidence, Reason = "fake " + answer };
            return this;
        }

        /// <inheritdoc />
        public Task<List<EntityJudgeVerdict>> JudgeBatchAsync(EntityJudgeBatchRequest request, CancellationToken token = default)
        {
            Interlocked.Increment(ref _Calls);
            Requests.Enqueue(request);
            if (Fail) throw new InvalidOperationException("simulated model failure");
            if (RawReply != null) return Task.FromResult(EntityJudgeParser.ParseBatch(RawReply, request));

            List<EntityJudgeVerdict> verdicts = new List<EntityJudgeVerdict>();
            foreach (EntityJudgeMention mention in request.Mentions)
            {
                verdicts.Add(_Answers.TryGetValue(mention.CandidateName, out EntityJudgeVerdict? verdict) ? verdict : Default);
            }
            return Task.FromResult(verdicts);
        }
    }
}
