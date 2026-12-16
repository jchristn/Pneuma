namespace Pneuma.Core.Enums
{
    using System.Text.Json.Serialization;

    /// <summary>A model's answer for one mention: which of its options, if any, is the same entity.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum EntityJudgeAnswerEnum
    {
        /// <summary>The model could not tell, or its answer could not be read.</summary>
        Unsure,
        /// <summary>The same entity as the chosen option.</summary>
        Yes,
        /// <summary>None of the options is the same entity.</summary>
        No
    }
}
