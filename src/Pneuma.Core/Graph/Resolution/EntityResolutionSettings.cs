namespace Pneuma.Core.Graph.Resolution
{
    using System;

    /// <summary>
    /// Server settings for entity resolution during ingestion (the <c>EntityResolution</c> section of pneuma.json): when an
    /// extracted entity is resolved to an existing node, asked about, queued for review, or created as new.
    /// </summary>
    public class EntityResolutionSettings
    {
        #region Public-Members

        /// <summary>Run the entity resolution stage. When false, only exact canonical-name matches resolve, as before. Default true.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>A name similarity at or above this resolves the entity to the existing node without asking. Default 0.95; clamped to [0, 1].</summary>
        public double AutoMergeThreshold
        {
            get { return _AutoMergeThreshold; }
            set { _AutoMergeThreshold = Clamp01(value, 0.95); }
        }

        /// <summary>
        /// A name similarity at or above this, but below <see cref="AutoMergeThreshold"/>, is asked about (or queued for review);
        /// below it the entity is new. Default 0.85; clamped to [0, 1]. A value above the auto-merge threshold acts as equal to it.
        /// </summary>
        public double ReviewThreshold
        {
            get { return _ReviewThreshold; }
            set { _ReviewThreshold = Clamp01(value, 0.85); }
        }

        /// <summary>
        /// The model's choice of an option, or its answer that none of the options is the mention, counts only at or above this
        /// confidence; otherwise the mention is queued for review. Default 0.7; clamped to [0, 1].
        /// </summary>
        public double ModelConfirmThreshold
        {
            get { return _ModelConfirmThreshold; }
            set { _ModelConfirmThreshold = Clamp01(value, 0.7); }
        }

        /// <summary>Ask the subject's model about mentions in the review band. When false they go straight to the review queue. Default true.</summary>
        public bool UseModel { get; set; } = true;

        /// <summary>The most existing nodes kept as candidates for one extracted entity. Default 5; clamped to [1, 50].</summary>
        public int MaxCandidates
        {
            get { return _MaxCandidates; }
            set { _MaxCandidates = Math.Clamp(value, 1, 50); }
        }

        /// <summary>The most existing nodes of one type loaded per job for comparison. Default 5000; clamped to [100, 100000].</summary>
        public int MaxComparisonNodes
        {
            get { return _MaxComparisonNodes; }
            set { _MaxComparisonNodes = Math.Clamp(value, 100, 100000); }
        }

        /// <summary>
        /// The most model calls one job makes. Each call carries up to <see cref="MaxMentionsPerCall"/> mentions; mentions left
        /// over once the calls are used up are queued for review. Default 25; clamped to [0, 1000].
        /// </summary>
        public int MaxModelCallsPerJob
        {
            get { return _MaxModelCallsPerJob; }
            set { _MaxModelCallsPerJob = Math.Clamp(value, 0, 1000); }
        }

        /// <summary>
        /// The most existing nodes offered to the model as options for one mention in the review band, best name similarity
        /// first. Default 3; clamped to [1, 5].
        /// </summary>
        public int MaxOptionsPerMention
        {
            get { return _MaxOptionsPerMention; }
            set { _MaxOptionsPerMention = Math.Clamp(value, 1, EntityJudgeBatchRequest.Labels.Length); }
        }

        /// <summary>The most mentions sent to the model in one call. Default 8; clamped to [1, 25].</summary>
        public int MaxMentionsPerCall
        {
            get { return _MaxMentionsPerCall; }
            set { _MaxMentionsPerCall = Math.Clamp(value, 1, 25); }
        }

        #endregion

        #region Private-Members

        private double _AutoMergeThreshold = 0.95;
        private double _ReviewThreshold = 0.85;
        private double _ModelConfirmThreshold = 0.7;
        private int _MaxCandidates = 5;
        private int _MaxComparisonNodes = 5000;
        private int _MaxModelCallsPerJob = 25;
        private int _MaxOptionsPerMention = 3;
        private int _MaxMentionsPerCall = 8;

        #endregion

        #region Public-Methods

        /// <summary>The review threshold in effect: never above the auto-merge threshold.</summary>
        /// <returns>The lower of the review and auto-merge thresholds.</returns>
        public double ReviewThresholdInEffect()
        {
            return Math.Min(_ReviewThreshold, _AutoMergeThreshold);
        }

        #endregion

        #region Private-Methods

        private static double Clamp01(double value, double fallback)
        {
            if (Double.IsNaN(value)) return fallback;
            return Math.Clamp(value, 0.0, 1.0);
        }

        #endregion
    }
}
