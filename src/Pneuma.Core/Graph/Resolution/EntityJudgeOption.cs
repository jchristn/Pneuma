namespace Pneuma.Core.Graph.Resolution
{
    using System;

    /// <summary>One existing node offered to the judge as a possible match for a mention, under a short label (A, B, C).</summary>
    public class EntityJudgeOption
    {
        #region Public-Members

        /// <summary>The option's label as shown to the model ("A", "B", ...).</summary>
        public string Label
        {
            get { return _Label; }
            set { _Label = value ?? throw new ArgumentNullException(nameof(Label)); }
        }

        /// <summary>The existing node's name.</summary>
        public string Name { get; set; } = String.Empty;

        /// <summary>The existing node's type.</summary>
        public string Type { get; set; } = String.Empty;

        /// <summary>The existing node's other names, description, and related entities.</summary>
        public string? Context { get; set; } = null;

        /// <summary>The name similarity between the mention and this node, 0 to 1.</summary>
        public double Score { get; set; } = 0.0;

        #endregion

        #region Private-Members

        private string _Label = String.Empty;

        #endregion
    }
}
