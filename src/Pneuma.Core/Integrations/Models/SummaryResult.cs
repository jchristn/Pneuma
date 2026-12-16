namespace Pneuma.Core.Integrations.Models
{
    using System;

    /// <summary>The outcome of summarizing one text in a batch: its summary, or the error that kept it from having one.</summary>
    public class SummaryResult
    {
        #region Public-Members

        /// <summary>The summary text; empty when none was produced (including when <see cref="Error"/> is set).</summary>
        public string Summary
        {
            get { return _Summary; }
            set { _Summary = value ?? String.Empty; }
        }

        /// <summary>Why the text has no summary when its model call failed; null otherwise. A failed text counts as a failed summary.</summary>
        public string? Error { get; set; } = null;

        /// <summary>True when the summary came from a batched call; false when it came from a single-text call (or there is none).</summary>
        public bool Batched { get; set; } = false;

        #endregion

        #region Private-Members

        private string _Summary = String.Empty;

        #endregion
    }
}
