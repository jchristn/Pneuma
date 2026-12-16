namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    /// <summary>
    /// Several extracted mentions put to the judge in one call. Each mention lists its options (existing nodes) under short
    /// labels; the judge answers per mention with an option label, <c>none</c>, or <c>unsure</c>.
    /// </summary>
    public class EntityJudgeBatchRequest
    {
        #region Public-Members

        /// <summary>The labels given to a mention's options, in order. Its length is the most options a mention can carry.</summary>
        public const string Labels = "ABCDE";

        /// <summary>The longest context passed for a mention (its description and source excerpt).</summary>
        public const int MaxMentionContextLength = 400;

        /// <summary>The longest context passed for one option.</summary>
        public const int MaxOptionContextLength = 240;

        /// <summary>The mentions, numbered from 1 in order.</summary>
        public List<EntityJudgeMention> Mentions
        {
            get { return _Mentions; }
            set { _Mentions = value ?? new List<EntityJudgeMention>(); }
        }

        #endregion

        #region Private-Members

        private List<EntityJudgeMention> _Mentions = new List<EntityJudgeMention>();

        #endregion

        #region Public-Methods

        /// <summary>The label of the option at a position.</summary>
        /// <param name="index">The zero-based position.</param>
        /// <returns>The label.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="index"/> is outside the labels.</exception>
        public static string LabelAt(int index)
        {
            if (index < 0 || index >= Labels.Length) throw new ArgumentOutOfRangeException(nameof(index));
            return Labels[index].ToString();
        }

        /// <summary>
        /// The user message sent to the model. It restates the answer format, so the answer can be read even when an
        /// operator's edited system prompt still describes an older format.
        /// </summary>
        /// <returns>The message text.</returns>
        public string ToUserPrompt()
        {
            StringBuilder sb = new StringBuilder();
            foreach (EntityJudgeMention mention in _Mentions)
            {
                sb.Append("Mention ").Append(mention.Number.ToString(CultureInfo.InvariantCulture)).Append(": \"").Append(Flat(mention.CandidateName)).Append("\" (").Append(Flat(mention.CandidateType)).Append(")\n");
                sb.Append("Source excerpt: ").Append(Trim(mention.CandidateContext, MaxMentionContextLength)).Append('\n');
                sb.Append("Options:\n");
                foreach (EntityJudgeOption option in mention.Options)
                {
                    sb.Append("  ").Append(option.Label).Append(". ").Append(Flat(option.Name)).Append(" (").Append(Flat(option.Type)).Append(") - ").Append(Trim(option.Context, MaxOptionContextLength)).Append('\n');
                }
                sb.Append('\n');
            }
            sb.Append("For each mention, choose the option that is the same real-world entity, \"none\" if it is none of them, or \"unsure\" if the context is not enough to tell. ");
            sb.Append("Answer with ONLY a JSON array with one object per mention, no other text: ");
            sb.Append("[{\"mention\": 1, \"choice\": \"A\" | \"B\" | \"none\" | \"unsure\", \"confidence\": 0 to 1, \"reason\": \"one short sentence\"}]");
            return sb.ToString();
        }

        #endregion

        #region Private-Methods

        private static string Flat(string? text)
        {
            if (String.IsNullOrWhiteSpace(text)) return String.Empty;
            return text!.Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        private static string Trim(string? text, int max)
        {
            string flat = Flat(text);
            if (flat.Length == 0) return "(none)";
            return flat.Length <= max ? flat : flat.Substring(0, max) + "…";
        }

        #endregion
    }
}
