namespace Test.Shared.Suites
{
    using System;
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling;
    using Pneuma.Core.Crawling.Sql;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Ingestion.Enums;
    using Pneuma.Core.Models;
    using Pneuma.Core.Ingestion.Models;
    using Pneuma.Core.Requests;
    using Pneuma.Core.Responses;
    using Pneuma.Core.Serialization;
    using Test.Shared.Support;
    using Touchstone.Core;

    /// <summary>
    /// Provider-agnostic contract suite for the operations repositories: model runners, request history, and
    /// prompts. Each case covers the positive round-trip and the matching negative paths (missing id, unknown
    /// natural key, filtered enumeration, summary, and prune).
    /// </summary>
    public static class OpsDatabaseSuite
    {
        /// <summary>Build the operations database contract suite.</summary>
        /// <returns>Suite descriptor.</returns>
        public static TestSuiteDescriptor Build()
        {
            return new TestSuiteDescriptor(
                suiteId: "OpsDb",
                displayName: "Ops Database Contract",
                cases: new List<TestCaseDescriptor>
                {
                    new TestCaseDescriptor("OpsDb", "ModelRunner_Crud_And_ByName", "Model runners round-trip and resolve by name; an unknown name reads null",
                        executeAsync: async ct =>
                        {
                            await using DatabaseDriverBase db = await TestDatabase.CreateAsync(ct);
                            ModelRunner runner = await db.ModelRunners.CreateAsync(new ModelRunner
                            {
                                Name = "local-ollama",
                                Provider = ModelRunnerProviderEnum.Ollama,
                                BaseUrl = "http://127.0.0.1:11434",
                                Capabilities = new List<ModelCapabilityEnum> { ModelCapabilityEnum.Completion },
                                Usage = ModelRunnerUsageEnum.UserPrompt,
                                DefaultModel = "llama3"
                            }, ct);

                            if ((await db.ModelRunners.ReadAsync(runner.Id, ct))?.Name != "local-ollama") throw new Exception("read by id failed");
                            if ((await db.ModelRunners.ReadByNameAsync(null, "local-ollama", ct))?.Id != runner.Id) throw new Exception("read by name failed");
                            if (await db.ModelRunners.ReadByNameAsync(null, "nope", ct) != null) throw new Exception("unknown runner name should read null");
                            if (!(await db.ModelRunners.EnumerateAsync(null, ct)).Exists(r => r.Id == runner.Id)) throw new Exception("enumeration should include the runner");

                            runner.DefaultModel = "llama3.1";
                            await db.ModelRunners.UpdateAsync(runner, ct);
                            if ((await db.ModelRunners.ReadAsync(runner.Id, ct))?.DefaultModel != "llama3.1") throw new Exception("update did not persist");

                            if (!await db.ModelRunners.DeleteAsync(runner.Id, ct)) throw new Exception("delete should return true");
                            if (await db.ModelRunners.ReadAsync(runner.Id, ct) != null) throw new Exception("deleted runner should read null");
                        }),

                    new TestCaseDescriptor("OpsDb", "RequestHistory_Crud_Enumerate_Summary_Prune", "Request-history entries round-trip, enumerate/summarize by filter, and prune by cutoff",
                        executeAsync: async ct =>
                        {
                            await using DatabaseDriverBase db = await TestDatabase.CreateAsync(ct);
                            RequestHistoryEntry entry = new RequestHistoryEntry
                            {
                                TenantId = "ten_a",
                                Method = "GET",
                                Path = "/v1.0/subjects",
                                Url = "http://127.0.0.1/v1.0/subjects",
                                StatusCode = 200
                            };
                            await db.RequestHistory.CreateAsync(entry, ct);

                            if ((await db.RequestHistory.ReadAsync("ten_a", entry.Id, ct))?.Path != "/v1.0/subjects") throw new Exception("read failed");
                            if (await db.RequestHistory.ReadAsync("ten_a", "req_missing", ct) != null) throw new Exception("missing entry should read null");

                            RequestHistoryFilter filter = new RequestHistoryFilter { TenantId = "ten_a", PageNumber = 1, PageSize = 25 };
                            RequestHistoryPage page = await db.RequestHistory.EnumerateAsync(filter, ct);
                            if (!page.Items.Exists(e => e.Id == entry.Id) || page.TotalCount < 1) throw new Exception("filtered enumeration should include the entry with a total count");

                            RequestHistorySummary summary = await db.RequestHistory.SummarizeAsync(filter, ct);
                            if (summary == null) throw new Exception("summary should not be null");

                            RequestHistoryFilter otherTenant = new RequestHistoryFilter { TenantId = "ten_b", PageNumber = 1, PageSize = 25 };
                            if ((await db.RequestHistory.EnumerateAsync(otherTenant, ct)).Items.Exists(e => e.Id == entry.Id)) throw new Exception("entry must not leak across tenants");

                            int pruned = await db.RequestHistory.PruneAsync(DateTime.UtcNow.AddMinutes(1), ct);
                            if (pruned < 1) throw new Exception("prune should remove the entry");
                            if (await db.RequestHistory.ReadAsync("ten_a", entry.Id, ct) != null) throw new Exception("pruned entry should read null");
                        }),

                    new TestCaseDescriptor("OpsDb", "Prompt_Crud_And_ByKey", "Prompts round-trip and resolve by key; an unknown key reads null",
                        executeAsync: async ct =>
                        {
                            await using DatabaseDriverBase db = await TestDatabase.CreateAsync(ct);
                            Prompt prompt = await db.Prompts.CreateAsync(new Prompt { Key = "test.custom", Name = "Custom", Content = "hello", Version = 1 }, ct);

                            if ((await db.Prompts.ReadAsync(prompt.Id, ct))?.Content != "hello") throw new Exception("read by id failed");
                            if ((await db.Prompts.ReadByKeyAsync(null, "test.custom", ct))?.Id != prompt.Id) throw new Exception("read by key failed");
                            if (await db.Prompts.ReadByKeyAsync(null, "test.nope", ct) != null) throw new Exception("unknown prompt key should read null");
                            if (!(await db.Prompts.EnumerateAsync(null, ct)).Exists(p => p.Id == prompt.Id)) throw new Exception("enumeration should include the prompt");

                            prompt.Content = "hello v2";
                            prompt.Version = 2;
                            await db.Prompts.UpdateAsync(prompt, ct);
                            Prompt updated = await db.Prompts.ReadAsync(prompt.Id, ct) ?? throw new Exception("read after update failed");
                            if (updated.Content != "hello v2" || updated.Version != 2) throw new Exception("update did not persist");

                            if (!await db.Prompts.DeleteAsync(prompt.Id, ct)) throw new Exception("delete should return true");
                            if (await db.Prompts.ReadAsync(prompt.Id, ct) != null) throw new Exception("deleted prompt should read null");
                        }),

                    new TestCaseDescriptor("OpsDb", "CrawlPlanState_PendingCommitDiscard", "What a crawl remembers is invisible until its operation commits it; a discard leaves the committed values, and nothing crosses plans or tenants",
                        executeAsync: async ct =>
                        {
                            await using DatabaseDriverBase db = await TestDatabase.CreateAsync(ct);
                            await db.CrawlPlanStates.SavePendingAsync("ten_a", "cpl_1", "cop_1", new Dictionary<string, string?> { { "delta", "one" }, { "folder", "Políticas/人事" } }, ct);
                            if ((await db.CrawlPlanStates.ReadAsync("ten_a", "cpl_1", ct)).Count != 0) throw new Exception("pending state should not be read");
                            await db.CrawlPlanStates.CommitAsync("ten_a", "cpl_1", "cop_1", ct);
                            Dictionary<string, string> first = await db.CrawlPlanStates.ReadAsync("ten_a", "cpl_1", ct);
                            if (first.Count != 2 || first["delta"] != "one" || first["folder"] != "Políticas/人事") throw new Exception("committed state did not round-trip");

                            await db.CrawlPlanStates.SavePendingAsync("ten_a", "cpl_1", "cop_2", new Dictionary<string, string?> { { "delta", "two" } }, ct);
                            await db.CrawlPlanStates.DiscardAsync("ten_a", "cpl_1", "cop_2", ct);
                            await db.CrawlPlanStates.CommitAsync("ten_a", "cpl_1", "cop_2", ct);
                            if ((await db.CrawlPlanStates.ReadAsync("ten_a", "cpl_1", ct))["delta"] != "one") throw new Exception("a discarded change should not be committed");

                            await db.CrawlPlanStates.SavePendingAsync("ten_a", "cpl_1", "cop_3", new Dictionary<string, string?> { { "delta", "three" }, { "folder", null } }, ct);
                            await db.CrawlPlanStates.CommitAsync("ten_a", "cpl_1", "cop_3", ct);
                            Dictionary<string, string> third = await db.CrawlPlanStates.ReadAsync("ten_a", "cpl_1", ct);
                            if (third.Count != 1 || third["delta"] != "three") throw new Exception("a change should replace and a null should remove");

                            if ((await db.CrawlPlanStates.ReadAsync("ten_b", "cpl_1", ct)).Count != 0) throw new Exception("state must not leak across tenants");
                            if ((await db.CrawlPlanStates.ReadAsync("ten_a", "cpl_2", ct)).Count != 0) throw new Exception("state must not leak across plans");
                        }),

                    new TestCaseDescriptor("OpsDb", "CrawlSqlMapping_RoundTrips", "A SQL plan's mapping is stored in its own tables, replaced on update, listed with the plan, and deleted with it",
                        executeAsync: async ct =>
                        {
                            await using DatabaseDriverBase db = await TestDatabase.CreateAsync(ct);
                            SqlGraphMapping mapping = new SqlGraphMapping { NodeType = "Person", NameColumn = "naïve 名前", KeySpace = "crm" };
                            mapping.Properties.Add(new SqlPropertyMapping { Column = "b", Name = "it's" });
                            mapping.Properties.Add(new SqlPropertyMapping { Column = "a" });
                            mapping.TextColumns.AddRange(new[] { "z", "y" });
                            mapping.Edges.Add(new SqlEdgeMapping { EdgeType = "WORKS_FOR", TargetNodeType = "Organization", TargetKeyColumn = "org", TargetNameColumn = "org_name", TargetKeySpace = "orgs", ValidFromColumn = "f", ValidToColumn = "t" });
                            mapping.Edges.Add(new SqlEdgeMapping { EdgeType = "CREATED_BY", TargetNodeType = "Work", TargetNameColumn = "work", Incoming = true });
                            CrawlPlan plan = new CrawlPlan { TenantId = "ten_a", SubjectId = "sub_a", Name = "Staff", Type = CrawlPlanTypeEnum.Sql, Sql = new SqlCrawlSettings { Provider = "MySql", Query = "SELECT 'é' AS id", KeyColumn = "id", Mode = "Mapping", Mapping = mapping } };
                            plan = await db.CrawlPlans.CreateAsync(plan, ct);
                            CrawlPlan other = await db.CrawlPlans.CreateAsync(new CrawlPlan { TenantId = "ten_a", SubjectId = "sub_a", Name = "Rows", Type = CrawlPlanTypeEnum.Sql, Sql = new SqlCrawlSettings { Query = "SELECT 1 AS id", KeyColumn = "id" } }, ct);

                            CrawlPlan read = (await db.CrawlPlans.ReadAsync("ten_a", plan.Id, ct))!;
                            if (Json.Serialize(read.Sql!.Mapping) != Json.Serialize(mapping) || read.Sql.Query != "SELECT 'é' AS id") throw new Exception("the mapping did not round-trip: " + Json.Serialize(read.Sql));
                            if ((await db.CrawlPlans.ReadAsync("ten_a", other.Id, ct))!.Sql!.Mapping != null) throw new Exception("a plan without a mapping has none");
                            if ((await db.CrawlPlans.ReadAsync("ten_b", plan.Id, ct)) != null) throw new Exception("plans must not leak across tenants");

                            read.Sql.Mapping!.Edges.RemoveAt(0);
                            read.Sql.Mapping.TextColumns.Clear();
                            await db.CrawlPlans.UpdateAsync(read, ct);
                            SqlGraphMapping updated = (await db.CrawlPlans.ReadAsync("ten_a", plan.Id, ct))!.Sql!.Mapping!;
                            if (updated.Edges.Count != 1 || !updated.Edges[0].Incoming || updated.TextColumns.Count != 0 || updated.Properties.Count != 2) throw new Exception("an update should replace the mapping: " + Json.Serialize(updated));

                            await db.CrawlPlans.DeleteAsync("ten_a", plan.Id, ct);
                            if (await db.CrawlPlans.ReadAsync("ten_a", plan.Id, ct) != null) throw new Exception("the plan should be gone");
                        })
                });
        }
    }
}
