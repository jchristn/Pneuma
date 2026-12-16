namespace Test.Shared.Suites
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net.Http;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Graph.Resolution;
    using Pneuma.Core.Ingestion.Enums;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Ingestion.Models;
    using Pneuma.Core.Models;
    using SyslogLogging;
    using Test.Shared.Support;
    using Touchstone.Core;

    /// <summary>
    /// Entity resolution: name normalization and scoring, the model verdict parser, alias, similarity, and model decisions,
    /// remembered Distinct pairs, the ingestion stage end to end, concurrent jobs naming one entity, manual node merge with
    /// revert, and the review queue over REST and MCP.
    /// </summary>
    public static class EntityResolutionSuite
    {
        /// <summary>Build the suite.</summary>
        /// <returns>Suite descriptor.</returns>
        public static TestSuiteDescriptor Build()
        {
            return new TestSuiteDescriptor(
                suiteId: "EntityResolution",
                displayName: "Entity resolution",
                cases: new List<TestCaseDescriptor>
                {
                    new TestCaseDescriptor("EntityResolution", "Normalize_FoldsVariants", "Case, diacritics, punctuation, honorifics, trailing parentheticals, corporate suffixes, and a leading 'The' are folded",
                        executeAsync: ct =>
                        {
                            Equal(EntityNameNormalizer.Normalize("Dr. Ada Lovelace (mathematician)"), "ada lovelace");
                            Equal(EntityNameNormalizer.Normalize("ADA LOVELACE"), "ada lovelace");
                            Equal(EntityNameNormalizer.Normalize("Café Müller"), "cafe muller");
                            Equal(EntityNameNormalizer.Normalize("The Acme Corporation, Inc."), "acme");
                            Equal(EntityNameNormalizer.Normalize("I.B.M."), "ibm");
                            Equal(EntityNameNormalizer.Normalize("O'Brien & Sons"), "obrien and sons");
                            Equal(EntityNameNormalizer.Normalize("The"), "the");
                            Equal(EntityNameNormalizer.Normalize("   "), "");
                            string? key = EntityNameNormalizer.AliasKey("Ada Lovelace");
                            Equal(key ?? "", Ontology.AliasTagPrefix + "ada lovelace");
                            string? longKey = EntityNameNormalizer.AliasKey(new string('x', 400) + " name");
                            Check(longKey != null && longKey.Length <= Ontology.AliasTagPrefix.Length + EntityNameNormalizer.MaxAliasKeyLength, "a long alias key is shortened: " + (longKey?.Length ?? 0));
                            Check(longKey != EntityNameNormalizer.AliasKey(new string('x', 400) + " other"), "shortened keys stay distinct");
                            return Task.CompletedTask;
                        }),

                    new TestCaseDescriptor("EntityResolution", "Similarity_InitialsAcronymsAndDistinguishers", "Jaro-Winkler, initials, and acronyms score variants high; generations and numbers cap the score; unrelated names score low",
                        executeAsync: ct =>
                        {
                            Check(EntityNameSimilarity.Score("Ada Lovelace", "ada lovelace") >= 0.999, "same name after normalization");
                            Near(EntityNameSimilarity.Score("A. Lovelace", "Ada Lovelace"), EntityNameSimilarity.InitialsScore, "initials");
                            Near(EntityNameSimilarity.Score("IBM", "International Business Machines"), EntityNameSimilarity.AcronymScore, "acronym");
                            Near(EntityNameSimilarity.Score("NASA", "National Aeronautics and Space Administration"), EntityNameSimilarity.AcronymScore, "acronym with a stop word");
                            Check(EntityNameSimilarity.Score("John Smith Jr.", "John Smith Sr.") <= EntityNameSimilarity.DistinguishedCap, "generations differ");
                            Check(EntityNameSimilarity.Score("Windows 10", "Windows 11") <= EntityNameSimilarity.DistinguishedCap, "numbers differ");
                            Check(EntityNameSimilarity.Score("Ada Lovelace", "Charles Babbage") < 0.7, "unrelated names");
                            Check(EntityNameSimilarity.Score("Jon Smith", "John Smith") >= 0.85, "a spelling variant is in the review band or above");
                            Check(EntityNameSimilarity.Score("", "x") == 0.0, "empty names score zero");
                            return Task.CompletedTask;
                        }),

                    new TestCaseDescriptor("EntityResolution", "Verdict_ParsesLeniently", "Batched answers parse per mention: labels, none, unsure, fences, think blocks, quoted and percent confidences, 'Option B', positions; a missing, repeated, unknown-label, or unreadable entry is unsure for that mention only",
                        executeAsync: ct =>
                        {
                            EntityJudgeBatchRequest request = Batch(3, 2);
                            List<EntityJudgeVerdict> clean = EntityJudgeParser.ParseBatch(
                                "[{\"mention\":1,\"choice\":\"B\",\"confidence\":0.93,\"reason\":\"Same \\\"Ada\\\".\"},{\"mention\":2,\"choice\":\"none\",\"confidence\":0.8},{\"mention\":3,\"choice\":\"unsure\",\"confidence\":0.4}]", request);
                            Answer(clean[0], EntityJudgeAnswerEnum.Yes, 0.93, "B");
                            Check(clean[0].Reason == "Same \"Ada\".", "the reason is unescaped: " + clean[0].Reason);
                            Answer(clean[1], EntityJudgeAnswerEnum.No, 0.8, null);
                            Answer(clean[2], EntityJudgeAnswerEnum.Unsure, 0.4, null);

                            List<EntityJudgeVerdict> messy = EntityJudgeParser.ParseBatch(
                                "<think>hmm {\"mention\":1,\"choice\":\"none\"}</think>```json\n[{\"mention\": \"3\", \"choice\": \"Option A\", \"confidence\": \"85%\"},\n {\"n\": 1, \"answer\": \"b\"},\n {\"mention\": 2, \"choice\": 2, \"confidence\": 0.9}]\n```", request);
                            Answer(messy[0], EntityJudgeAnswerEnum.Yes, 0.5, "B");
                            Answer(messy[1], EntityJudgeAnswerEnum.Yes, 0.9, "B");
                            Answer(messy[2], EntityJudgeAnswerEnum.Yes, 0.85, "A");

                            List<EntityJudgeVerdict> partial = EntityJudgeParser.ParseBatch(
                                "[{\"mention\":1,\"choice\":\"D\",\"confidence\":0.9},{\"mention\":2,\"choice\":\"perhaps\",\"confidence\":0.9},{\"mention\":3,\"choice\":\"A\",\"confidence\":0.9},{\"mention\":3,\"choice\":\"B\",\"confidence\":0.9},{\"mention\":7,\"choice\":\"A\"}]", request);
                            Check(partial[0].Answer == EntityJudgeAnswerEnum.Unsure && partial[0].Reason!.Contains("not offered", StringComparison.Ordinal), "a label that was not offered is unsure: " + partial[0].Reason);
                            Check(partial[1].Answer == EntityJudgeAnswerEnum.Unsure, "an unreadable choice is unsure");
                            Check(partial[2].Answer == EntityJudgeAnswerEnum.Unsure && partial[2].Reason!.Contains("more than once", StringComparison.Ordinal), "a repeated mention is unsure");

                            List<EntityJudgeVerdict> missing = EntityJudgeParser.ParseBatch("[{\"mention\":2,\"choice\":\"A\",\"confidence\":0.9}]", request);
                            Check(missing[0].Answer == EntityJudgeAnswerEnum.Unsure && missing[2].Answer == EntityJudgeAnswerEnum.Unsure, "missing entries are unsure");
                            Answer(missing[1], EntityJudgeAnswerEnum.Yes, 0.9, "A");

                            foreach (string? garbage in new string?[] { "I cannot tell from this.", "", null })
                            {
                                List<EntityJudgeVerdict> none = EntityJudgeParser.ParseBatch(garbage, request);
                                Check(none.Count == 3 && none.All(v => v.Answer == EntityJudgeAnswerEnum.Unsure && v.Confidence == 0.0), "'" + garbage + "' is unsure for every mention");
                            }

                            EntityJudgeBatchRequest single = Batch(1, 1);
                            Answer(EntityJudgeParser.ParseBatch("{\"choice\": \"yes\", \"confidence\": 0.9}", single)[0], EntityJudgeAnswerEnum.Yes, 0.9, "A");
                            Check(EntityJudgeParser.ParseBatch("[{\"mention\":1,\"choice\":\"yes\"}]", Batch(1, 2))[0].Answer == EntityJudgeAnswerEnum.Unsure, "a yes without a label is unsure when there are several options");
                            return Task.CompletedTask;
                        }),

                    new TestCaseDescriptor("EntityResolution", "ModelJudge_AsksTheRunner", "The model judge sends both entities to the runner with the entity.resolve prompt and reads its answer; a bad reply is unsure",
                        executeAsync: async ct =>
                        {
                            using (StubModelServer stub = new StubModelServer { ChatText = "{\"same\":\"yes\",\"confidence\":0.9,\"reason\":\"Initials of the same person.\"}" })
                            {
                                ModelRunner runner = new ModelRunner
                                {
                                    Name = "stub-judge",
                                    Provider = ModelRunnerProviderEnum.Ollama,
                                    BaseUrl = stub.BaseUrl,
                                    ApiType = "Ollama",
                                    Capabilities = new List<ModelCapabilityEnum> { ModelCapabilityEnum.Completion },
                                    DefaultModel = "stub",
                                    Active = true
                                };
                                LoggingModule logging = new LoggingModule();
                                logging.Settings.EnableConsole = false;
                                ModelEntityJudge judge = new ModelEntityJudge(runner, null, null, logging);
                                EntityJudgeBatchRequest request = new EntityJudgeBatchRequest();
                                EntityJudgeMention mention = new EntityJudgeMention { Number = 1, CandidateName = "A. Lovelace", CandidateType = "Person", CandidateContext = "wrote the first program" };
                                mention.Options.Add(new EntityJudgeOption { Label = "A", Name = "Ada Lovelace", Type = "Person", Context = "Related to: Analytical Engine (Machine)." });
                                mention.Options.Add(new EntityJudgeOption { Label = "B", Name = "Anne Lovelace", Type = "Person" });
                                request.Mentions.Add(mention);
                                request.Mentions.Add(new EntityJudgeMention { Number = 2, CandidateName = "G. Hopper", CandidateType = "Person", Options = new List<EntityJudgeOption> { new EntityJudgeOption { Label = "A", Name = "Grace Hopper", Type = "Person" } } });

                                stub.ChatText = "[{\"mention\":1,\"choice\":\"A\",\"confidence\":0.9,\"reason\":\"Initials of the same person.\"},{\"mention\":2,\"choice\":\"none\",\"confidence\":0.8}]";
                                List<EntityJudgeVerdict> verdicts = await judge.JudgeBatchAsync(request, ct);
                                Check(verdicts.Count == 2 && verdicts[0].Answer == EntityJudgeAnswerEnum.Yes && verdicts[0].Option == "A" && Math.Abs(verdicts[0].Confidence - 0.9) < 0.001, "the runner's choice is read: " + verdicts[0].Answer);
                                Check(verdicts[1].Answer == EntityJudgeAnswerEnum.No, "the second mention's none is read");
                                Check(stub.ChatRequestCount == 1, "one call for the batch");
                                Check(stub.LastChatBody.Contains("A. Lovelace", StringComparison.Ordinal) && stub.LastChatBody.Contains("Analytical Engine", StringComparison.Ordinal)
                                    && stub.LastChatBody.Contains("G. Hopper", StringComparison.Ordinal) && stub.LastChatBody.Contains("Anne Lovelace", StringComparison.Ordinal), "every mention, option, and context is sent");
                                Check(stub.LastChatBody.Contains("same real-world entity", StringComparison.Ordinal), "the entity.resolve prompt is the system prompt");

                                stub.ChatText = "The weather is nice.";
                                List<EntityJudgeVerdict> garbage = await judge.JudgeBatchAsync(request, ct);
                                Check(garbage.Count == 2 && garbage.All(v => v.Answer == EntityJudgeAnswerEnum.Unsure), "an unreadable reply is unsure for every mention");
                                Check(ModelEntityJudge.MaxTokensFor(8) > ModelEntityJudge.MaxTokensFor(1) && ModelEntityJudge.MaxTokensFor(1000) == ModelEntityJudge.MaxTokensPerCall, "the token budget scales with the batch and is capped");
                            }

                            await using (DatabaseDriverBase db = await TestDatabase.CreateAsync(ct))
                            {
                                Prompt? seeded = await db.Prompts.ReadByKeyAsync(null, ModelEntityJudge.PromptKey, ct);
                                Check(seeded != null && seeded.Content == ModelEntityJudge.DefaultPrompt, "the entity.resolve prompt is seeded");

                                seeded!.Content = ModelEntityJudge.PreviousPrompt;
                                await db.Prompts.UpdateAsync(seeded, ct);
                                await FirstBootSeeder.SeedAsync(db, new SeedOptions { OllamaBaseUrl = "http://127.0.0.1:9" }, new Pneuma.Core.Security.Aes256Cipher("pneuma-test-signing-key-0001"), ct);
                                Prompt? healed = await db.Prompts.ReadByKeyAsync(null, ModelEntityJudge.PromptKey, ct);
                                Check(healed != null && healed.Content == ModelEntityJudge.DefaultPrompt, "the previous pairwise default is upgraded to the batch prompt");

                                healed!.Content = ModelEntityJudge.PreviousPrompt + " Be strict.";
                                await db.Prompts.UpdateAsync(healed, ct);
                                await FirstBootSeeder.SeedAsync(db, new SeedOptions { OllamaBaseUrl = "http://127.0.0.1:9" }, new Pneuma.Core.Security.Aes256Cipher("pneuma-test-signing-key-0001"), ct);
                                Prompt? kept = await db.Prompts.ReadByKeyAsync(null, ModelEntityJudge.PromptKey, ct);
                                Check(kept != null && kept.Content!.EndsWith("Be strict.", StringComparison.Ordinal), "an edited prompt is left alone");
                            }
                        }),

                    new TestCaseDescriptor("EntityResolution", "Resolver_AliasSimilarityModelAndReview", "Exact names are left to the merge, aliases and near-identical names resolve, the model confirms, refuses, or doubts the review band, and weak matches stay new",
                        executeAsync: async ct =>
                        {
                            await using (DatabaseDriverBase db = await TestDatabase.CreateAsync(ct))
                            {
                                FakeLiteGraphClient graph = new FakeLiteGraphClient();
                                string tenantId = "ten_er";
                                string subjectId = "sub_er";
                                GraphNode ada = await Seed(graph, tenantId, subjectId, "Person", "Ada Lovelace");
                                ada.Tags[Ontology.TagAliases] = "[\"Countess of Lovelace\"]";
                                ada.Tags[EntityNameNormalizer.AliasKey("Countess of Lovelace")!] = EntityAliases.AliasKeyValue;
                                await graph.UpdateNodeAsync(ada);
                                GraphNode babbage = await Seed(graph, tenantId, subjectId, "Person", "Charles Babbage");
                                GraphNode hopper = await Seed(graph, tenantId, subjectId, "Person", "Grace Hopper");
                                GraphNode turing = await Seed(graph, tenantId, subjectId, "Person", "Alan Turing");

                                FakeEntityJudge judge = new FakeEntityJudge()
                                    .Answer("A. Lovelace", EntityJudgeAnswerEnum.Yes, 0.9)
                                    .Answer("C. Babbage", EntityJudgeAnswerEnum.No, 0.9)
                                    .Answer("G. Hopper", EntityJudgeAnswerEnum.Unsure, 0.5)
                                    .Answer("A. Turing", EntityJudgeAnswerEnum.Yes, 0.4);
                                CandidateSubgraph subgraph = Candidates(
                                    "Ada Lovelace", "Countess of Lovelace", "Dr. Ada Lovelace", "A. Lovelace", "C. Babbage", "G. Hopper", "A. Turing", "Edsger Dijkstra", "Edsger W. Dijkstra (computer scientist)");
                                EntityResolver resolver = new EntityResolver(graph, db, new EntityResolutionSettings(), judge);
                                EntityResolutionOutcome outcome = await resolver.ResolveAsync(subgraph, tenantId, subjectId, "job_1", null, null, ct);

                                Check(outcome.Exact == 1 && subgraph.Nodes[0].ResolvedNodeId == null, "an exact name is left to the merge");
                                Check(subgraph.Nodes[1].ResolvedNodeId == ada.Id && outcome.Alias == 1, "an alias resolves");
                                Check(subgraph.Nodes[2].ResolvedNodeId == ada.Id && outcome.Similarity == 1, "an honorific variant resolves by similarity");
                                Check(subgraph.Nodes[3].ResolvedNodeId == ada.Id && outcome.Model == 1, "the model confirms initials");
                                Check(subgraph.Nodes[4].ResolvedNodeId == null && outcome.Distinct == 1, "the model's no keeps the pair apart");
                                Check(subgraph.Nodes[5].ResolvedNodeId == null && subgraph.Nodes[6].ResolvedNodeId == null && outcome.Review == 2, "unsure and low-confidence answers are queued (review " + outcome.Review + ")");
                                Check(subgraph.Nodes[7].ResolvedNodeId == null, "a name like nothing stays new");
                                Check(String.Equals(subgraph.Nodes[8].CanonicalName, "Edsger Dijkstra", StringComparison.Ordinal) && outcome.WithinJob == 1, "a second mention in the same job folds into the first: " + subgraph.Nodes[8].CanonicalName);
                                Check(judge.Calls == 1 && outcome.ModelCalls == 1, "the review band is asked about in one batched call (" + judge.Calls + " calls)");
                                EntityJudgeBatchRequest asked = judge.Requests.Single();
                                Check(asked.Mentions.Count == 4 && asked.Mentions.Select(m => m.Number).SequenceEqual(new[] { 1, 2, 3, 4 }), "only the review band is asked about, numbered from 1");
                                Check(asked.Mentions[0].CandidateName == "A. Lovelace" && asked.Mentions[0].Options[0].Label == "A" && asked.Mentions[0].Options[0].Name == "Ada Lovelace", "the judge sees the mention and its options");

                                Check(!outcome.Pending.Any(p => p.Record.CandidateName == "Ada Lovelace"), "an exact match records nothing");
                                Check(outcome.Pending.Any(p => p.Record.CandidateName == "Countess of Lovelace") == false, "an alias the node already knows records nothing");
                                PendingEntityResolution model = outcome.Pending.Single(p => p.Record.CandidateName == "A. Lovelace");
                                Check(model.Record.Method == EntityResolutionMethodEnum.Model && model.Record.Decision == EntityResolutionDecisionEnum.Merged && !model.NeedsCreatedNode, "a model merge is recorded");
                                PendingEntityResolution distinct = outcome.Pending.Single(p => p.Record.CandidateName == "C. Babbage");
                                Check(distinct.Record.Decision == EntityResolutionDecisionEnum.Distinct && distinct.Record.MatchedNodeId == babbage.Id && distinct.NeedsCreatedNode, "a Distinct pair is recorded with the matched node");
                                PendingEntityResolution review = outcome.Pending.Single(p => p.Record.CandidateName == "G. Hopper");
                                Check(review.Record.Decision == EntityResolutionDecisionEnum.Review && review.Record.MatchedNodeId == hopper.Id && review.Record.Reason!.StartsWith("Model: unsure", StringComparison.Ordinal), "an unsure pair is queued with the model's reason");
                                Check(outcome.Pending.Single(p => p.Record.CandidateName == "A. Turing").Record.MatchedNodeId == turing.Id, "a low-confidence yes is queued too");

                                // Without the model, the review band is queued by similarity alone.
                                FakeEntityJudge unused = new FakeEntityJudge();
                                CandidateSubgraph again = Candidates("A. Lovelace");
                                EntityResolutionOutcome noModel = await new EntityResolver(graph, db, new EntityResolutionSettings { UseModel = false }, unused).ResolveAsync(again, tenantId, subjectId, "job_2", null, null, ct);
                                Check(unused.Calls == 0 && noModel.Review == 1 && noModel.Pending[0].Record.Method == EntityResolutionMethodEnum.Similarity, "with UseModel off the pair is queued without asking");

                                // A per-job budget of model calls.
                                FakeEntityJudge budget = new FakeEntityJudge();
                                await new EntityResolver(graph, db, new EntityResolutionSettings { MaxModelCallsPerJob = 1 }, budget).ResolveAsync(Candidates("G. Hopper", "A. Turing"), tenantId, subjectId, "job_3", null, null, ct);
                                Check(budget.Calls == 1, "the model call budget is honored (" + budget.Calls + ")");
                            }
                        }),

                    new TestCaseDescriptor("EntityResolution", "Batch_ChoosesAnotherOption", "A mention resolves to the option the model picks (B), not the best-scoring one",
                        executeAsync: async ct =>
                        {
                            await using (DatabaseDriverBase db = await TestDatabase.CreateAsync(ct))
                            {
                                FakeLiteGraphClient graph = new FakeLiteGraphClient();
                                GraphNode john = await Seed(graph, "ten_b", "sub_b", "Person", "John Smith");
                                GraphNode jane = await Seed(graph, "ten_b", "sub_b", "Person", "Jane Smith");
                                FakeEntityJudge judge = new FakeEntityJudge().Answer("J. Smith", EntityJudgeAnswerEnum.Yes, 0.9, "B");
                                CandidateSubgraph subgraph = Candidates("J. Smith");
                                EntityResolutionOutcome outcome = await new EntityResolver(graph, db, new EntityResolutionSettings(), judge).ResolveAsync(subgraph, "ten_b", "sub_b", "job_1", null, null, ct);

                                EntityJudgeMention asked = judge.Requests.Single().Mentions.Single();
                                Check(asked.Options.Count == 2 && asked.Options[0].Score >= asked.Options[1].Score, "both people are offered, best first");
                                GraphNode expected = asked.Options[1].Name == john.Name ? john : jane;
                                Check(subgraph.Nodes[0].ResolvedNodeId == expected.Id && outcome.Model == 1, "the mention resolves to option B: " + subgraph.Nodes[0].ResolvedNodeId);
                                PendingEntityResolution merged = outcome.Pending.Single();
                                Check(merged.Record.MatchedNodeId == expected.Id && merged.Record.Method == EntityResolutionMethodEnum.Model && merged.Record.Decision == EntityResolutionDecisionEnum.Merged, "the merge names option B");
                            }
                        }),

                    new TestCaseDescriptor("EntityResolution", "Batch_NoneRemembersEveryOption", "A confident 'none' records every option shown as Distinct, and no option is suggested again",
                        executeAsync: async ct =>
                        {
                            await using (DatabaseDriverBase db = await TestDatabase.CreateAsync(ct))
                            {
                                FakeLiteGraphClient graph = new FakeLiteGraphClient();
                                GraphNode john = await Seed(graph, "ten_n", "sub_n", "Person", "John Smith");
                                GraphNode jane = await Seed(graph, "ten_n", "sub_n", "Person", "Jane Smith");
                                FakeEntityJudge judge = new FakeEntityJudge().Answer("J. Smith", EntityJudgeAnswerEnum.No, 0.9);
                                CandidateSubgraph subgraph = Candidates("J. Smith", "J. Smith");
                                EntityResolutionOutcome first = await new EntityResolver(graph, db, new EntityResolutionSettings(), judge).ResolveAsync(subgraph, "ten_n", "sub_n", "job_1", null, null, ct);
                                Check(judge.Calls == 1 && judge.Requests.Single().Mentions.Count == 1, "a name extracted twice is asked about once");
                                Check(first.Distinct == 2 && first.Review == 0 && subgraph.Nodes.All(n => n.ResolvedNodeId == null), "both options are judged different and the mention is new");
                                List<PendingEntityResolution> distinct = first.Pending.Where(p => p.Record.Decision == EntityResolutionDecisionEnum.Distinct).ToList();
                                Check(distinct.Count == 2 && distinct.Any(p => p.Record.MatchedNodeId == john.Id) && distinct.Any(p => p.Record.MatchedNodeId == jane.Id), "a Distinct record per option");
                                foreach (PendingEntityResolution pending in distinct)
                                {
                                    pending.Record.CreatedNodeId = "node_new";
                                    await db.EntityResolutions.CreateAsync(pending.Record, ct);
                                }

                                EntityResolutionOutcome second = await new EntityResolver(graph, db, new EntityResolutionSettings(), judge).ResolveAsync(Candidates("J. Smith"), "ten_n", "sub_n", "job_2", null, null, ct);
                                Check(judge.Calls == 1 && second.DistinctSkipped == 2 && second.Pending.Count == 0 && second.New == 1, "neither option is suggested again (skipped " + second.DistinctSkipped + ")");
                            }
                        }),

                    new TestCaseDescriptor("EntityResolution", "Batch_MalformedEntryAffectsOnlyItsMention", "An unreadable entry or an unknown label queues only its mention; the batch's other answers stand; a failed call queues the whole batch",
                        executeAsync: async ct =>
                        {
                            await using (DatabaseDriverBase db = await TestDatabase.CreateAsync(ct))
                            {
                                FakeLiteGraphClient graph = new FakeLiteGraphClient();
                                GraphNode ada = await Seed(graph, "ten_m", "sub_m", "Person", "Ada Lovelace");
                                GraphNode hopper = await Seed(graph, "ten_m", "sub_m", "Person", "Grace Hopper");
                                GraphNode turing = await Seed(graph, "ten_m", "sub_m", "Person", "Alan Turing");
                                FakeEntityJudge judge = new FakeEntityJudge
                                {
                                    RawReply = "[{\"mention\":1,\"choice\":\"A\",\"confidence\":0.9,\"reason\":\"initials\"},{\"mention\":2,\"choice\":\"perhaps\"},{\"mention\":3,\"choice\":\"Z\",\"confidence\":0.95}]"
                                };
                                CandidateSubgraph subgraph = Candidates("A. Lovelace", "G. Hopper", "A. Turing");
                                EntityResolutionOutcome outcome = await new EntityResolver(graph, db, new EntityResolutionSettings(), judge).ResolveAsync(subgraph, "ten_m", "sub_m", "job_1", null, null, ct);
                                Check(judge.Calls == 1, "one call");
                                Check(subgraph.Nodes[0].ResolvedNodeId == ada.Id && outcome.Model == 1, "the readable entry resolves its mention");
                                Check(subgraph.Nodes[1].ResolvedNodeId == null && subgraph.Nodes[2].ResolvedNodeId == null && outcome.Review == 2, "the unreadable entry and the unknown label are queued (review " + outcome.Review + ")");
                                PendingEntityResolution unknown = outcome.Pending.Single(p => p.Record.CandidateName == "A. Turing");
                                Check(unknown.Record.Decision == EntityResolutionDecisionEnum.Review && unknown.Record.MatchedNodeId == turing.Id && unknown.Record.Reason!.Contains("not offered", StringComparison.Ordinal), "an unknown label is unsure: " + unknown.Record.Reason);
                                Check(outcome.Pending.Single(p => p.Record.CandidateName == "G. Hopper").Record.MatchedNodeId == hopper.Id, "the unreadable mention is queued against its best option");

                                FakeEntityJudge failing = new FakeEntityJudge { Fail = true };
                                EntityResolutionOutcome failed = await new EntityResolver(graph, db, new EntityResolutionSettings(), failing).ResolveAsync(Candidates("A. Lovelace", "G. Hopper"), "ten_m", "sub_m", "job_2", null, null, ct);
                                Check(failing.Calls == 1 && failed.Review == 2 && failed.Model == 0, "a failed call queues the batch");
                                Check(failed.Pending.All(p => p.Record.Method == EntityResolutionMethodEnum.Model && p.Record.Reason!.Contains("The model call failed", StringComparison.Ordinal)), "with the failure as the reason");
                            }
                        }),

                    new TestCaseDescriptor("EntityResolution", "Batch_SplitsByMentionsPerCallAndHonorsCallCap", "Ten review-band mentions go out in two calls of at most eight; past the call cap the rest are queued without asking",
                        executeAsync: async ct =>
                        {
                            await using (DatabaseDriverBase db = await TestDatabase.CreateAsync(ct))
                            {
                                FakeLiteGraphClient graph = new FakeLiteGraphClient();
                                string[] people = new[] { "Ada Lovelace", "Charles Babbage", "Grace Hopper", "Alan Turing", "Edsger Dijkstra", "Donald Knuth", "Barbara Liskov", "Margaret Hamilton", "Dennis Ritchie", "Radia Perlman" };
                                List<string> mentions = new List<string>();
                                foreach (string person in people)
                                {
                                    await Seed(graph, "ten_s", "sub_s", "Person", person);
                                    string[] parts = person.Split(' ');
                                    mentions.Add(parts[0].Substring(0, 1) + ". " + parts[1]);
                                }

                                FakeEntityJudge judge = new FakeEntityJudge { Default = new EntityJudgeVerdict { Answer = EntityJudgeAnswerEnum.Yes, Option = "A", Confidence = 0.9 } };
                                CandidateSubgraph subgraph = Candidates(mentions.ToArray());
                                EntityResolutionOutcome outcome = await new EntityResolver(graph, db, new EntityResolutionSettings(), judge).ResolveAsync(subgraph, "ten_s", "sub_s", "job_1", null, null, ct);
                                List<EntityJudgeBatchRequest> requests = judge.Requests.ToList();
                                Check(judge.Calls == 2 && outcome.ModelCalls == 2, "ten mentions take two calls (" + judge.Calls + ")");
                                Check(requests[0].Mentions.Count == 8 && requests[1].Mentions.Count == 2, "eight then two: " + String.Join(", ", requests.Select(r => r.Mentions.Count)) + " (asked " + String.Join(", ", requests.SelectMany(r => r.Mentions).Select(m => m.CandidateName)) + "; outcome similarity " + outcome.Similarity + ", alias " + outcome.Alias + ", new " + outcome.New + ")");
                                Check(requests[1].Mentions.Select(m => m.Number).SequenceEqual(new[] { 1, 2 }), "each call numbers its mentions from 1");
                                Check(outcome.Model == 10 && subgraph.Nodes.All(n => n.ResolvedNodeId != null), "every mention resolved");

                                FakeEntityJudge capped = new FakeEntityJudge { Default = new EntityJudgeVerdict { Answer = EntityJudgeAnswerEnum.Yes, Option = "A", Confidence = 0.9 } };
                                CandidateSubgraph three = Candidates(mentions[0], mentions[1], mentions[2]);
                                EntityResolutionSettings settings = new EntityResolutionSettings { MaxMentionsPerCall = 2, MaxModelCallsPerJob = 1 };
                                EntityResolutionOutcome overflow = await new EntityResolver(graph, db, settings, capped).ResolveAsync(three, "ten_s", "sub_s", "job_2", null, null, ct);
                                Check(capped.Calls == 1 && overflow.Model == 2 && overflow.Review == 1, "the call cap queues the overflow (model " + overflow.Model + ", review " + overflow.Review + ")");
                                PendingEntityResolution queued = overflow.Pending.Single(p => p.Record.Decision == EntityResolutionDecisionEnum.Review);
                                Check(queued.Record.CandidateName == mentions[2] && queued.Record.Method == EntityResolutionMethodEnum.Similarity && queued.Record.Reason!.Contains("model calls are used up", StringComparison.Ordinal), "the overflow is queued by similarity: " + queued.Record.Reason);
                            }
                        }),

                    new TestCaseDescriptor("EntityResolution", "Distinct_RememberedAcrossJobs", "A pair judged different is stored and never put to the model again; a person's Distinct survives job deletion",
                        executeAsync: async ct =>
                        {
                            await using (DatabaseDriverBase db = await TestDatabase.CreateAsync(ct))
                            {
                                FakeLiteGraphClient graph = new FakeLiteGraphClient();
                                string tenantId = "ten_d";
                                string subjectId = "sub_d";
                                GraphNode babbage = await Seed(graph, tenantId, subjectId, "Person", "Charles Babbage");
                                FakeEntityJudge judge = new FakeEntityJudge().Answer("C. Babbage", EntityJudgeAnswerEnum.No, 0.95);

                                EntityResolutionOutcome first = await new EntityResolver(graph, db, new EntityResolutionSettings(), judge).ResolveAsync(Candidates("C. Babbage"), tenantId, subjectId, "job_1", null, null, ct);
                                Check(judge.Calls == 1 && first.Distinct == 1, "the first job asks the model");
                                EntityResolution record = first.Pending.Single().Record;
                                record.CreatedNodeId = "node_new";
                                await db.EntityResolutions.CreateAsync(record, ct);

                                EntityResolutionOutcome second = await new EntityResolver(graph, db, new EntityResolutionSettings(), judge).ResolveAsync(Candidates("C. Babbage"), tenantId, subjectId, "job_2", null, null, ct);
                                Check(judge.Calls == 1, "the remembered pair is not put to the model again");
                                Check(second.DistinctSkipped == 1 && second.Pending.Count == 0 && second.New == 1, "the remembered pair is skipped and the mention stays new");

                                // A person's Distinct outlives deletion of the job that raised it; a model's does not.
                                EntityResolution person = NewRecord(tenantId, subjectId, "job_9", "B. Charles", babbage.Id, EntityResolutionDecisionEnum.Distinct);
                                person.DecidedByUserId = "usr_x";
                                person.DecidedUtc = DateTime.UtcNow;
                                await db.EntityResolutions.CreateAsync(person, ct);
                                await db.EntityResolutions.CreateAsync(NewRecord(tenantId, subjectId, "job_9", "Chas. Babbage", babbage.Id, EntityResolutionDecisionEnum.Distinct), ct);
                                await db.EntityResolutions.DeleteByJobAsync(tenantId, "job_9", false, ct);
                                List<EntityResolution> left = await db.EntityResolutions.EnumerateBySubjectAsync(tenantId, subjectId, EntityResolutionDecisionEnum.Distinct, 0, 100, ct);
                                Check(left.Any(r => r.Id == person.Id) && !left.Any(r => r.CandidateName == "Chas. Babbage"), "job delete keeps the person's Distinct only");
                            }
                        }),

                    new TestCaseDescriptor("EntityResolution", "Database_CrudFilterAndCascade", "Outcomes are stored with typed fields, filtered by decision, paged, decided, cleared per job attempt, and removed with the subject",
                        executeAsync: async ct =>
                        {
                            await using (DatabaseDriverBase db = await TestDatabase.CreateAsync(ct))
                            {
                                Tenant tenant = await db.Tenants.CreateAsync(new Tenant { Name = "ErDb" }, ct);
                                Tenant other = await db.Tenants.CreateAsync(new Tenant { Name = "ErOther" }, ct);
                                EntityResolution review = NewRecord(tenant.Id, "sub_1", "job_1", "A. Lovelace", "node_1", EntityResolutionDecisionEnum.Review);
                                review.Score = 0.92;
                                review.Reason = "Model: unsure";
                                review.CreatedNodeId = "node_2";
                                await db.EntityResolutions.CreateAsync(review, ct);
                                await db.EntityResolutions.CreateAsync(NewRecord(tenant.Id, "sub_1", "job_1", "Dr. Ada Lovelace", "node_1", EntityResolutionDecisionEnum.Merged), ct);
                                await db.EntityResolutions.CreateAsync(NewRecord(tenant.Id, "sub_1", "job_2", "Lovelace", "node_1", EntityResolutionDecisionEnum.Review), ct);
                                await db.EntityResolutions.CreateAsync(NewRecord(tenant.Id, "sub_2", "job_3", "Other", "node_9", EntityResolutionDecisionEnum.Review), ct);

                                EntityResolution? read = await db.EntityResolutions.ReadAsync(tenant.Id, review.Id, ct);
                                Check(read != null && read.CandidateName == "A. Lovelace" && read.CreatedNodeId == "node_2" && Math.Abs(read.Score - 0.92) < 0.0001
                                    && read.Method == EntityResolutionMethodEnum.Similarity && read.Decision == EntityResolutionDecisionEnum.Review && read.JobId == "job_1", "fields round-trip");
                                Check(await db.EntityResolutions.ReadAsync(other.Id, review.Id, ct) == null, "another tenant cannot read it");
                                Check(await db.EntityResolutions.CountBySubjectAsync(tenant.Id, "sub_1", null, ct) == 3, "count by subject");
                                Check(await db.EntityResolutions.CountBySubjectAsync(tenant.Id, "sub_1", EntityResolutionDecisionEnum.Review, ct) == 2, "count by decision");
                                Check((await db.EntityResolutions.EnumerateBySubjectAsync(tenant.Id, "sub_1", null, 1, 1, ct)).Count == 1, "paging");

                                read!.Decision = EntityResolutionDecisionEnum.Distinct;
                                read.DecidedByUserId = "usr_1";
                                read.DecidedUtc = DateTime.UtcNow;
                                read.Reason = "different people";
                                await db.EntityResolutions.UpdateDecisionAsync(read, ct);
                                EntityResolution? decided = await db.EntityResolutions.ReadAsync(tenant.Id, review.Id, ct);
                                Check(decided != null && decided.Decision == EntityResolutionDecisionEnum.Distinct && decided.DecidedByUserId == "usr_1" && decided.DecidedUtc.HasValue && decided.Reason == "different people", "a decision is stored");

                                await db.EntityResolutions.DeleteByJobAsync(tenant.Id, "job_1", true, ct);
                                Check(await db.EntityResolutions.ReadAsync(tenant.Id, review.Id, ct) != null, "a retried job keeps decided outcomes");
                                Check(await db.EntityResolutions.CountBySubjectAsync(tenant.Id, "sub_1", EntityResolutionDecisionEnum.Merged, ct) == 0, "a retried job clears its undecided outcomes");

                                await db.EntityResolutions.DeleteBySubjectAsync(tenant.Id, "sub_1", ct);
                                Check(await db.EntityResolutions.CountBySubjectAsync(tenant.Id, "sub_1", null, ct) == 0, "subject delete removes them");
                                Check(await db.EntityResolutions.CountBySubjectAsync(tenant.Id, "sub_2", null, ct) == 1, "other subjects keep theirs");
                            }
                        }),

                    new TestCaseDescriptor("EntityResolution", "Stage_ResolvesDuringIngestion", "The pipeline's entity resolution stage merges a confirmed variant into the existing node with an alias, and queues a doubtful one with the node it created",
                        executeAsync: async ct =>
                        {
                            using (StubModelServer stub = new StubModelServer { ChatText = "{\"nodes\":[{\"ref\":\"n1\",\"nodeType\":\"Person\",\"name\":\"A. Lovelace\"},{\"ref\":\"n2\",\"nodeType\":\"Person\",\"name\":\"G. Hopper\"}],\"edges\":[{\"fromRef\":\"n1\",\"toRef\":\"n2\",\"edgeType\":\"INSPIRED\"}]}" })
                            await using (IngestionHarness h = await IngestionHarness.CreateAsync(stub.BaseUrl, ct))
                            {
                                GraphNode ada = await Seed(h.Graph, h.TenantId, h.SubjectId, "Person", "Ada Lovelace");
                                GraphNode hopper = await Seed(h.Graph, h.TenantId, h.SubjectId, "Person", "Grace Hopper");
                                FakeEntityJudge judge = new FakeEntityJudge()
                                    .Answer("A. Lovelace", EntityJudgeAnswerEnum.Yes, 0.92)
                                    .Answer("G. Hopper", EntityJudgeAnswerEnum.Unsure, 0.5);
                                h.EntityJudge = judge;
                                string jobId = await h.IngestAsync(new FakeContentFetcher("A. Lovelace inspired G. Hopper a century later."), new FakeSemanticProcessor(), ct);

                                IngestionJob job = await h.Db.IngestionJobs.ReadAsync(h.TenantId, jobId, ct) ?? throw new Exception("job gone");
                                Check(job.Status == IngestionStatusEnum.Completed, "the job completes: " + job.Status + " " + job.Error);
                                List<GraphNode> people = await People(h.Graph, h.SubjectId);
                                Check(people.Count(n => n.Id == ada.Id) == 1 && !people.Any(n => n.Name == "A. Lovelace"), "the confirmed variant merged into the existing node");
                                GraphNode? merged = await h.Graph.ReadNodeAsync(ada.Id);
                                Check(merged != null && EntityAliases.DisplayAliases(merged).Contains("A. Lovelace"), "the variant became an alias of the existing node");
                                GraphNode? created = people.FirstOrDefault(n => n.Name == "G. Hopper");
                                Check(created != null && created.Id != hopper.Id, "the doubtful variant was created as a new node");
                                List<GraphEdge> edges = await h.Graph.GetEdgesAsync(ada.Id);
                                Check(edges.Any(e => e.EdgeType == "INSPIRED" && e.ToNodeId == created!.Id), "relationships attach to the resolved node");

                                List<EntityResolution> rows = await h.Db.EntityResolutions.EnumerateBySubjectAsync(h.TenantId, h.SubjectId, null, 0, 100, ct);
                                Check(rows.Any(r => r.Decision == EntityResolutionDecisionEnum.Merged && r.Method == EntityResolutionMethodEnum.Model && r.MatchedNodeId == ada.Id && r.JobId == jobId), "the model merge is recorded");
                                EntityResolution queued = rows.Single(r => r.Decision == EntityResolutionDecisionEnum.Review);
                                Check(queued.CreatedNodeId == created!.Id && queued.MatchedNodeId == hopper.Id, "the queued pair names the new and the existing node");

                                // Re-ingesting the same document: the alias now resolves the first name without the model.
                                int calls = judge.Calls;
                                await h.IngestOtherLinkAsync(new FakeContentFetcher("A. Lovelace inspired G. Hopper a century later."), ct);
                                Check((await People(h.Graph, h.SubjectId)).Count(n => n.Name == "A. Lovelace") == 0, "no duplicate on re-ingestion");
                                Check(judge.Calls == calls, "aliases and exact names need no model call (" + (judge.Calls - calls) + " more)");

                                // With entity resolution off, a variant is a new node.
                                h.EntityResolution = new EntityResolutionSettings { Enabled = false };
                                stub.ChatText = "{\"nodes\":[{\"ref\":\"n1\",\"nodeType\":\"Person\",\"name\":\"Dr. Grace Hopper\"}],\"edges\":[]}";
                                await h.IngestOtherLinkAsync(new FakeContentFetcher("Dr. Grace Hopper wrote a compiler."), ct);
                                Check((await People(h.Graph, h.SubjectId)).Any(n => n.Name == "Dr. Grace Hopper"), "with resolution off the variant is created");
                            }
                        }),

                    new TestCaseDescriptor("EntityResolution", "Concurrency_OneNodePerEntity", "Concurrent jobs naming one entity in different ways create a single node",
                        executeAsync: async ct =>
                        {
                            FakeLiteGraphClient graph = new FakeLiteGraphClient { OperationDelay = TimeSpan.FromMilliseconds(5) };
                            string[] names = new[] { "Ada Lovelace", "ADA LOVELACE", "Ada Lovelace (mathematician)", "Dr. Ada Lovelace", "Ada Lovelace", "ada lovelace", "Charles Babbage", "Charles Babbage" };
                            List<Task<NodeMergeResult>> jobs = new List<Task<NodeMergeResult>>();
                            for (int i = 0; i < names.Length; i++)
                            {
                                CandidateSubgraph subgraph = Candidates(names[i]);
                                SubgraphMerger merger = new SubgraphMerger(graph) { UseAliases = true };
                                string jobId = "job_" + i;
                                jobs.Add(Task.Run(() => merger.MergeNodesAsync(subgraph, "ten_c", "sub_c", null, jobId, ct)));
                            }
                            NodeMergeResult[] results = await Task.WhenAll(jobs);
                            List<GraphNode> people = await People(graph, "sub_c");
                            Check(people.Count == 2, "eight concurrent jobs created " + people.Count + " nodes: " + String.Join(", ", people.Select(p => p.Name)));
                            Check(results.Sum(r => r.CreatedCount) == 2, "exactly two creations");
                            GraphNode ada = people.Single(p => p.Name.Contains("Lovelace", StringComparison.OrdinalIgnoreCase));
                            Check(EntityAliases.DisplayAliases(ada).Count >= 2, "the other spellings became aliases: " + String.Join("; ", EntityAliases.DisplayAliases(ada)));
                        }),

                    new TestCaseDescriptor("EntityResolution", "Merge_MovesConsolidatesAliasesAndHistory", "Merging a node moves its relationships and provenance, folds duplicates, drops links between the two, adds aliases, records history and an outcome, and refuses a faithful revert",
                        executeAsync: async ct =>
                        {
                            await using (TestServer server = await TestServer.CreateAsync(ct))
                            {
                                string token = await AdminAsync(server, ct);
                                string url = server.BaseUrl + "/v1.0";
                                string subjectId = await ApiClientHelper.CreateConfiguredSubjectAsync(server.BaseUrl, token, ct);
                                string tenantId = await TenantOfAsync(server, subjectId, ct);
                                GraphNode ada = await Seed(server.Graph, tenantId, subjectId, "Person", "Ada Lovelace");
                                GraphNode countess = await Seed(server.Graph, tenantId, subjectId, "Person", "Countess Lovelace");
                                GraphNode engine = await Seed(server.Graph, tenantId, subjectId, "Machine", "Analytical Engine");
                                GraphNode babbage = await Seed(server.Graph, tenantId, subjectId, "Person", "Charles Babbage");
                                GraphNode source = await Seed(server.Graph, tenantId, subjectId, "Source", "notes.txt");
                                await Edge(server.Graph, ada.Id, engine.Id, "WROTE_ABOUT", "0.600");
                                GraphEdge duplicate = await Edge(server.Graph, countess.Id, engine.Id, "WROTE_ABOUT", "0.500");
                                GraphEdge knows = await Edge(server.Graph, countess.Id, babbage.Id, "KNOWS", "0.700");
                                GraphEdge between = await Edge(server.Graph, ada.Id, countess.Id, "SAME_AS", "0.900");
                                GraphEdge provenance = await Edge(server.Graph, countess.Id, source.Id, Ontology.EdgeDerivedFromSource, "1.000");

                                Expect(await Call(HttpMethod.Post, url + "/graph/nodes/" + countess.Id + "/merge", token, "{}", ct), 400, null);
                                Expect(await Call(HttpMethod.Post, url + "/graph/nodes/" + countess.Id + "/merge", token, "{\"intoNodeId\":\"" + countess.Id + "\"}", ct), 400, null);
                                Expect(await Call(HttpMethod.Post, url + "/graph/nodes/" + countess.Id + "/merge", token, "{\"intoNodeId\":\"node_missing\"}", ct), 404, null);
                                Expect(await Call(HttpMethod.Post, url + "/graph/nodes/node_missing/merge", token, "{\"intoNodeId\":\"" + ada.Id + "\"}", ct), 404, null);
                                Expect(await Call(HttpMethod.Post, url + "/graph/nodes/" + countess.Id + "/merge", token, "{\"intoNodeId\":\"" + source.Id + "\"}", ct), 409, "SystemNode");
                                GraphNode stranger = await Seed(server.Graph, tenantId, "sub_other", "Person", "Stranger");
                                Expect(await Call(HttpMethod.Post, url + "/graph/nodes/" + countess.Id + "/merge", token, "{\"intoNodeId\":\"" + stranger.Id + "\"}", ct), 409, "SubjectMismatch");

                                ApiResult merged = Expect(await Call(HttpMethod.Post, url + "/graph/nodes/" + countess.Id + "/merge", token, "{\"intoNodeId\":\"" + ada.Id + "\",\"reason\":\"same person\"}", ct), 200, "\"operation\":\"Merge\"");
                                string editId = Str(merged.Body, "id");
                                Check(Str(merged.Body, "entityId") == ada.Id, "the edit is recorded on the remaining node");
                                Check(await server.Graph.ReadNodeAsync(countess.Id) == null, "the merged node is deleted");

                                List<GraphEdge> edges = await server.Graph.GetEdgesAsync(ada.Id);
                                List<GraphEdge> wrote = edges.Where(e => e.EdgeType == "WROTE_ABOUT").ToList();
                                Check(wrote.Count == 1 && wrote[0].Tags[Ontology.TagCorroborationCount] == "2", "the duplicate relationship is folded in");
                                Check(wrote[0].Tags[Ontology.TagWeight] == "0.8000", "weights combine by noisy-OR: " + wrote[0].Tags[Ontology.TagWeight]);
                                Check(await server.Graph.ReadEdgeAsync(duplicate.Id) == null, "the folded duplicate is deleted");
                                Check(edges.Any(e => e.EdgeType == "KNOWS" && e.FromNodeId == ada.Id && e.ToNodeId == babbage.Id), "an entity relationship moves");
                                Check(edges.Any(e => e.EdgeType == Ontology.EdgeDerivedFromSource && e.FromNodeId == ada.Id && e.ToNodeId == source.Id), "provenance moves");
                                Check(!edges.Any(e => e.FromNodeId == e.ToNodeId) && await server.Graph.ReadEdgeAsync(between.Id) == null, "the link between the two is dropped");

                                GraphNode? target = await server.Graph.ReadNodeAsync(ada.Id);
                                Check(target != null && EntityAliases.DisplayAliases(target).Contains("Countess Lovelace"), "the merged name is an alias");
                                Check(target!.Tags.ContainsKey(EntityNameNormalizer.AliasKey("Countess Lovelace")!), "the alias is searchable");
                                Check(target.Tags[Ontology.TagCurated] == Ontology.CuratedTrue, "the remaining node is curated");

                                ApiResult history = Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/edits?entityId=" + ada.Id, token, null, ct), 200, "\"operation\":\"Merge\"");
                                Check(history.Body.Contains("Countess Lovelace", StringComparison.Ordinal), "the snapshot keeps the merged node");
                                List<EntityResolution> outcomes = await server.Database.EntityResolutions.EnumerateBySubjectAsync(tenantId, subjectId, null, 0, 10, ct);
                                Check(outcomes.Count == 1 && outcomes[0].Method == EntityResolutionMethodEnum.Manual && outcomes[0].Decision == EntityResolutionDecisionEnum.Merged && outcomes[0].EditId == editId, "a Manual outcome is recorded");
                                List<AuditRecord> audit = await server.Database.Audit.EnumerateAsync(null, 500, ct);
                                Check(audit.Any(a => a.EventType == AuditEventTypeEnum.GraphEdit && (a.DenialReason ?? "").Contains("Merged node", StringComparison.Ordinal)), "the merge is audited");

                                Expect(await Call(HttpMethod.Post, url + "/graph/edits/" + editId + "/revert", token, null, ct), 409, "NotRevertible");

                                // Aliases are Pneuma's: a person cannot set them, and replacing user tags keeps them.
                                Expect(await Call(HttpMethod.Put, url + "/graph/nodes/" + ada.Id, token, "{\"tags\":{\"alias.ada\":\"true\"}}", ct), 400, "ReservedTag");
                                Expect(await Call(HttpMethod.Put, url + "/graph/nodes/" + ada.Id, token, "{\"tags\":{\"team\":\"math\"}}", ct), 200, null);
                                Check(EntityAliases.DisplayAliases(await server.Graph.ReadNodeAsync(ada.Id)).Contains("Countess Lovelace"), "user tag edits keep aliases");
                            }
                        }),

                    new TestCaseDescriptor("EntityResolution", "Merge_RevertRestoresAndRbac", "A merge without folded duplicates reverts (the node returns with a new id and its relationships); viewers cannot merge, editors can",
                        executeAsync: async ct =>
                        {
                            await using (TestServer server = await TestServer.CreateAsync(ct))
                            {
                                string admin = await AdminAsync(server, ct);
                                string url = server.BaseUrl + "/v1.0";
                                string subjectId = await ApiClientHelper.CreateConfiguredSubjectAsync(server.BaseUrl, admin, ct);
                                string tenantId = await TenantOfAsync(server, subjectId, ct);
                                GraphNode ibm = await Seed(server.Graph, tenantId, subjectId, "Organization", "International Business Machines");
                                GraphNode acronym = await Seed(server.Graph, tenantId, subjectId, "Organization", "IBM");
                                GraphNode watson = await Seed(server.Graph, tenantId, subjectId, "Person", "Thomas Watson");
                                await Edge(server.Graph, watson.Id, acronym.Id, "LED", "0.800");
                                await Edge(server.Graph, acronym.Id, ibm.Id, "ALSO_KNOWN_AS", "0.800");

                                string viewer = await UserWithRoleAsync(server, admin, "er-viewer@pneuma", "Viewer", ct);
                                string editor = await UserWithRoleAsync(server, admin, "er-editor@pneuma", "Editor", ct);
                                string body = "{\"intoNodeId\":\"" + ibm.Id + "\"}";
                                Expect(await Call(HttpMethod.Post, url + "/graph/nodes/" + acronym.Id + "/merge", viewer, body, ct), 403, null);
                                Expect(await Call(HttpMethod.Post, url + "/graph/nodes/" + acronym.Id + "/merge", null, body, ct), 401, null);
                                ApiResult merged = Expect(await Call(HttpMethod.Post, url + "/graph/nodes/" + acronym.Id + "/merge", editor, body, ct), 200, "Merge");
                                Check((await server.Graph.GetEdgesAsync(ibm.Id)).Any(e => e.FromNodeId == watson.Id && e.EdgeType == "LED"), "the incoming relationship now points at the remaining node");

                                ApiResult reverted = Expect(await Call(HttpMethod.Post, url + "/graph/edits/" + Str(merged.Body, "id") + "/revert", admin, "{\"reason\":\"not the same\"}", ct), 200, "\"operation\":\"Create\"");
                                string restoredId = Str(reverted.Body, "entityId");
                                GraphNode? restored = await server.Graph.ReadNodeAsync(restoredId);
                                Check(restored != null && restored.Name == "IBM" && restoredId != acronym.Id, "the merged node is back with a new id");
                                List<GraphEdge> restoredEdges = await server.Graph.GetEdgesAsync(restoredId);
                                Check(restoredEdges.Any(e => e.FromNodeId == watson.Id && e.EdgeType == "LED"), "its relationship moved back");
                                Check(restoredEdges.Any(e => e.ToNodeId == ibm.Id && e.EdgeType == "ALSO_KNOWN_AS"), "the dropped link between the two is re-created");
                                GraphNode? remaining = await server.Graph.ReadNodeAsync(ibm.Id);
                                Check(remaining != null && !EntityAliases.DisplayAliases(remaining).Contains("IBM"), "the remaining node's aliases are restored");
                                Expect(await Call(HttpMethod.Post, url + "/graph/edits/" + Str(merged.Body, "id") + "/revert", admin, null, ct), 409, "AlreadyReverted");
                            }
                        }),

                    new TestCaseDescriptor("EntityResolution", "ReviewQueue_ListMergeDistinctAndMcp", "The review queue lists and filters outcomes; merge and distinct decide them once; viewers read but cannot decide; MCP tools do the same",
                        executeAsync: async ct =>
                        {
                            await using (TestServer server = await TestServer.CreateAsync(ct))
                            {
                                string admin = await AdminAsync(server, ct);
                                string url = server.BaseUrl + "/v1.0";
                                string mcp = server.BaseUrl + "/mcp";
                                string subjectId = await ApiClientHelper.CreateConfiguredSubjectAsync(server.BaseUrl, admin, ct);
                                string tenantId = await TenantOfAsync(server, subjectId, ct);
                                GraphNode hopper = await Seed(server.Graph, tenantId, subjectId, "Person", "Grace Hopper");
                                GraphNode gHopper = await Seed(server.Graph, tenantId, subjectId, "Person", "G. Hopper");
                                GraphNode turing = await Seed(server.Graph, tenantId, subjectId, "Person", "Alan Turing");
                                GraphNode aTuring = await Seed(server.Graph, tenantId, subjectId, "Person", "A. Turing");
                                GraphNode babbage = await Seed(server.Graph, tenantId, subjectId, "Person", "Charles Babbage");
                                GraphNode cBabbage = await Seed(server.Graph, tenantId, subjectId, "Person", "C. Babbage");
                                EntityResolution toMerge = await Queue(server.Database, tenantId, subjectId, "G. Hopper", gHopper.Id, hopper, ct);
                                EntityResolution toSplit = await Queue(server.Database, tenantId, subjectId, "A. Turing", aTuring.Id, turing, ct);
                                EntityResolution viaMcp = await Queue(server.Database, tenantId, subjectId, "C. Babbage", cBabbage.Id, babbage, ct);
                                EntityResolution gone = await Queue(server.Database, tenantId, subjectId, "Nobody", "node_missing", babbage, ct);
                                await server.Database.EntityResolutions.CreateAsync(NewRecord(tenantId, subjectId, "job_1", "Dr. Grace Hopper", hopper.Id, EntityResolutionDecisionEnum.Merged), ct);

                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/entity-resolutions", admin, null, ct), 200, "\"totalRecords\":5");
                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/entity-resolutions?decision=review", admin, null, ct), 200, "\"totalRecords\":4");
                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/entity-resolutions?decision=Merged&maxResults=1", admin, null, ct), 200, "Dr. Grace Hopper");
                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/entity-resolutions?decision=maybe", admin, null, ct), 400, null);
                                Expect(await Call(HttpMethod.Get, url + "/subjects/sub_missing/entity-resolutions", admin, null, ct), 404, null);
                                Expect(await Call(HttpMethod.Get, url + "/entity-resolutions/" + toMerge.Id, admin, null, ct), 200, "\"candidateName\":\"G. Hopper\"");
                                Expect(await Call(HttpMethod.Get, url + "/entity-resolutions/eres_missing", admin, null, ct), 404, null);

                                string viewer = await UserWithRoleAsync(server, admin, "rq-viewer@pneuma", "Viewer", ct);
                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/entity-resolutions", viewer, null, ct), 200, null);
                                Expect(await Call(HttpMethod.Post, url + "/entity-resolutions/" + toMerge.Id + "/merge", viewer, null, ct), 403, null);
                                Expect(await Call(HttpMethod.Post, url + "/entity-resolutions/" + toSplit.Id + "/distinct", viewer, null, ct), 403, null);
                                string plain = await UserWithRoleAsync(server, admin, "rq-plain@pneuma", null, ct);
                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/entity-resolutions", plain, null, ct), 403, null);

                                ApiResult mergedResult = Expect(await Call(HttpMethod.Post, url + "/entity-resolutions/" + toMerge.Id + "/merge", admin, "{\"reason\":\"same admiral\"}", ct), 200, "\"decision\":\"Merged\"");
                                Check(Str(mergedResult.Body, "editId").StartsWith("gedit_", StringComparison.Ordinal), "the outcome points at the merge edit");
                                Check(await server.Graph.ReadNodeAsync(gHopper.Id) == null, "the new node was merged away");
                                Check(EntityAliases.DisplayAliases(await server.Graph.ReadNodeAsync(hopper.Id)).Contains("G. Hopper"), "its name is an alias of the existing node");
                                Expect(await Call(HttpMethod.Post, url + "/entity-resolutions/" + toMerge.Id + "/merge", admin, null, ct), 409, "NotPending");

                                Expect(await Call(HttpMethod.Post, url + "/entity-resolutions/" + toSplit.Id + "/distinct", admin, "{\"reason\":\"different people\"}", ct), 200, "\"decision\":\"Distinct\"");
                                Check(await server.Graph.ReadNodeAsync(aTuring.Id) != null, "both nodes stay");
                                Expect(await Call(HttpMethod.Post, url + "/entity-resolutions/" + toSplit.Id + "/merge", admin, null, ct), 409, "NotPending");
                                Expect(await Call(HttpMethod.Post, url + "/entity-resolutions/" + gone.Id + "/merge", admin, null, ct), 409, "Gone");
                                Expect(await Call(HttpMethod.Post, url + "/entity-resolutions/eres_missing/distinct", admin, null, ct), 404, null);
                                EntityResolution? split = await server.Database.EntityResolutions.ReadAsync(tenantId, toSplit.Id, ct);
                                Check(split != null && !String.IsNullOrEmpty(split.DecidedByUserId) && split.Reason == "different people", "the decision records who and why");

                                Expect(await Call(HttpMethod.Post, mcp, admin, Rpc("tools/list", "{}"), ct), 200, "pneuma_entity_resolution_decide");
                                Expect(await Call(HttpMethod.Post, mcp, admin, Tool("pneuma_entity_resolutions_list", "{\"subjectId\":\"" + subjectId + "\"}"), ct), 200, "C. Babbage");
                                Expect(await Call(HttpMethod.Post, mcp, admin, Tool("pneuma_entity_resolution_decide", "{\"resolutionId\":\"" + viaMcp.Id + "\",\"decision\":\"maybe\"}"), ct), 200, "-32602");
                                Expect(await Call(HttpMethod.Post, mcp, admin, Tool("pneuma_entity_resolution_decide", "{\"resolutionId\":\"" + viaMcp.Id + "\",\"decision\":\"distinct\"}"), ct), 200, "Distinct");
                                Expect(await Call(HttpMethod.Post, mcp, admin, Tool("pneuma_entity_resolution_decide", "{\"resolutionId\":\"" + viaMcp.Id + "\",\"decision\":\"merge\"}"), ct), 200, "-32009");
                                Expect(await Call(HttpMethod.Post, mcp, admin, Tool("pneuma_entity_resolution_decide", "{\"resolutionId\":\"eres_missing\",\"decision\":\"merge\"}"), ct), 200, "-32004");
                                Expect(await Call(HttpMethod.Post, mcp, admin, Tool("pneuma_graph_merge_nodes", "{\"nodeId\":\"" + cBabbage.Id + "\",\"intoNodeId\":\"" + babbage.Id + "\",\"reason\":\"same\"}"), ct), 200, "Merge");
                                Check(await server.Graph.ReadNodeAsync(cBabbage.Id) == null, "the MCP merge deleted the node");
                                Expect(await Call(HttpMethod.Post, mcp, viewer, Tool("pneuma_graph_merge_nodes", "{\"nodeId\":\"" + aTuring.Id + "\",\"intoNodeId\":\"" + turing.Id + "\"}"), ct), 200, "Not permitted");
                            }
                        })
                });
        }

        private static async Task<GraphNode> Seed(FakeLiteGraphClient graph, string tenantId, string subjectId, string nodeType, string name)
        {
            GraphNode node = new GraphNode { NodeType = nodeType, Name = name, CanonicalName = name };
            node.Labels = new List<string> { nodeType };
            node.Tags[Ontology.TagTenantId] = tenantId;
            node.Tags[Ontology.TagSubjectId] = subjectId;
            node.Tags[Ontology.TagNodeType] = nodeType;
            node.Tags[Ontology.TagCanonicalName] = name;
            node.Tags[Ontology.TagAssertedByJob] = "job_seed";
            return await graph.CreateNodeAsync(node);
        }

        private static async Task<GraphEdge> Edge(FakeLiteGraphClient graph, string fromId, string toId, string edgeType, string confidence)
        {
            GraphEdge edge = new GraphEdge { FromNodeId = fromId, ToNodeId = toId, EdgeType = edgeType };
            edge.Tags[Ontology.TagConfidence] = confidence;
            edge.Tags[Ontology.TagWeight] = confidence + "0";
            edge.Tags[Ontology.TagCorroborationCount] = "1";
            edge.Tags[Ontology.TagAssertedByJob] = "job_seed";
            return await graph.CreateEdgeAsync(edge);
        }

        private static CandidateSubgraph Candidates(params string[] names)
        {
            CandidateSubgraph subgraph = new CandidateSubgraph();
            for (int i = 0; i < names.Length; i++)
            {
                subgraph.Nodes.Add(new CandidateNode { Ref = "n" + i, NodeType = "Person", Name = names[i], CanonicalName = names[i], Confidence = 0.9 });
            }
            return subgraph;
        }

        private static async Task<List<GraphNode>> People(FakeLiteGraphClient graph, string subjectId)
        {
            return await graph.SearchNodesByTagsAsync(new Dictionary<string, string> { { Ontology.TagSubjectId, subjectId }, { Ontology.TagNodeType, "Person" } }, 1000);
        }

        private static EntityResolution NewRecord(string tenantId, string subjectId, string jobId, string candidateName, string matchedNodeId, EntityResolutionDecisionEnum decision)
        {
            return new EntityResolution
            {
                TenantId = tenantId,
                SubjectId = subjectId,
                JobId = jobId,
                NodeType = "Person",
                CandidateName = candidateName,
                NormalizedName = EntityNameNormalizer.Normalize(candidateName),
                MatchedNodeId = matchedNodeId,
                MatchedNodeName = "matched",
                Score = 0.9,
                Method = EntityResolutionMethodEnum.Similarity,
                Decision = decision
            };
        }

        private static async Task<EntityResolution> Queue(DatabaseDriverBase db, string tenantId, string subjectId, string candidateName, string createdNodeId, GraphNode matched, CancellationToken ct)
        {
            EntityResolution record = NewRecord(tenantId, subjectId, "job_1", candidateName, matched.Id, EntityResolutionDecisionEnum.Review);
            record.CreatedNodeId = createdNodeId;
            record.MatchedNodeName = matched.Name;
            return await db.EntityResolutions.CreateAsync(record, ct);
        }

        private static EntityJudgeBatchRequest Batch(int mentions, int options)
        {
            EntityJudgeBatchRequest request = new EntityJudgeBatchRequest();
            for (int i = 1; i <= mentions; i++)
            {
                EntityJudgeMention mention = new EntityJudgeMention { Number = i, CandidateName = "Mention " + i, CandidateType = "Person" };
                for (int j = 0; j < options; j++) mention.Options.Add(new EntityJudgeOption { Label = EntityJudgeBatchRequest.LabelAt(j), Name = "Option " + i + "." + j, Type = "Person" });
                request.Mentions.Add(mention);
            }
            return request;
        }

        private static void Answer(EntityJudgeVerdict verdict, EntityJudgeAnswerEnum answer, double confidence, string? option)
        {
            Check(verdict.Answer == answer, "expected " + answer + ", got " + verdict.Answer + " (" + verdict.Reason + ")");
            Check(String.Equals(verdict.Option, option, StringComparison.Ordinal), "expected option " + (option ?? "none") + ", got " + (verdict.Option ?? "none"));
            Near(verdict.Confidence, confidence, "confidence");
        }

        private static async Task<string> TenantOfAsync(TestServer server, string subjectId, CancellationToken ct)
        {
            foreach (Tenant tenant in await server.Database.Tenants.EnumerateAsync(ct))
            {
                if (await server.Database.Subjects.ReadAsync(tenant.Id, subjectId, ct) != null) return tenant.Id;
            }
            throw new Exception("subject " + subjectId + " has no tenant");
        }

        private static async Task<string> UserWithRoleAsync(TestServer server, string adminToken, string email, string? roleName, CancellationToken ct)
        {
            Expect(await Call(HttpMethod.Post, server.BaseUrl + "/v1.0/users", adminToken, "{\"email\":\"" + email + "\",\"password\":\"pw\",\"firstName\":\"Test\",\"lastName\":\"User\"}", ct), 201, null);
            if (roleName != null)
            {
                List<Tenant> tenants = await server.Database.Tenants.EnumerateAsync(ct);
                string tenantId = (tenants.FirstOrDefault(t => t.Name == "System") ?? tenants.First()).Id;
                User user = await server.Database.Users.ReadByEmailAsync(tenantId, email, ct) ?? throw new Exception("user missing");
                UserRole role = await server.Database.Roles.ReadByNameAsync(null, roleName, ct) ?? throw new Exception(roleName + " role missing");
                await server.Database.UserRoleAssignments.CreateAsync(new UserRoleAssignment { TenantId = tenantId, UserId = user.Id, RoleId = role.Id, RoleName = role.Name }, ct);
            }
            return await ApiClientHelper.LoginAsync(server.BaseUrl, email, "pw", ct);
        }

        private static Task<string> AdminAsync(TestServer server, CancellationToken ct)
        {
            return ApiClientHelper.LoginAsync(server.BaseUrl, "admin@pneuma", "password", ct);
        }

        private static Task<ApiResult> Call(HttpMethod method, string url, string? token, string? body, CancellationToken ct)
        {
            return ApiClientHelper.CallAsync(method, url, token, body, ct);
        }

        private static string Rpc(string method, string parameters)
        {
            return "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + parameters + "}";
        }

        private static string Tool(string name, string arguments)
        {
            return Rpc("tools/call", "{\"name\":\"" + name + "\",\"arguments\":" + arguments + "}");
        }

        private static string Str(string body, string property)
        {
            using (JsonDocument doc = JsonDocument.Parse(body))
            {
                return doc.RootElement.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? String.Empty : String.Empty;
            }
        }

        private static ApiResult Expect(ApiResult result, int status, string? contains)
        {
            if (result.StatusCode != status) throw new Exception("expected " + status + ", got " + result.StatusCode + " " + result.Body);
            if (contains != null && !result.Body.Contains(contains, StringComparison.Ordinal)) throw new Exception("expected the body to contain " + contains + ": " + result.Body);
            return result;
        }

        private static void Equal(string actual, string expected)
        {
            if (!String.Equals(actual, expected, StringComparison.Ordinal)) throw new Exception("expected '" + expected + "', got '" + actual + "'");
        }

        private static void Near(double actual, double expected, string what)
        {
            if (Math.Abs(actual - expected) > 0.001) throw new Exception(what + ": expected " + expected + ", got " + actual);
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
