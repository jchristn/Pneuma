namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using System.Text;

    /// <summary>The two entities a judge compares: an extracted mention and an existing node, each with short context.</summary>
    public class EntityJudgeRequest
    {
        #region Public-Members

        /// <summary>The longest context passed for either side.</summary>
        public const int MaxContextLength = 600;

        /// <summary>The extracted entity's name.</summary>
        public string CandidateName { get; set; } = String.Empty;

        /// <summary>The extracted entity's type.</summary>
        public string CandidateType { get; set; } = String.Empty;

        /// <summary>What the extraction said about the entity and the passage it came from.</summary>
        public string? CandidateContext { get; set; } = null;

        /// <summary>The existing node's name.</summary>
        public string ExistingName { get; set; } = String.Empty;

        /// <summary>The existing node's type.</summary>
        public string ExistingType { get; set; } = String.Empty;

        /// <summary>The existing node's other names, description, and related entities.</summary>
        public string? ExistingContext { get; set; } = null;

        /// <summary>The name similarity score that brought the pair to the judge.</summary>
        public double Score { get; set; } = 0.0;

        #endregion

        #region Public-Methods

        /// <summary>The user message sent to the model.</summary>
        /// <returns>The message text.</returns>
        public string ToUserPrompt()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("Extracted mention:\n");
            sb.Append("- name: ").Append(CandidateName).Append('\n');
            sb.Append("- type: ").Append(CandidateType).Append('\n');
            sb.Append("- context: ").Append(Trim(CandidateContext)).Append("\n\n");
            sb.Append("Existing entity:\n");
            sb.Append("- name: ").Append(ExistingName).Append('\n');
            sb.Append("- type: ").Append(ExistingType).Append('\n');
            sb.Append("- context: ").Append(Trim(ExistingContext)).Append("\n\n");
            sb.Append("Are they the same entity? Answer with the JSON object only.");
            return sb.ToString();
        }

        #endregion

        #region Private-Methods

        private static string Trim(string? text)
        {
            if (String.IsNullOrWhiteSpace(text)) return "(none)";
            string flat = text!.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return flat.Length <= MaxContextLength ? flat : flat.Substring(0, MaxContextLength) + "…";
        }

        #endregion
    }
}
