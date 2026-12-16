namespace Test.Shared.Support
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph.Resolution;

    /// <summary>An entity judge that answers from a table keyed by the extracted name, and counts its calls.</summary>
    public class FakeEntityJudge : IEntityJudge
    {
        private readonly Dictionary<string, EntityJudgeVerdict> _Answers = new Dictionary<string, EntityJudgeVerdict>(StringComparer.OrdinalIgnoreCase);
        private int _Calls = 0;

        /// <summary>Every request the judge received.</summary>
        public ConcurrentQueue<EntityJudgeRequest> Requests { get; } = new ConcurrentQueue<EntityJudgeRequest>();

        /// <summary>How many times the judge was asked.</summary>
        public int Calls { get { return Volatile.Read(ref _Calls); } }

        /// <summary>The answer for names not in the table.</summary>
        public EntityJudgeVerdict Default { get; set; } = EntityJudgeVerdict.Unsure("no answer configured");

        /// <summary>Set the answer for an extracted name.</summary>
        /// <param name="candidateName">The extracted name.</param>
        /// <param name="answer">The answer.</param>
        /// <param name="confidence">The confidence.</param>
        /// <returns>This judge.</returns>
        public FakeEntityJudge Answer(string candidateName, EntityJudgeAnswerEnum answer, double confidence)
        {
            _Answers[candidateName] = new EntityJudgeVerdict { Answer = answer, Confidence = confidence, Reason = "fake " + answer };
            return this;
        }

        /// <inheritdoc />
        public Task<EntityJudgeVerdict> JudgeAsync(EntityJudgeRequest request, CancellationToken token = default)
        {
            Interlocked.Increment(ref _Calls);
            Requests.Enqueue(request);
            return Task.FromResult(_Answers.TryGetValue(request.CandidateName, out EntityJudgeVerdict? verdict) ? verdict : Default);
        }
    }
}
