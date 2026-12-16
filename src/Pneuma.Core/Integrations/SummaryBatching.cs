namespace Pneuma.Core.Integrations
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Integrations.Models;
    using SyslogLogging;

    /// <summary>
    /// Summarizes several texts per model call. Texts are grouped by count and by total characters, sent numbered, and the
    /// reply (a JSON array of <c>{"n", "summary"}</c>) is mapped back by number. A summary is only ever assigned to the text
    /// whose number it carries: when the reply cannot be read, carries a number outside the batch, or repeats or leaves out
    /// a number, the texts without a valid summary are summarized one at a time instead.
    /// </summary>
    public static class SummaryBatching
    {
        #region Public-Members

        /// <summary>The most texts any batched call carries, whatever the configured batch size.</summary>
        public const int MaxBatchCells = 20;

        /// <summary>
        /// The most characters of text one batched call carries. A single text longer than this is sent on its own, as a
        /// single-text call, exactly as it was before batching.
        /// </summary>
        public const int MaxBatchCharacters = 12000;

        /// <summary>The output tokens allowed per summary in a batch (the single-text call's budget).</summary>
        public const int MaxTokensPerSummary = 1024;

        /// <summary>The output tokens allowed for any batched call.</summary>
        public const int MaxTokensPerCall = 8192;

        /// <summary>The instruction used when no summarization prompt resolves.</summary>
        public const string DefaultInstruction = "Summarize the following content concisely.";

        #endregion

        #region Private-Members

        private static readonly Regex _Think = new Regex("<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));

        private static readonly JsonSerializerOptions _JsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            NumberHandling = JsonNumberHandling.AllowReadingFromString,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip
        };

        #endregion

        #region Public-Methods

        /// <summary>
        /// Group texts into batches of at most <paramref name="maxCells"/> texts and <paramref name="maxCharacters"/> characters,
        /// keeping their order. A text longer than the character cap is a batch of its own.
        /// </summary>
        /// <param name="texts">The texts.</param>
        /// <param name="maxCells">The most texts per batch; clamped to [1, <see cref="MaxBatchCells"/>].</param>
        /// <param name="maxCharacters">The most characters per batch; at least 1.</param>
        /// <returns>The batches, each a list of indexes into <paramref name="texts"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="texts"/> is null.</exception>
        public static List<List<int>> Plan(IReadOnlyList<string> texts, int maxCells, int maxCharacters)
        {
            if (texts == null) throw new ArgumentNullException(nameof(texts));
            int cells = Math.Clamp(maxCells, 1, MaxBatchCells);
            int characters = Math.Max(1, maxCharacters);
            List<List<int>> batches = new List<List<int>>();
            List<int> current = new List<int>();
            int currentCharacters = 0;
            for (int i = 0; i < texts.Count; i++)
            {
                int length = texts[i]?.Length ?? 0;
                if (current.Count > 0 && (current.Count >= cells || currentCharacters + length > characters))
                {
                    batches.Add(current);
                    current = new List<int>();
                    currentCharacters = 0;
                }
                current.Add(i);
                currentCharacters += length;
            }
            if (current.Count > 0) batches.Add(current);
            return batches;
        }

        /// <summary>The system prompt for a batched call: the per-text instruction followed by the reply format.</summary>
        /// <param name="instruction">The resolved summarization prompt; blank uses <see cref="DefaultInstruction"/>.</param>
        /// <returns>The system prompt.</returns>
        public static string BuildSystemPrompt(string? instruction)
        {
            string perText = String.IsNullOrWhiteSpace(instruction) ? DefaultInstruction : instruction!.Trim();
            return perText + "\n\n" +
                "You will be given several numbered passages. Apply the instruction above to each passage on its own, using only " +
                "that passage's content; never mix content between passages. Respond with ONLY a JSON array, no other text, with " +
                "exactly one object per passage: [{\"n\": <the passage number>, \"summary\": \"<the summary of that passage>\"}]. " +
                "Escape quotation marks and line breaks inside a summary as JSON requires.";
        }

        /// <summary>The user message for a batched call: the texts, numbered from 1.</summary>
        /// <param name="texts">The batch's texts.</param>
        /// <returns>The message.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="texts"/> is null.</exception>
        public static string BuildUserPrompt(IReadOnlyList<string> texts)
        {
            if (texts == null) throw new ArgumentNullException(nameof(texts));
            string count = texts.Count.ToString(CultureInfo.InvariantCulture);
            StringBuilder sb = new StringBuilder();
            sb.Append("Summarize each of the following ").Append(count).Append(" passages separately.\n\n");
            for (int i = 0; i < texts.Count; i++)
            {
                sb.Append("### Passage ").Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append('\n');
                sb.Append((texts[i] ?? String.Empty).Trim()).Append("\n\n");
            }
            sb.Append("Respond with ONLY a JSON array of ").Append(count).Append(" objects, in passage order: ");
            sb.Append("[{\"n\":1,\"summary\":\"...\"},{\"n\":2,\"summary\":\"...\"}]");
            return sb.ToString();
        }

        /// <summary>The output token budget for a batch of a given size.</summary>
        /// <param name="count">The number of texts in the batch.</param>
        /// <returns><see cref="MaxTokensPerSummary"/> per text, at most <see cref="MaxTokensPerCall"/>.</returns>
        public static int MaxTokensFor(int count)
        {
            return Math.Min(MaxTokensPerCall, MaxTokensPerSummary * Math.Max(1, count));
        }

        /// <summary>
        /// Read a batched reply. Returns one entry per text: its summary, or null when the reply gave it no valid summary.
        /// When the reply cannot be parsed, or any entry's number is outside 1 to <paramref name="count"/> (a sign the model
        /// numbered the batch differently, so no entry can be trusted), every entry is null. A number given more than once,
        /// or with a blank summary, leaves that text null.
        /// </summary>
        /// <param name="reply">The model's reply text (may be null).</param>
        /// <param name="count">The number of texts in the batch.</param>
        /// <returns>The summaries by position (index 0 is text number 1).</returns>
        public static string?[] Parse(string? reply, int count)
        {
            string?[] summaries = new string?[Math.Max(0, count)];
            if (count <= 0 || String.IsNullOrWhiteSpace(reply)) return summaries;

            string body = _Think.Replace(reply!, " ").Trim();
            int start = body.IndexOf('[');
            int end = body.LastIndexOf(']');
            if (start < 0 || end <= start) return summaries;

            List<SummaryBatchReplyItem>? items;
            try
            {
                items = JsonSerializer.Deserialize<List<SummaryBatchReplyItem>>(body.Substring(start, end - start + 1), _JsonOptions);
            }
            catch (JsonException)
            {
                return summaries;
            }
            if (items == null) return summaries;

            int[] seen = new int[count];
            foreach (SummaryBatchReplyItem? item in items)
            {
                if (item == null || !item.N.HasValue) continue;
                int n = item.N.Value;
                if (n < 1 || n > count) return new string?[count];
                seen[n - 1]++;
                if (seen[n - 1] == 1 && !String.IsNullOrWhiteSpace(item.Summary)) summaries[n - 1] = item.Summary!.Trim();
            }
            for (int i = 0; i < count; i++)
            {
                if (seen[i] > 1) summaries[i] = null;
            }
            return summaries;
        }

        /// <summary>
        /// Summarize texts in batches with <paramref name="batchCall"/>, falling back to <paramref name="singleCall"/> for every
        /// text a batch reply did not validly summarize (and for every text of a batch whose call failed). A batch of one text,
        /// and every text when <paramref name="batchCall"/> is null, goes straight to the single-text call. Blank texts get an
        /// empty summary without a call. A single-text call that throws records its message in <see cref="SummaryResult.Error"/>;
        /// cancellation propagates.
        /// </summary>
        /// <param name="texts">The texts.</param>
        /// <param name="batchCall">Sends a batch (its texts) and returns the raw reply; null to summarize one text at a time.</param>
        /// <param name="singleCall">Summarizes one text (the existing single-text call).</param>
        /// <param name="maxCells">The most texts per batched call.</param>
        /// <param name="maxCharacters">The most characters per batched call.</param>
        /// <param name="logging">Logging module for fallbacks, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>One result per text, in order.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="texts"/> or <paramref name="singleCall"/> is null.</exception>
        public static async Task<List<SummaryResult>> ExecuteAsync(
            IReadOnlyList<string> texts,
            Func<IReadOnlyList<string>, CancellationToken, Task<string>>? batchCall,
            Func<string, CancellationToken, Task<string>> singleCall,
            int maxCells,
            int maxCharacters,
            LoggingModule? logging,
            CancellationToken token)
        {
            if (texts == null) throw new ArgumentNullException(nameof(texts));
            if (singleCall == null) throw new ArgumentNullException(nameof(singleCall));

            SummaryResult[] results = new SummaryResult[texts.Count];
            List<int> work = new List<int>();
            List<string> workTexts = new List<string>();
            for (int i = 0; i < texts.Count; i++)
            {
                if (String.IsNullOrWhiteSpace(texts[i]))
                {
                    results[i] = new SummaryResult();
                    continue;
                }
                work.Add(i);
                workTexts.Add(texts[i]);
            }

            List<List<int>> batches = batchCall == null
                ? Plan(workTexts, 1, maxCharacters)
                : Plan(workTexts, maxCells, maxCharacters);
            foreach (List<int> batch in batches)
            {
                token.ThrowIfCancellationRequested();
                string?[] batched = new string?[batch.Count];
                if (batch.Count > 1 && batchCall != null)
                {
                    List<string> batchTexts = new List<string>(batch.Count);
                    foreach (int position in batch) batchTexts.Add(workTexts[position]);
                    try
                    {
                        string reply = await batchCall(batchTexts, token).ConfigureAwait(false);
                        batched = Parse(reply, batch.Count);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception e)
                    {
                        logging?.Warn("[SummaryBatching] batched summarization of " + batch.Count + " texts failed; summarizing them one at a time: " + e.Message);
                    }

                    int missing = 0;
                    foreach (string? summary in batched)
                    {
                        if (summary == null) missing++;
                    }
                    if (missing > 0 && missing < batch.Count) logging?.Debug("[SummaryBatching] the batch reply gave no valid summary for " + missing + " of " + batch.Count + " texts; summarizing those one at a time");
                }

                for (int k = 0; k < batch.Count; k++)
                {
                    int index = work[batch[k]];
                    if (batched[k] != null)
                    {
                        results[index] = new SummaryResult { Summary = batched[k]!, Batched = true };
                        continue;
                    }
                    results[index] = await SingleAsync(texts[index], singleCall, token).ConfigureAwait(false);
                }
            }

            return new List<SummaryResult>(results);
        }

        #endregion

        #region Private-Methods

        private static async Task<SummaryResult> SingleAsync(string text, Func<string, CancellationToken, Task<string>> singleCall, CancellationToken token)
        {
            try
            {
                string summary = await singleCall(text, token).ConfigureAwait(false);
                return new SummaryResult { Summary = summary ?? String.Empty };
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                return new SummaryResult { Error = e.Message };
            }
        }

        #endregion
    }
}
