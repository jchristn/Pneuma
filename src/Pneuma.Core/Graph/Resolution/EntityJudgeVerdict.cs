namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using Pneuma.Core.Enums;

    /// <summary>A judge's answer for one mention.</summary>
    public class EntityJudgeVerdict
    {
        #region Public-Members

        /// <summary>Yes (the chosen option is the same entity), No (none of the options is), or unsure.</summary>
        public EntityJudgeAnswerEnum Answer { get; set; } = EntityJudgeAnswerEnum.Unsure;

        /// <summary>The label of the chosen option when <see cref="Answer"/> is Yes; otherwise null.</summary>
        public string? Option { get; set; } = null;

        /// <summary>The judge's confidence, 0 to 1 (0.5 when it gave none).</summary>
        public double Confidence
        {
            get { return _Confidence; }
            set { _Confidence = Double.IsNaN(value) ? 0.5 : Math.Clamp(value, 0.0, 1.0); }
        }

        /// <summary>The judge's one-line reason, if any.</summary>
        public string? Reason { get; set; } = null;

        #endregion

        #region Private-Members

        private double _Confidence = 0.5;

        #endregion

        #region Public-Methods

        /// <summary>An unsure verdict with a reason.</summary>
        /// <param name="reason">Why the verdict is unsure.</param>
        /// <returns>The verdict.</returns>
        public static EntityJudgeVerdict Unsure(string? reason)
        {
            return new EntityJudgeVerdict { Answer = EntityJudgeAnswerEnum.Unsure, Confidence = 0.0, Reason = reason };
        }

        #endregion
    }
}
