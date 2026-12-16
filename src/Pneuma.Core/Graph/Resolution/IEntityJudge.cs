namespace Pneuma.Core.Graph.Resolution
{
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>Decides whether an extracted entity and an existing node are the same entity (a model, or a fake in tests).</summary>
    public interface IEntityJudge
    {
        /// <summary>Judge one pair.</summary>
        /// <param name="request">The two entities with their context.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The verdict. Implementations return <see cref="Pneuma.Core.Enums.EntityJudgeAnswerEnum.Unsure"/> rather than throw when the answer cannot be read.</returns>
        Task<EntityJudgeVerdict> JudgeAsync(EntityJudgeRequest request, CancellationToken token = default);
    }
}
