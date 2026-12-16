namespace Pneuma.Core.Graph.Resolution
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Decides, for several extracted mentions at once, which of each mention's options (existing nodes) is the same entity,
    /// if any (a model, or a fake in tests).
    /// </summary>
    public interface IEntityJudge
    {
        /// <summary>Judge a batch of mentions.</summary>
        /// <param name="request">The mentions with their options and context.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>
        /// One verdict per mention, in the order of <see cref="EntityJudgeBatchRequest.Mentions"/>. A verdict of
        /// <see cref="Pneuma.Core.Enums.EntityJudgeAnswerEnum.Yes"/> names the chosen option in
        /// <see cref="EntityJudgeVerdict.Option"/>; <see cref="Pneuma.Core.Enums.EntityJudgeAnswerEnum.No"/> means none of the
        /// options. Implementations return <see cref="Pneuma.Core.Enums.EntityJudgeAnswerEnum.Unsure"/> for a mention whose
        /// answer cannot be read rather than throw.
        /// </returns>
        Task<List<EntityJudgeVerdict>> JudgeBatchAsync(EntityJudgeBatchRequest request, CancellationToken token = default);
    }
}
