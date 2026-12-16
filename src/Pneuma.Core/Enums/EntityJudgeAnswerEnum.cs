namespace Pneuma.Core.Enums
{
    using System.Text.Json.Serialization;

    /// <summary>A model's answer to "are these the same entity".</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum EntityJudgeAnswerEnum
    {
        /// <summary>The model could not tell, or its answer could not be read.</summary>
        Unsure,
        /// <summary>The same entity.</summary>
        Yes,
        /// <summary>Different entities.</summary>
        No
    }
}
