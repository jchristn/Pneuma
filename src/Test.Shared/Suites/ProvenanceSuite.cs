namespace Test.Shared.Suites
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Ingestion.Enums;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Ingestion.Models;
    using Pneuma.Core.Models;
    using Pneuma.Core.Provenance;
    using Pneuma.Core.Storage;
    using SyslogLogging;
    using Test.Shared.Support;
    using Touchstone.Core;

    /// <summary>
    /// Tamper-evident provenance and the replica-safety primitives, against the configured database provider: leases,
    /// graph edit and suppression storage, the audit hash chain (sealing, verification, tamper and gap detection), and
    /// source verification statuses.
    /// </summary>
    public static class ProvenanceSuite
    {
        /// <summary>Build the suite.</summary>
        /// <returns>Suite descriptor.</returns>
        public static TestSuiteDescriptor Build()
        {
            return new TestSuiteDescriptor(
                suiteId: "Provenance",
                displayName: "Provenance, audit chain, and leases",
                cases: new List<TestCaseDescriptor>
                {
                    new TestCaseDescriptor("Provenance", "Lease_AcquireRenewExpireRelease", "One holder at a time; the holder renews; an expired or released lease passes to another holder",
                        executeAsync: async ct =>
                        {
                            await using DatabaseDriverBase db = await TestDatabase.CreateAsync(ct);
                            DateTime soon = DateTime.UtcNow.AddMinutes(1);
                            Check(await db.Leases.TryAcquireAsync("test-lease", "a", soon, ct), "a acquires a free lease");
                            Check(!await db.Leases.TryAcquireAsync("test-lease", "b", soon, ct), "b cannot take a held lease");
                            Check(await db.Leases.TryAcquireAsync("test-lease", "a", soon.AddMinutes(1), ct), "a renews its own lease");
                            Check((await db.Leases.ReadAsync("test-lease", ct))?.Holder == "a", "the lease reads back with its holder");
                            await db.Leases.ReleaseAsync("test-lease", "b", ct);
                            Check(!await db.Leases.TryAcquireAsync("test-lease", "b", soon, ct), "another holder's release does nothing");
                            await db.Leases.ReleaseAsync("test-lease", "a", ct);
                            Check(await db.Leases.TryAcquireAsync("test-lease", "b", soon, ct), "b takes a released lease");
                            Check(!await db.Leases.TryAcquireAsync("test-lease", "b", DateTime.UtcNow.AddSeconds(-5), ct), "a lease that is already lapsed is not held");
                            Check(await db.Leases.TryAcquireAsync("test-lease", "c", soon, ct), "c takes a lapsed lease");
                            Check(await db.Leases.ReadAsync("nope", ct) == null, "an unknown lease reads null");
                        }),

                    new TestCaseDescriptor("Provenance", "GraphEdits_StoreEnumerateRevert", "Edits store and page newest first per subject and element; the latest open edit is found; reverts and subject deletes apply",
                        executeAsync: async ct =>
                        {
                            await using DatabaseDriverBase db = await TestDatabase.CreateAsync(ct);
                            GraphEdit first = await db.GraphEdits.CreateAsync(Edit("ten_a", "sub_a", "node_1", GraphEditOperationEnum.Create, DateTime.UtcNow.AddSeconds(-2)), ct);
                            GraphEdit second = await db.GraphEdits.CreateAsync(Edit("ten_a", "sub_a", "node_1", GraphEditOperationEnum.Update, DateTime.UtcNow.AddSeconds(-1)), ct);
                            await db.GraphEdits.CreateAsync(Edit("ten_a", "sub_a", "node_2", GraphEditOperationEnum.Create, DateTime.UtcNow), ct);
                            await db.GraphEdits.CreateAsync(Edit("ten_b", "sub_a", "node_1", GraphEditOperationEnum.Create, DateTime.UtcNow), ct);

                            GraphEdit? read = await db.GraphEdits.ReadAsync("ten_a", second.Id, ct);
                            Check(read != null && read.BeforeJson == "{\"before\":true}" && read.Operation == GraphEditOperationEnum.Update, "an edit round-trips");
                            Check(await db.GraphEdits.ReadAsync("ten_b", second.Id, ct) == null, "another tenant cannot read it");
                            Check(await db.GraphEdits.CountBySubjectAsync("ten_a", "sub_a", null, ct) == 3, "three edits in the subject");
                            Check(await db.GraphEdits.CountBySubjectAsync("ten_a", "sub_a", "node_1", ct) == 2, "two edits of node_1");
                            List<GraphEdit> page = await db.GraphEdits.EnumerateBySubjectAsync("ten_a", "sub_a", null, 1, 1, ct);
                            Check(page.Count == 1 && page[0].Id == second.Id, "pages newest first");
                            Check((await db.GraphEdits.ReadLatestOpenForEntityAsync("ten_a", "node_1", ct))?.Id == second.Id, "the latest open edit is the update");
                            await db.GraphEdits.MarkRevertedAsync("ten_a", second.Id, "gedit_x", ct);
                            Check((await db.GraphEdits.ReadAsync("ten_a", second.Id, ct))?.RevertedByEditId == "gedit_x", "the revert is recorded");
                            Check((await db.GraphEdits.ReadLatestOpenForEntityAsync("ten_a", "node_1", ct))?.Id == first.Id, "a reverted edit is no longer open");
                            await db.GraphEdits.DeleteBySubjectAsync("ten_a", "sub_a", ct);
                            Check(await db.GraphEdits.CountBySubjectAsync("ten_a", "sub_a", null, ct) == 0, "the subject's edits are gone");
                            Check(await db.GraphEdits.CountBySubjectAsync("ten_b", "sub_a", null, ct) == 1, "another tenant's edits stay");
                        }),

                    new TestCaseDescriptor("Provenance", "GraphSuppressions_StoreAndDelete", "Suppressions store per subject and delete by id, by edit, and by subject",
                        executeAsync: async ct =>
                        {
                            await using DatabaseDriverBase db = await TestDatabase.CreateAsync(ct);
                            GraphSuppression node = await db.GraphSuppressions.CreateAsync(new GraphSuppression { TenantId = "ten_a", SubjectId = "sub_a", EntityKind = GraphEntityKindEnum.Node, NodeType = "Person", CanonicalName = "Ada", EditId = "gedit_1" }, ct);
                            await db.GraphSuppressions.CreateAsync(new GraphSuppression { TenantId = "ten_a", SubjectId = "sub_a", EntityKind = GraphEntityKindEnum.Edge, FromNodeId = "n1", ToNodeId = "n2", EdgeType = "KNOWS", EditId = "gedit_2" }, ct);
                            await db.GraphSuppressions.CreateAsync(new GraphSuppression { TenantId = "ten_a", SubjectId = "sub_a", EntityKind = GraphEntityKindEnum.Node, NodeType = "Person", CanonicalName = "Bob", EditId = "gedit_3" }, ct);
                            Check(node.Id.StartsWith("gsup_", StringComparison.Ordinal), "suppression ids carry their prefix");
                            Check(await db.GraphSuppressions.CountBySubjectAsync("ten_a", "sub_a", ct) == 3, "three suppressions");

                            GraphSuppressionSet set = await GraphSuppressionSet.LoadAsync(db, "ten_a", "sub_a", ct);
                            Check(set.IsNodeSuppressed("person", "ADA") && !set.IsNodeSuppressed("Person", "Carol"), "node matching ignores case");
                            Check(set.IsEdgeSuppressed("n1", "n2", "knows") && !set.IsEdgeSuppressed("n2", "n1", "KNOWS"), "edge matching keeps direction");

                            Check(await db.GraphSuppressions.DeleteAsync("ten_a", node.Id, ct), "delete by id");
                            Check(!await db.GraphSuppressions.DeleteAsync("ten_a", node.Id, ct), "a second delete reports nothing deleted");
                            await db.GraphSuppressions.DeleteByEditAsync("ten_a", "gedit_2", ct);
                            Check(await db.GraphSuppressions.CountBySubjectAsync("ten_a", "sub_a", ct) == 1, "delete by edit");
                            await db.GraphSuppressions.DeleteBySubjectAsync("ten_a", "sub_a", ct);
                            Check(await db.GraphSuppressions.CountBySubjectAsync("ten_a", "sub_a", ct) == 0, "delete by subject");
                        }),

                    new TestCaseDescriptor("Provenance", "AuditChain_SealAndVerify", "Unsealed records are sealed in order into a contiguous chain that verifies, across several passes",
                        executeAsync: async ct =>
                        {
                            await using DatabaseDriverBase db = await TestDatabase.CreateAsync(ct);
                            using (AuditChainSealer sealer = new AuditChainSealer(db, new AuditSettings(), Quiet()))
                            {
                                await sealer.SealPassAsync(ct);
                                for (int i = 0; i < 5; i++) await db.Audit.CreateAsync(Audit("first " + i), ct);
                                Check(await db.Audit.CountUnsealedAsync(ct) == 5, "five unsealed records");
                                Check(await sealer.SealPassAsync(ct) == 5, "one pass seals five");
                                Check(await db.Audit.CountUnsealedAsync(ct) == 0, "nothing left unsealed");
                                for (int i = 0; i < 3; i++) await db.Audit.CreateAsync(Audit("second " + i), ct);
                                Check(await sealer.SealPassAsync(ct) == 3, "the next pass seals three");

                                AuditChainVerification result = await new AuditChainVerifier(db).VerifyAsync(null, 10000, ct);
                                Check(result.Valid && result.Checked >= 8 && result.BrokenAtSequence == null, "the chain verifies: " + result.Reason);
                                AuditRecord? last = await db.Audit.ReadLastSealedAsync(ct);
                                Check(last != null && last.Hash == AuditChainHasher.Compute(last), "the stored hash is the computed hash");
                                Check(last!.Sequence == result.LastSequence, "the last sealed record ends the chain");
                                AuditChainVerification tail = await new AuditChainVerifier(db).VerifyAsync(last.Sequence, 10, ct);
                                Check(tail.Valid && tail.Checked == 1, "a partial walk from the end verifies");
                            }
                        }),

                    new TestCaseDescriptor("Provenance", "AuditChain_DetectsTamperAndGaps", "Changing a sealed record breaks the chain at that record; deleting one is reported as a gap",
                        executeAsync: async ct =>
                        {
                            await using DatabaseDriverBase db = await TestDatabase.CreateAsync(ct);
                            using (AuditChainSealer sealer = new AuditChainSealer(db, new AuditSettings(), Quiet()))
                            {
                                List<AuditRecord> made = new List<AuditRecord>();
                                for (int i = 0; i < 6; i++) made.Add(await db.Audit.CreateAsync(Audit("record " + i), ct));
                                await sealer.SealPassAsync(ct);
                                AuditRecord victim = (await db.Audit.ReadAsync(made[2].Id, ct))!;
                                string victimReason = victim.DenialReason ?? String.Empty;
                                await db.ExecuteQueryAsync("UPDATE audit SET denialreason = 'rewritten' WHERE id = '" + victim.Id + "';", false, ct);
                                AuditChainVerification tampered = await new AuditChainVerifier(db).VerifyAsync(null, 10000, ct);
                                Check(!tampered.Valid && tampered.BrokenAtSequence == victim.Sequence, "the tampered record is named: " + tampered.BrokenAtSequence + " vs " + victim.Sequence);

                                await db.ExecuteQueryAsync("UPDATE audit SET denialreason = '" + victimReason + "' WHERE id = '" + victim.Id + "';", false, ct);
                                Check((await new AuditChainVerifier(db).VerifyAsync(null, 10000, ct)).Valid, "restoring the value restores the chain");
                                // Records written in the same millisecond may seal in any order; take one from the middle of the chain,
                                // since removing the newest record leaves no gap (anchor anchorHash outside the database for that).
                                List<AuditRecord> sealedRecords = new List<AuditRecord>();
                                foreach (AuditRecord m in made) sealedRecords.Add((await db.Audit.ReadAsync(m.Id, ct))!);
                                AuditRecord gap = sealedRecords.OrderBy(r => r.Sequence).ElementAt(3);
                                await db.ExecuteQueryAsync("DELETE FROM audit WHERE id = '" + gap.Id + "';", false, ct);
                                AuditChainVerification missing = await new AuditChainVerifier(db).VerifyAsync(null, 10000, ct);
                                Check(!missing.Valid && missing.BrokenAtSequence == gap.Sequence + 1, "the gap is found after the deleted record: " + missing.Reason);
                            }
                        }),

                    new TestCaseDescriptor("Provenance", "Hasher_IsDeterministicAndSensitive", "The same record hashes the same; any field change or a different previous hash changes it",
                        executeAsync: ct =>
                        {
                            AuditRecord a = Audit("x");
                            a.Sequence = 7;
                            a.PreviousHash = AuditChainHasher.GenesisHash;
                            string h = AuditChainHasher.Compute(a);
                            Check(h.Length == 64 && h == AuditChainHasher.Compute(a), "deterministic hex SHA-256");
                            a.StatusCode = 201;
                            Check(AuditChainHasher.Compute(a) != h, "a field change changes the hash");
                            a.StatusCode = 200;
                            a.PreviousHash = new string('1', 64);
                            Check(AuditChainHasher.Compute(a) != h, "the previous hash is part of the hash");
                            return Task.CompletedTask;
                        }),

                    new TestCaseDescriptor("Provenance", "SourceVerifier_Statuses", "Completed jobs verify as match, mismatch, missingBlob, missingNode, or notRecorded",
                        executeAsync: async ct =>
                        {
                            await using DatabaseDriverBase db = await TestDatabase.CreateAsync(ct);
                            string dir = Path.Combine(Path.GetTempPath(), "pneuma-tests", "prov-" + Guid.NewGuid().ToString("N"));
                            try
                            {
                                DiskBlobStore blobs = new DiskBlobStore(dir);
                                FakeLiteGraphClient graph = new FakeLiteGraphClient();
                                Tenant t = await db.Tenants.CreateAsync(new Tenant { Name = "ProvTenant" }, ct);
                                Subject s = await db.Subjects.CreateAsync(new Subject { TenantId = t.Id, DisplayName = "Prov" }, ct);
                                byte[] bytes = Encoding.UTF8.GetBytes("the original document");
                                string sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

                                await JobAsync(db, blobs, graph, t.Id, s.Id, bytes, sha, sha, ct);                       // match
                                await JobAsync(db, blobs, graph, t.Id, s.Id, Encoding.UTF8.GetBytes("edited"), sha, sha, ct); // mismatch
                                await JobAsync(db, blobs, graph, t.Id, s.Id, null, sha, sha, ct);                        // missing blob
                                await JobAsync(db, blobs, graph, t.Id, s.Id, bytes, sha, null, ct);                      // missing node
                                await JobAsync(db, blobs, graph, t.Id, s.Id, bytes, null, sha, ct);                     // not recorded

                                SourceVerifier verifier = new SourceVerifier(db, blobs, new FakeGraphRepositoryFactory(graph));
                                SourceVerificationReport report = await verifier.VerifySubjectAsync(t.Id, s.Id, 0, 50, ct);
                                Check(report.Checked == 5 && report.TotalRecords == 5 && report.EndOfResults, "five jobs checked");
                                Check(report.Matched == 1 && report.Mismatched == 1 && report.NotRecorded == 1 && report.Missing == 2,
                                    "statuses: " + String.Join(", ", report.Results.Select(r => r.Status)));
                                SourceVerificationReport paged = await verifier.VerifySubjectAsync(t.Id, s.Id, 0, 2, ct);
                                Check(paged.Checked == 2 && !paged.EndOfResults, "a page of two");
                            }
                            finally
                            {
                                try { Directory.Delete(dir, true); } catch (Exception) { }
                            }
                        })
                });
        }

        private static async Task JobAsync(DatabaseDriverBase db, IBlobStore blobs, FakeLiteGraphClient graph, string tenantId, string subjectId, byte[]? blob, string? recorded, string? nodeHash, CancellationToken ct)
        {
            IngestionJob job = await db.IngestionJobs.CreateAsync(new IngestionJob { TenantId = tenantId, SubjectId = subjectId, LinkId = "lnk_" + Guid.NewGuid().ToString("N"), SourceUrl = "https://example.com/" + Guid.NewGuid().ToString("N"), Status = IngestionStatusEnum.Queued }, ct);
            if (blob != null) job.BlobKey = await blobs.WriteAsync("prov/" + job.Id, blob, ct);
            else job.BlobKey = "prov/missing-" + job.Id;
            job.Status = IngestionStatusEnum.Completed;
            job.CompletedUtc = DateTime.UtcNow;
            job.SourceSha256 = recorded;
            await db.IngestionJobs.UpdateAsync(job, ct);

            GraphNode source = new GraphNode { NodeType = Ontology.NodeSource, Name = job.SourceUrl ?? "source" };
            source.Tags[Ontology.TagNodeType] = Ontology.NodeSource;
            source.Tags[Ontology.TagAssertedByJob] = job.Id;
            source.Tags[Ontology.TagSubjectId] = subjectId;
            if (nodeHash != null) source.Tags[Ontology.TagSha256] = nodeHash;
            await graph.CreateNodeAsync(source, ct);
        }

        private static GraphEdit Edit(string tenantId, string subjectId, string entityId, GraphEditOperationEnum operation, DateTime createdUtc)
        {
            return new GraphEdit
            {
                TenantId = tenantId,
                SubjectId = subjectId,
                EntityKind = GraphEntityKindEnum.Node,
                EntityId = entityId,
                Operation = operation,
                BeforeJson = "{\"before\":true}",
                AfterJson = "{\"after\":true}",
                UserId = "usr_1",
                CreatedUtc = createdUtc
            };
        }

        private static AuditRecord Audit(string reason)
        {
            return new AuditRecord
            {
                EventType = AuditEventTypeEnum.GraphEdit,
                TenantId = "ten_a",
                UserId = "usr_1",
                ResourceId = "node_1",
                HttpMethod = "PUT",
                UrlPath = "/v1.0/graph/nodes/node_1",
                DenialReason = reason,
                StatusCode = 200
            };
        }

        private static LoggingModule Quiet()
        {
            LoggingModule logging = new LoggingModule();
            logging.Settings.EnableConsole = false;
            return logging;
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
