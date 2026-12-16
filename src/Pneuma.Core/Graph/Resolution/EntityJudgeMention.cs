namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    /// <summary>One extracted mention put to the judge in a batch, with the existing nodes it may be.</summary>
    public class EntityJudgeMention
    {
        #region Public-Members

        /// <summary>The mention's number in the batch, starting at 1; the model's answer is keyed by it.</summary>
        public int Number { get; set; } = 1;

        /// <summary>The extracted entity's name.</summary>
        public string CandidateName { get; set; } = String.Empty;

        /// <summary>The extracted entity's type.</summary>
        public string CandidateType { get; set; } = String.Empty;

        /// <summary>What the extraction said about the entity and the source passage it came from.</summary>
        public string? CandidateContext { get; set; } = null;

        /// <summary>The existing nodes offered, best name similarity first, each under its label.</summary>
        public List<EntityJudgeOption> Options
        {
            get { return _Options; }
            set { _Options = value ?? new List<EntityJudgeOption>(); }
        }

        #endregion

        #region Private-Members

        private List<EntityJudgeOption> _Options = new List<EntityJudgeOption>();

        #endregion

        #region Public-Methods

        /// <summary>The option with a label, ignoring case.</summary>
        /// <param name="label">The label.</param>
        /// <returns>The option, or null when no option has that label.</returns>
        public EntityJudgeOption? Option(string? label)
        {
            if (String.IsNullOrWhiteSpace(label)) return null;
            return _Options.FirstOrDefault(o => String.Equals(o.Label, label!.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        #endregion
    }
}
