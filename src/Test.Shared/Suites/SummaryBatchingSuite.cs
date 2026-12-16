namespace Test.Shared.Suites
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Integrations;
    using Pneuma.Core.Integrations.Implementations;
    using Pneuma.Core.Integrations.Models;
    using Pneuma.Core.Models;
    using Pneuma.Core.Security;
    using SyslogLogging;
    using Test.Shared.Support;
    using Touchstone.Core;

    /// <summary>
    /// Batched summarization: planning batches by count and characters, mapping a reply back by number, falling back to
    /// single-cell calls for exactly the cells a reply did not validly summarize, and the native processor end to end.
    /// </summary>
    public static class SummaryBatchingSuite
    {
        /// <summary>Build the suite.</summary>
        /// <returns>Suite descriptor.</returns>
        public static TestSuiteDescriptor Build()
        {
            return new TestSuiteDescriptor(
                suiteId: "SummaryBatching",
                displayName: "Batched summarization",
                cases: new List<TestCaseDescriptor>
                {
                    new TestCaseDescriptor("SummaryBatching", "Plan_SplitsByCountAndCharacters", "Batches hold at most the configured cells and characters, keep order, and an oversized cell goes alone",
                        executeAsync: ct =>
                        {
                            List<string> twelve = Texts(12, 100);
                            Check(Sizes(SummaryBatching.Plan(twelve, 5, 100000)) == "5,5,2", "12 cells by 5: " + Sizes(SummaryBatching.Plan(twelve, 5, 100000)));
                            Check(SummaryBatching.Plan(twelve, 5, 100000).SelectMany(b => b).SequenceEqual(Enumerable.Range(0, 12)), "order is kept");
                            Check(Sizes(SummaryBatching.Plan(twelve, 5, 250)) == "2,2,2,2,2,2", "the character cap splits: " + Sizes(SummaryBatching.Plan(twelve, 5, 250)));
                            List<string> mixed = new List<string> { new string('a', 100), new string('b', 5000), new string('c', 100), new string('d', 100) };
                            Check(Sizes(SummaryBatching.Plan(mixed, 5, 1000)) == "1,1,2", "an oversized cell is a batch of its own: " + Sizes(SummaryBatching.Plan(mixed, 5, 1000)));
                            Check(Sizes(SummaryBatching.Plan(Texts(3, 10), 0, 1000)) == "1,1,1", "a batch size below 1 is 1");
                            Check(Sizes(SummaryBatching.Plan(Texts(25, 10), 100, 100000)) == "20,5", "a batch size above the cap is the cap");
                            Check(SummaryBatching.Plan(new List<string>(), 5, 1000).Count == 0, "no texts, no batches");
                            Check(SummaryBatching.MaxTokensFor(5) > SummaryBatching.MaxTokensFor(1) && SummaryBatching.MaxTokensFor(100) == SummaryBatching.MaxTokensPerCall, "the token budget scales and is capped");
                            return Task.CompletedTask;
                        }),

                    new TestCaseDescriptor("SummaryBatching", "Parse_MapsByNumber", "A well-formed reply maps summaries by number, in any order, through fences, think blocks, and quoted numbers",
                        executeAsync: ct =>
                        {
                            string?[] ordered = SummaryBatching.Parse("[{\"n\":1,\"summary\":\"one\"},{\"n\":2,\"summary\":\"two\"},{\"n\":3,\"summary\":\"three\"}]", 3);
                            Check(ordered.SequenceEqual(new string?[] { "one", "two", "three" }), "in order");
                            string?[] shuffled = SummaryBatching.Parse("<think>{\"n\":1}</think>```json\n[{\"n\":\"3\",\"summary\":\" three \"},{\"N\":1,\"Summary\":\"one \\\"quoted\\\"\"},{\"n\":2,\"summary\":\"two\"},]\n```", 3);
                            Check(shuffled.SequenceEqual(new string?[] { "one \"quoted\"", "two", "three" }), "out of order: " + String.Join(" | ", shuffled));
                            string?[] wrapped = SummaryBatching.Parse("{\"summaries\":[{\"n\":2,\"summary\":\"two\"},{\"n\":1,\"summary\":\"one\"}]}", 2);
                            Check(wrapped.SequenceEqual(new string?[] { "one", "two" }), "an array inside an object");
                            return Task.CompletedTask;
                        }),

                    new TestCaseDescriptor("SummaryBatching", "Parse_RejectsWhatItCannotTrust", "Missing, repeated, or blank entries leave only their cells unsummarized; an unparseable reply or a number outside the batch leaves every cell unsummarized",
                        executeAsync: ct =>
                        {
                            string?[] missing = SummaryBatching.Parse("[{\"n\":1,\"summary\":\"one\"},{\"n\":3,\"summary\":\"three\"}]", 3);
                            Check(missing[0] == "one" && missing[1] == null && missing[2] == "three", "a missing number leaves its cell");
                            string?[] repeated = SummaryBatching.Parse("[{\"n\":1,\"summary\":\"one\"},{\"n\":2,\"summary\":\"two\"},{\"n\":2,\"summary\":\"again\"},{\"n\":3,\"summary\":\"  \"},{\"summary\":\"no number\"}]", 3);
                            Check(repeated[0] == "one" && repeated[1] == null && repeated[2] == null, "a repeated number and a blank summary leave their cells: " + String.Join(" | ", repeated));
                            Check(SummaryBatching.Parse("[{\"n\":0,\"summary\":\"zero\"},{\"n\":1,\"summary\":\"one\"}]", 2).All(s => s == null), "a number outside the batch (zero-based numbering) trusts nothing");
                            Check(SummaryBatching.Parse("[{\"n\":1,\"summary\":\"one\"},{\"n\":4,\"summary\":\"four\"}]", 3).All(s => s == null), "a number past the batch trusts nothing");
                            foreach (string? reply in new string?[] { null, "", "Here are your summaries: one, two.", "[{\"n\":1,\"summary\":\"unterminated}]", "[1, 2]" })
                            {
                                Check(SummaryBatching.Parse(reply, 2).All(s => s == null), "'" + reply + "' trusts nothing");
                            }
                            return Task.CompletedTask;
                        }),

                    new TestCaseDescriptor("SummaryBatching", "Execute_FallsBackForExactlyTheAffectedCells", "Cells a reply leaves out or repeats get a single-cell call; a bad reply or failed call falls back for the whole batch; a failed single call is an error",
                        executeAsync: async ct =>
                        {
                            List<string> texts = new List<string> { "t1", "t2", "t3", "t4", "t5", "t6" };
                            List<string> singles = new List<string>();
                            Func<string, CancellationToken, Task<string>> single = (text, c) =>
                            {
                                lock (singles) singles.Add(text);
                                if (text == "t6") throw new InvalidOperationException("t6 failed");
                                return Task.FromResult("single " + text);
                            };

                            // Batch 1 (t1..t5): t2 missing, t4 repeated. Batch 2 (t6): one cell goes straight to the single call.
                            int batchCalls = 0;
                            List<SummaryResult> results = await SummaryBatching.ExecuteAsync(texts, (batch, c) =>
                            {
                                batchCalls++;
                                return Task.FromResult("[{\"n\":1,\"summary\":\"batch t1\"},{\"n\":3,\"summary\":\"batch t3\"},{\"n\":4,\"summary\":\"batch t4\"},{\"n\":4,\"summary\":\"batch t4 again\"},{\"n\":5,\"summary\":\"batch t5\"}]");
                            }, single, 5, 100000, null, ct);
                            Check(batchCalls == 1, "one batched call for five cells; a lone cell is not batched (" + batchCalls + ")");
                            Check(singles.SequenceEqual(new[] { "t2", "t4", "t6" }), "single calls for exactly t2, t4, t6: " + String.Join(", ", singles));
                            Check(results.Select(r => r.Summary).SequenceEqual(new[] { "batch t1", "single t2", "batch t3", "single t4", "batch t5", "" }), "summaries land on their own cells: " + String.Join(" | ", results.Select(r => r.Summary)));
                            Check(results[0].Batched && !results[1].Batched && results[5].Error == "t6 failed", "the failed single call is an error: " + results[5].Error);

                            singles.Clear();
                            List<SummaryResult> garbled = await SummaryBatching.ExecuteAsync(texts.Take(3).ToList(), (batch, c) => Task.FromResult("I summarized them all nicely."), single, 5, 100000, null, ct);
                            Check(singles.SequenceEqual(new[] { "t1", "t2", "t3" }) && garbled.All(r => r.Summary.StartsWith("single ", StringComparison.Ordinal)), "an unparseable reply falls back for the whole batch");

                            singles.Clear();
                            List<SummaryResult> thrown = await SummaryBatching.ExecuteAsync(texts.Take(2).ToList(), (batch, c) => throw new InvalidOperationException("endpoint down"), single, 5, 100000, null, ct);
                            Check(singles.Count == 2 && thrown.All(r => r.Error == null && !r.Batched), "a failed batched call falls back for the whole batch");

                            singles.Clear();
                            List<SummaryResult> blanks = await SummaryBatching.ExecuteAsync(new List<string> { "", "t1", "  " }, null, single, 5, 100000, null, ct);
                            Check(singles.SequenceEqual(new[] { "t1" }) && blanks[0].Summary == "" && blanks[1].Summary == "single t1" && blanks[0].Error == null, "blank texts need no call; no batch call means one at a time");
                        }),

                    new TestCaseDescriptor("SummaryBatching", "NativeProcessor_BatchesAndFallsBack", "The native processor sends numbered cells in one call with the summarization prompt and re-asks only for the cell the reply left out",
                        executeAsync: async ct =>
                        {
                            using (StubModelServer stub = new StubModelServer())
                            {
                                stub.ChatQueue.Enqueue("```json\n[{\"n\":3,\"summary\":\"Gamma summary.\"},{\"n\":1,\"summary\":\"Alpha summary.\"}]\n```");
                                stub.ChatQueue.Enqueue("Beta summary.");
                                await using (DatabaseDriverBase db = await TestDatabase.CreateAsync(ct))
                                {
                                    ModelRunner runner = await db.ModelRunners.CreateAsync(new ModelRunner
                                    {
                                        Name = "stub-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                                        Provider = ModelRunnerProviderEnum.Ollama,
                                        BaseUrl = stub.BaseUrl,
                                        ApiType = "Ollama",
                                        Capabilities = new List<ModelCapabilityEnum> { ModelCapabilityEnum.Completion },
                                        DefaultModel = "stub",
                                        Active = true,
                                        HealthCheckEnabled = false
                                    }, ct);
                                    LoggingModule logging = new LoggingModule();
                                    logging.Settings.EnableConsole = false;
                                    NativeSemanticProcessor processor = new NativeSemanticProcessor(db, new Aes256Cipher("test-signing-key"), logging);

                                    List<SummaryResult> results = await processor.SummarizeBatchAsync(new List<string> { "alpha passage text", "beta passage text", "gamma passage text" }, "Summarize with care.", runner.Id, ct);
                                    Check(stub.ChatRequestCount == 2, "one batched call and one single call (" + stub.ChatRequestCount + ")");
                                    Check(results.Select(r => r.Summary).SequenceEqual(new[] { "Alpha summary.", "Beta summary.", "Gamma summary." }), "mapped by number: " + String.Join(" | ", results.Select(r => r.Summary)));
                                    Check(results[0].Batched && !results[1].Batched && results[2].Batched, "the left-out cell came from the single call");
                                    Check(stub.LastChatBody.Contains("beta passage text", StringComparison.Ordinal) && !stub.LastChatBody.Contains("alpha passage text", StringComparison.Ordinal), "the fallback asks only about the left-out cell");

                                    List<SummaryResult> none = await processor.SummarizeBatchAsync(new List<string> { "x", "y" }, null, "mr_missing", ct);
                                    Check(none.Count == 2 && none.All(r => r.Summary == "" && r.Error == null), "no endpoint: empty summaries, as the single call returns");
                                }
                            }
                        })
                });
        }

        private static List<string> Texts(int count, int length)
        {
            List<string> texts = new List<string>();
            for (int i = 0; i < count; i++) texts.Add(new string((char)('a' + (i % 26)), length));
            return texts;
        }

        private static string Sizes(List<List<int>> batches)
        {
            return String.Join(",", batches.Select(b => b.Count));
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
