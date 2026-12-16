namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text.RegularExpressions;
    using Pneuma.Core.Enums;

    /// <summary>
    /// Reads a model's answer to the batched <c>entity.resolve</c> prompt leniently, as a small model may wrap the JSON in a
    /// code fence or a <c>&lt;think&gt;</c> block, quote numbers, write "Option B" or an option's position, or drop entries.
    /// Each answer object is read on its own: a mention whose entry is missing, unreadable, repeated, or names an option it was
    /// not offered is <see cref="EntityJudgeAnswerEnum.Unsure"/>, and the other mentions keep their answers. A missing
    /// confidence reads as 0.5.
    /// </summary>
    public static class EntityJudgeParser
    {
        #region Private-Members

        private static readonly Regex _Think = new Regex("<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
        private static readonly Regex _FlatObject = new Regex("\\{[^{}]*\\}", RegexOptions.Compiled, TimeSpan.FromSeconds(1));
        private static readonly Regex _Number = new Regex("(?<![A-Za-z_])[\"']?(?:mention|mention_number|n|number|id|index)[\"']?\\s*:\\s*[\"']?\\s*#?([0-9]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
        private static readonly Regex _Choice = new Regex("(?<![A-Za-z_])[\"']?(?:choice|answer|option|match|verdict|same)[\"']?\\s*:\\s*[\"']?\\s*([A-Za-z]+|[0-9]+)(?:[\\s.:)]+([A-Za-z])\\b)?", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
        private static readonly Regex _Confidence = new Regex("[\"']?confidence[\"']?\\s*:\\s*[\"']?\\s*([0-9]*\\.?[0-9]+)\\s*(%?)", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
        private static readonly Regex _Reason = new Regex("[\"']?reason[\"']?\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled, TimeSpan.FromSeconds(1));

        #endregion

        #region Public-Methods

        /// <summary>Parse a model's answer to a batch.</summary>
        /// <param name="text">The model's response text (may be null).</param>
        /// <param name="request">The batch that was asked.</param>
        /// <returns>One verdict per mention, in the order of <see cref="EntityJudgeBatchRequest.Mentions"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public static List<EntityJudgeVerdict> ParseBatch(string? text, EntityJudgeBatchRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            List<EntityJudgeMention> mentions = request.Mentions;
            EntityJudgeVerdict?[] read = new EntityJudgeVerdict?[mentions.Count];
            bool[] repeated = new bool[mentions.Count];

            string body = String.IsNullOrWhiteSpace(text) ? String.Empty : _Think.Replace(text!, " ").Trim();
            if (body.Length == 0) return AllUnsure(mentions.Count, "The model returned nothing.");

            List<string> objects = InnermostObjects(body);
            foreach (string obj in objects)
            {
                int index = MentionIndex(obj, mentions, objects.Count);
                if (index < 0) continue;
                if (read[index] != null)
                {
                    repeated[index] = true;
                    continue;
                }
                read[index] = ReadAnswer(obj, mentions[index]);
            }

            List<EntityJudgeVerdict> verdicts = new List<EntityJudgeVerdict>(mentions.Count);
            for (int i = 0; i < mentions.Count; i++)
            {
                if (repeated[i]) verdicts.Add(EntityJudgeVerdict.Unsure("The model answered this mention more than once."));
                else if (read[i] == null) verdicts.Add(EntityJudgeVerdict.Unsure("The model's answer for this mention is missing or could not be read."));
                else verdicts.Add(read[i]!);
            }
            return verdicts;
        }

        #endregion

        #region Private-Methods

        private static List<EntityJudgeVerdict> AllUnsure(int count, string reason)
        {
            List<EntityJudgeVerdict> verdicts = new List<EntityJudgeVerdict>(count);
            for (int i = 0; i < count; i++) verdicts.Add(EntityJudgeVerdict.Unsure(reason));
            return verdicts;
        }

        /// <summary>The JSON objects in the text that contain no other object, in order; strings are skipped while scanning.</summary>
        private static List<string> InnermostObjects(string body)
        {
            List<string> found = new List<string>();
            Stack<int> starts = new Stack<int>();
            Stack<bool> hasChild = new Stack<bool>();
            bool inString = false;
            bool escape = false;
            for (int i = 0; i < body.Length; i++)
            {
                char c = body[i];
                if (inString)
                {
                    if (escape) escape = false;
                    else if (c == '\\') escape = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    continue;
                }
                if (c == '{')
                {
                    if (hasChild.Count > 0)
                    {
                        hasChild.Pop();
                        hasChild.Push(true);
                    }
                    starts.Push(i);
                    hasChild.Push(false);
                }
                else if (c == '}' && starts.Count > 0)
                {
                    int start = starts.Pop();
                    bool child = hasChild.Pop();
                    if (!child) found.Add(body.Substring(start, i - start + 1));
                }
            }

            // An unbalanced quote (a stray quote in a reason) hides the rest; fall back to flat objects.
            if (found.Count == 0 || inString)
            {
                List<string> flat = new List<string>();
                foreach (Match m in _FlatObject.Matches(body)) flat.Add(m.Value);
                if (flat.Count > found.Count) return flat;
            }
            return found;
        }

        private static int MentionIndex(string obj, List<EntityJudgeMention> mentions, int objectCount)
        {
            Match number = _Number.Match(obj);
            if (number.Success && Int32.TryParse(number.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
            {
                for (int i = 0; i < mentions.Count; i++)
                {
                    if (mentions[i].Number == n) return i;
                }
                return -1;
            }

            // A one-mention batch answered with one object and no number is that mention's answer.
            if (mentions.Count == 1 && objectCount == 1) return 0;
            return -1;
        }

        private static EntityJudgeVerdict ReadAnswer(string obj, EntityJudgeMention mention)
        {
            Match choice = _Choice.Match(obj);
            if (!choice.Success) return EntityJudgeVerdict.Unsure("The model's answer for this mention could not be read.");

            double confidence = 0.5;
            Match conf = _Confidence.Match(obj);
            if (conf.Success && Double.TryParse(conf.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
            {
                if (conf.Groups[2].Value == "%" || parsed > 1.0) parsed = parsed / 100.0;
                confidence = Math.Clamp(parsed, 0.0, 1.0);
            }

            string? reason = null;
            Match r = _Reason.Match(obj);
            if (r.Success) reason = Unescape(r.Groups[1].Value).Trim();
            if (reason != null && reason.Length > 500) reason = reason.Substring(0, 500);
            if (String.IsNullOrWhiteSpace(reason)) reason = null;

            string word = choice.Groups[1].Value.Trim();
            string? next = choice.Groups[2].Success ? choice.Groups[2].Value : null;
            string lower = word.ToLowerInvariant();

            // "Option B" names the letter after the word.
            if ((lower == "option" || lower == "choice") && next != null) return Chosen(mention, next, confidence, reason);

            if (Int32.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out int position))
            {
                if (position >= 1 && position <= mention.Options.Count) return Chosen(mention, mention.Options[position - 1].Label, confidence, reason);
                return EntityJudgeVerdict.Unsure("The model chose option " + word + ", which was not offered.");
            }
            if (word.Length == 1) return Chosen(mention, word, confidence, reason);

            switch (lower)
            {
                case "none":
                case "no":
                case "neither":
                case "new":
                case "different":
                case "distinct":
                case "false":
                    return new EntityJudgeVerdict { Answer = EntityJudgeAnswerEnum.No, Confidence = confidence, Reason = reason };
                case "unsure":
                case "unknown":
                case "maybe":
                case "uncertain":
                case "null":
                    return new EntityJudgeVerdict { Answer = EntityJudgeAnswerEnum.Unsure, Confidence = confidence, Reason = reason };
                case "yes":
                case "true":
                case "same":
                    // A plain yes names an option only when there is just one.
                    if (mention.Options.Count == 1) return Chosen(mention, mention.Options[0].Label, confidence, reason);
                    return EntityJudgeVerdict.Unsure("The model said yes without naming an option.");
                default:
                    return EntityJudgeVerdict.Unsure("The model's answer for this mention could not be read.");
            }
        }

        private static EntityJudgeVerdict Chosen(EntityJudgeMention mention, string label, double confidence, string? reason)
        {
            EntityJudgeOption? option = mention.Option(label);
            if (option == null) return EntityJudgeVerdict.Unsure("The model chose option " + label.Trim().ToUpperInvariant() + ", which was not offered.");
            return new EntityJudgeVerdict { Answer = EntityJudgeAnswerEnum.Yes, Option = option.Label, Confidence = confidence, Reason = reason };
        }

        private static string Unescape(string value)
        {
            return value.Replace("\\\"", "\"").Replace("\\n", " ").Replace("\\t", " ").Replace("\\\\", "\\");
        }

        #endregion
    }
}
