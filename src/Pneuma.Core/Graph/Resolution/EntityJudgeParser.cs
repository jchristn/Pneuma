namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using System.Globalization;
    using System.Text.RegularExpressions;
    using Pneuma.Core.Enums;

    /// <summary>
    /// Reads a model's answer to the <c>entity.resolve</c> prompt leniently, as a small model may wrap the JSON in a code
    /// fence or a <c>&lt;think&gt;</c> block, quote the confidence, answer with a boolean, or write only "yes" or "no". Anything
    /// that cannot be read is <see cref="EntityJudgeAnswerEnum.Unsure"/>; a missing confidence reads as 0.5.
    /// </summary>
    public static class EntityJudgeParser
    {
        #region Private-Members

        private static readonly Regex _Think = new Regex("<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
        private static readonly Regex _Same = new Regex("[\"']?(?:same|same_entity|answer|verdict)[\"']?\\s*:\\s*[\"']?\\s*([A-Za-z]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
        private static readonly Regex _Confidence = new Regex("[\"']?confidence[\"']?\\s*:\\s*[\"']?\\s*([0-9]*\\.?[0-9]+)\\s*(%?)", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
        private static readonly Regex _Reason = new Regex("[\"']?reason[\"']?\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
        private static readonly Regex _Leading = new Regex("^\\W*([A-Za-z]+)", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

        #endregion

        #region Public-Methods

        /// <summary>Parse a model's answer.</summary>
        /// <param name="text">The model's response text (may be null).</param>
        /// <returns>The verdict.</returns>
        public static EntityJudgeVerdict Parse(string? text)
        {
            if (String.IsNullOrWhiteSpace(text)) return EntityJudgeVerdict.Unsure("The model returned nothing.");
            string body = _Think.Replace(text!, " ").Trim();
            if (body.Length == 0) return EntityJudgeVerdict.Unsure("The model returned nothing.");

            int start = body.IndexOf('{');
            int end = body.LastIndexOf('}');
            string json = start >= 0 && end > start ? body.Substring(start, end - start + 1) : body;

            EntityJudgeAnswerEnum? answer = null;
            Match same = _Same.Match(json);
            if (same.Success) answer = Answer(same.Groups[1].Value);
            if (!answer.HasValue && start < 0)
            {
                Match leading = _Leading.Match(body);
                if (leading.Success) answer = Answer(leading.Groups[1].Value);
            }
            if (!answer.HasValue) return EntityJudgeVerdict.Unsure("The model's answer could not be read.");

            double confidence = 0.5;
            Match conf = _Confidence.Match(json);
            if (conf.Success && Double.TryParse(conf.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
            {
                if (conf.Groups[2].Value == "%" || parsed > 1.0) parsed = parsed / 100.0;
                confidence = Math.Clamp(parsed, 0.0, 1.0);
            }

            string? reason = null;
            Match r = _Reason.Match(json);
            if (r.Success) reason = Unescape(r.Groups[1].Value);
            if (reason != null && reason.Length > 500) reason = reason.Substring(0, 500);

            return new EntityJudgeVerdict { Answer = answer.Value, Confidence = confidence, Reason = String.IsNullOrWhiteSpace(reason) ? null : reason!.Trim() };
        }

        #endregion

        #region Private-Methods

        private static EntityJudgeAnswerEnum? Answer(string word)
        {
            switch (word.Trim().ToLowerInvariant())
            {
                case "yes":
                case "true":
                case "same":
                    return EntityJudgeAnswerEnum.Yes;
                case "no":
                case "false":
                case "different":
                case "distinct":
                    return EntityJudgeAnswerEnum.No;
                case "unsure":
                case "unknown":
                case "maybe":
                case "uncertain":
                case "null":
                    return EntityJudgeAnswerEnum.Unsure;
                default:
                    return null;
            }
        }

        private static string Unescape(string value)
        {
            return value.Replace("\\\"", "\"").Replace("\\n", " ").Replace("\\t", " ").Replace("\\\\", "\\");
        }

        #endregion
    }
}
