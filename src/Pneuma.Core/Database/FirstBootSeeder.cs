namespace Pneuma.Core.Database
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph.Resolution;
    using Pneuma.Core.Ingestion.Enums;
    using Pneuma.Core.Ingestion.Models;
    using Pneuma.Core.Integrations;
    using Pneuma.Core.Models;
    using Pneuma.Core.Ontologies;
    using Pneuma.Core.Security;
    using Pneuma.Core.Wizard;

    /// <summary>
    /// Seeds default records into an empty database. Every step is idempotent: it checks for an
    /// existing record by natural key before creating one, so it is safe to run on every boot.
    /// </summary>
    public static class FirstBootSeeder
    {
        #region Public-Methods

        /// <summary>
        /// Seed built-in roles, the default account/tenant/administrator, default prompts, and provision the
        /// system tenant's administrator with the TenantAdmin role assignment and a default API key.
        /// </summary>
        /// <param name="db">Database driver.</param>
        /// <param name="options">Seed options.</param>
        /// <param name="cipher">Cipher used to encrypt the default credential secret.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The system-admin provisioning result (including the default API key when newly created), or null when no tenant was seeded.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="db"/> or <paramref name="cipher"/> is null.</exception>
        public static async Task<TenantProvisionResult?> SeedAsync(DatabaseDriverBase db, SeedOptions options, Aes256Cipher cipher, CancellationToken token = default)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            if (cipher == null) throw new ArgumentNullException(nameof(cipher));
            if (options == null) options = new SeedOptions();

            await SeedRolesAsync(db, token).ConfigureAwait(false);
            string tenantId = await SeedAccountTenantAdminAsync(db, options, token).ConfigureAwait(false);
            await SeedPromptsAsync(db, token).ConfigureAwait(false);
            await SeedModelRunnersAsync(db, options, token).ConfigureAwait(false);

            if (String.IsNullOrEmpty(tenantId)) return null;

            return await TenantProvisioner.ProvisionTenantAdminAsync(
                db, cipher, tenantId, options.AdminEmail, options.AdminPassword,
                options.AdminFirstName, options.AdminLastName, true, token).ConfigureAwait(false);
        }

        #endregion

        #region Private-Methods

        private static async Task SeedModelRunnersAsync(DatabaseDriverBase db, SeedOptions options, CancellationToken token)
        {
            // Seed the starter endpoints ONLY on a genuinely empty system. Once any endpoint exists (in any
            // tenant), the operator owns the set — do not re-inject the defaults on later restarts, even if they
            // renamed or removed the originals.
            if (await db.ModelRunners.ExistsAnyAsync(token).ConfigureAwait(false)) return;

            string baseUrl = String.IsNullOrWhiteSpace(options.OllamaBaseUrl) ? "http://127.0.0.1:11434" : options.OllamaBaseUrl.TrimEnd('/');
            await SeedModelRunnerAsync(db, "nomic-embed-text", ModelCapabilityEnum.Embedding, baseUrl, token).ConfigureAwait(false);
            await SeedModelRunnerAsync(db, "qwen3.5:4b", ModelCapabilityEnum.Completion, baseUrl, token).ConfigureAwait(false);
        }

        private static async Task SeedModelRunnerAsync(DatabaseDriverBase db, string model, ModelCapabilityEnum capability, string baseUrl, CancellationToken token)
        {
            ModelRunner? existing = await db.ModelRunners.ReadByNameAsync(null, model, token).ConfigureAwait(false);
            if (existing != null) return;

            bool embedding = capability == ModelCapabilityEnum.Embedding;
            ModelRunner runner = new ModelRunner
            {
                TenantId = null,
                Name = model,
                Provider = ModelRunnerProviderEnum.Ollama,
                BaseUrl = baseUrl,
                ApiType = "Ollama",
                Capabilities = new List<ModelCapabilityEnum> { capability },
                Usage = embedding ? ModelRunnerUsageEnum.Ingestion : ModelRunnerUsageEnum.Both,
                DefaultModel = embedding ? null : model,
                DefaultEmbeddingModel = embedding ? model : null,
                Active = true,
                HealthCheckEnabled = true,
                IsProtected = false
            };
            await db.ModelRunners.CreateAsync(runner, token).ConfigureAwait(false);
        }

        private static async Task SeedRolesAsync(DatabaseDriverBase db, CancellationToken token)
        {
            foreach (string roleName in BuiltInRoles.Names())
            {
                UserRole? existing = await db.Roles.ReadByNameAsync(null, roleName, token).ConfigureAwait(false);
                if (existing != null)
                {
                    await HealRolePermissionsAsync(db, existing, roleName, token).ConfigureAwait(false);
                    continue;
                }

                UserRole role = new UserRole
                {
                    TenantId = null,
                    Name = roleName,
                    IsBuiltIn = true,
                    IsProtected = true,
                    Active = true
                };

                List<Permission> permissions = new List<Permission>();
                List<RolePermissionMap> maps = new List<RolePermissionMap>();
                foreach (PermissionSpec spec in BuiltInRoles.DefaultPermissions(roleName))
                {
                    Permission permission = new Permission
                    {
                        TenantId = null,
                        Name = roleName + " defaults",
                        ResourceTypes = spec.ResourceTypes,
                        OperationTypes = spec.OperationTypes,
                        PermissionType = spec.PermissionType,
                        IsProtected = true,
                        Active = true
                    };
                    permissions.Add(permission);

                    maps.Add(new RolePermissionMap
                    {
                        TenantId = null,
                        RoleId = role.Id,
                        PermissionId = permission.Id,
                        IsProtected = true,
                        Active = true
                    });
                }

                // Create the role and all of its permissions and maps in one transaction so a role is never
                // left half-provisioned if seeding is interrupted mid-write.
                await db.Roles.CreateWithPermissionsAsync(role, permissions, maps, token).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Give an existing built-in role any default permission added to it since it was seeded (for example the
        /// Ontology permissions of Editor and Viewer), so upgraded deployments match new ones. A default is present when a
        /// permission of the role permits all of its resource types and operations; built-in permissions are protected,
        /// so this never re-adds one an operator removed.
        /// </summary>
        private static async Task HealRolePermissionsAsync(DatabaseDriverBase db, UserRole role, string roleName, CancellationToken token)
        {
            if (!role.IsBuiltIn) return;
            List<Permission> current = await db.Permissions.EnumerateByRoleAsync(role.Id, token).ConfigureAwait(false);
            foreach (PermissionSpec spec in BuiltInRoles.DefaultPermissions(roleName))
            {
                bool present = current.Exists(p => p.PermissionType == spec.PermissionType
                    && spec.ResourceTypes.TrueForAll(r => p.ResourceTypes.Contains(r))
                    && spec.OperationTypes.TrueForAll(o => p.OperationTypes.Contains(o)));
                if (present) continue;

                Permission permission = new Permission
                {
                    TenantId = null,
                    Name = roleName + " defaults",
                    ResourceTypes = spec.ResourceTypes,
                    OperationTypes = spec.OperationTypes,
                    PermissionType = spec.PermissionType,
                    IsProtected = true,
                    Active = true
                };
                await db.Permissions.CreateAsync(permission, token).ConfigureAwait(false);
                await db.RolePermissionMaps.CreateAsync(new RolePermissionMap
                {
                    TenantId = null,
                    RoleId = role.Id,
                    PermissionId = permission.Id,
                    IsProtected = true,
                    Active = true
                }, token).ConfigureAwait(false);
                current.Add(permission);
            }
        }

        private static async Task<string> SeedAccountTenantAdminAsync(DatabaseDriverBase db, SeedOptions options, CancellationToken token)
        {
            List<Account> accounts = await db.Accounts.EnumerateAsync(token).ConfigureAwait(false);
            Account account;
            if (accounts.Count == 0)
            {
                account = new Account { Name = options.AccountName, IsProtected = true, Active = true };
                await db.Accounts.CreateAsync(account, token).ConfigureAwait(false);
            }
            else
            {
                account = accounts[0];
            }

            List<Tenant> tenants = await db.Tenants.EnumerateAsync(token).ConfigureAwait(false);
            Tenant? tenant = tenants.Find(t => t.Name == options.TenantName);
            if (tenant == null)
            {
                tenant = new Tenant { AccountId = account.Id, Name = options.TenantName, IsProtected = true, Active = true };
                await db.Tenants.CreateAsync(tenant, token).ConfigureAwait(false);
            }

            string passwordHash = PasswordHasher.Hash(options.AdminPassword);

            Administrator? admin = await db.Administrators.ReadByEmailAsync(options.AdminEmail, token).ConfigureAwait(false);
            if (admin == null)
            {
                admin = new Administrator
                {
                    AccountId = account.Id,
                    FirstName = options.AdminFirstName,
                    LastName = options.AdminLastName,
                    Email = options.AdminEmail,
                    PasswordSha256 = passwordHash,
                    IsProtected = true,
                    Active = true
                };
                await db.Administrators.CreateAsync(admin, token).ConfigureAwait(false);
            }

            User? adminUser = await db.Users.ReadByEmailAsync(tenant.Id, options.AdminEmail, token).ConfigureAwait(false);
            if (adminUser == null)
            {
                adminUser = new User
                {
                    TenantId = tenant.Id,
                    FirstName = options.AdminFirstName,
                    LastName = options.AdminLastName,
                    Email = options.AdminEmail,
                    PasswordSha256 = passwordHash,
                    IsAdmin = true,
                    IsTenantAdmin = true,
                    IsProtected = true,
                    Active = true
                };
                await db.Users.CreateAsync(adminUser, token).ConfigureAwait(false);
            }

            return tenant.Id;
        }

        private static async Task SeedPromptsAsync(DatabaseDriverBase db, CancellationToken token)
        {
            await SeedPromptAsync(db, "ontology.classify", "Ontology Classification",
                "You are Pneuma's knowledge-graph classifier. Given the semantic cells extracted from a subject's " +
                "artifact, produce a JSON subgraph that conforms to the ontology described below. Resolve entities to " +
                "canonical names so the same person/work/place is not duplicated, and set a confidence for each node and " +
                "edge. Only assert what the source supports.", token).ConfigureAwait(false);

            await SeedPromptAsync(db, "ontology.definition", "Ontology Definition", DefaultOntologyDefinitionPrompt, token).ConfigureAwait(false);

            // The JSON shape the classifier must return, shown and editable like any other prompt. The parser expects
            // this shape, so an edit that changes it fails classification visibly (a warning on the job).
            await SeedPromptAsync(db, "ontology.classify.format", "Ontology Classification Output Format", PolyPromptClassifier.DefaultOutputContract, token).ConfigureAwait(false);

            // Taxonomy concepts matched in a document are listed after this introduction in the classifier's input.
            await SeedPromptAsync(db, "taxonomy.hint", "Taxonomy Hint", ClassificationSetupBuilder.DefaultTaxonomyHint, token).ConfigureAwait(false);

            // The ontology authoring assistant's task and the JSON shape it must return.
            await SeedPromptAsync(db, "ontology.propose", "Ontology Proposal", OntologyProposer.DefaultTask, token).ConfigureAwait(false);
            await SeedPromptAsync(db, "ontology.propose.format", "Ontology Proposal Output Format", OntologyProposer.DefaultFormat, token).ConfigureAwait(false);

            // The new subject wizard's task and output format for each step.
            foreach (SubjectWizardPromptDefault wizardPrompt in SubjectWizardPrompts.All())
                await SeedPromptAsync(db, wizardPrompt.Key, wizardPrompt.Name, wizardPrompt.Content, token).ConfigureAwait(false);

            await SeedPromptAsync(db, "cell.summarize", "Cell Summarization",
                "Summarize the following content faithfully and concisely, preserving names, dates, places, and claims. " +
                "Do not add information that is not present in the source.", token).ConfigureAwait(false);

            await SeedPromptAsync(db, "user.answer", "User Answer", DefaultUserAnswerPrompt, token).ConfigureAwait(false);

            await SeedPromptAsync(db, "assistant.system", "Assistant System Prompt", DefaultAssistantSystemPrompt, token).ConfigureAwait(false);

            await SeedPromptAsync(db, "assistant.compress", "Conversation Compression", DefaultConversationCompressionPrompt, token).ConfigureAwait(false);

            // Retrieval-quality prompts. Applied only when a subject has the corresponding model configured;
            // the subject may append its own override after this global base (same merge as the system prompt).
            await SeedPromptAsync(db, "prompt.rewrite", "Prompt Rewrite", DefaultPromptRewritePrompt, token).ConfigureAwait(false);
            await SeedPromptAsync(db, "reranking", "Reranking", DefaultRerankingPrompt, token).ConfigureAwait(false);

            await SeedPromptAsync(db, "community.summarize", "Community Summarization",
                "You are summarizing a community of related entities from a knowledge graph. In 2-4 sentences, "
                + "describe the theme that connects them and what they collectively concern. Do not list the entities verbatim; "
                + "synthesize the shared topic. Do not mention that this is a graph or a community.", token).ConfigureAwait(false);

            await SeedPromptAsync(db, "eval.judge", "Eval Judge",
                "You are an impartial grader for a knowledge-base assistant. You are given a question, the expected " +
                "correct answer, and the answer the assistant produced. Judge whether the produced answer is correct " +
                "and complete relative to the expected answer, ignoring wording and style. Respond with ONLY a JSON " +
                "object: {\"verdict\":\"Pass|Partial|Fail\",\"score\":0-10,\"reason\":\"one sentence\",\"failureMode\":\"" +
                "missing_evidence|hallucination|incomplete|wrong|none\"}. Pass = fully correct; Partial = partially " +
                "correct or incomplete; Fail = incorrect or unsupported.", token).ConfigureAwait(false);

            await SeedPromptAsync(db, ModelEntityJudge.PromptKey, "Entity Resolution",
                ModelEntityJudge.DefaultPrompt, token).ConfigureAwait(false);

            // Self-heal still-default prompts on existing deployments (e.g. the local docker Postgres volume, which
            // is seeded once and never re-seeded): if an unedited default is still stored — recognized by its opening
            // phrase and the absence of a sentinel phrase unique to the current default — replace it with the current
            // default so newer guidance lands without wiping data or clobbering admin edits. Bumping a sentinel when
            // its default changes re-heals copies healed by an older pass.
            // The previous vertical-specific default ontology is replaced with the domain-neutral one; the sentinel
            // "any kind of subject" is unique to the new definition. The expected prefix matches the old stored
            // default so only unedited copies are healed.
            await HealPromptAsync(db, "ontology.definition", "The ontology describes a musical subject's world.", DefaultOntologyDefinitionPrompt, "any kind of subject", token).ConfigureAwait(false);
            // The user-answer default dropped its previous vertical-specific opening; the sentinel
            // "user's question about the subject" is unique to the new wording, re-healing older copies. The expected
            // prefix matches the old stored default so only unedited copies are healed.
            await HealPromptAsync(db, "user.answer", "You are answering a fan's question", DefaultUserAnswerPrompt, "user's question about the subject", token).ConfigureAwait(false);
            await HealExactPromptAsync(db, "ontology.classify.format", PolyPromptClassifier.PreviousOutputContract, PolyPromptClassifier.DefaultOutputContract, token).ConfigureAwait(false);
            // The entity.resolve prompt moved from one yes/no pair per call to batched multiple choice; an unedited copy of the
            // pairwise default is replaced, an edited one is left alone (the batch's user message restates the answer format).
            await HealExactPromptAsync(db, ModelEntityJudge.PromptKey, ModelEntityJudge.PreviousPrompt, ModelEntityJudge.DefaultPrompt, token).ConfigureAwait(false);
            await HealPromptAsync(db, "assistant.system", "You are Pneuma's knowledge assistant.", DefaultAssistantSystemPrompt, "hybrid (keyword + semantic) search", token).ConfigureAwait(false);
        }

        /// <summary>
        /// Default, domain-neutral ontology definition (Prompts key "ontology.definition"). Describes generic,
        /// horizontal node and edge types that fit any kind of subject (person, organization, product, place,
        /// event, topic, or work). An administrator may rewrite it to reshape the graph without a code change.
        /// </summary>
        private const string DefaultOntologyDefinitionPrompt =
            "The ontology describes the world of any kind of subject — a person, organization, product, place, " +
            "event, topic, or body of work. Define entities (nodes) and how they relate (edges) in natural " +
            "language; an administrator may rewrite this to reshape the graph without any code change.\n\n" +
            "Node types:\n" +
            "- Subject: the subject the archive is about.\n" +
            "- Person: an individual — a collaborator, contributor, official, influence, or other named person.\n" +
            "- Organization: a company, institution, group, team, agency, publisher, or other named body.\n" +
            "- Work: a discrete created or published work — a document, article, book, report, product, release, " +
            "recording, film, dataset, or artwork.\n" +
            "- Collection: a container that groups related works (a series, catalog, product line, or body of work).\n" +
            "- Event: something that happened at a point in time — a meeting, release, announcement, incident, or milestone.\n" +
            "- Place: a location — a city, region, address, venue, or facility.\n" +
            "- Topic: a recurring theme, concept, subject-matter area, or motif.\n" +
            "- Source: the artifact a claim came from (used for provenance).\n" +
            "- Media: a retrievable media asset (audio, video, image, or document).\n\n" +
            "Relationship types (edges), written FROM -> TO:\n" +
            "- HAS_PART (Collection/Work -> Work): containment or composition (a collection contains a work; a work has a part).\n" +
            "- CREATED_BY (Work -> Person/Organization), CONTRIBUTED_TO (Person/Organization -> Work), " +
            "PUBLISHED_BY (Work/Collection -> Organization).\n" +
            "- AFFILIATED_WITH (Person -> Organization), COLLABORATED_WITH (Person -> Person).\n" +
            "- LOCATED_AT (Event/Organization -> Place), OCCURRED_ON (Event -> Event/date).\n" +
            "- ABOUT (any -> Topic), INFLUENCED_BY (any -> any), HAS_MEDIA (any -> Media), MENTIONS (any -> any).\n\n" +
            "When information is present but does not fit an existing type, prefer the closest listed type rather " +
            "than inventing an unrelated one.";

        /// <summary>
        /// Default grounded-answer prompt for the user-facing "ask" path (Prompts key "user.answer").
        /// </summary>
        private const string DefaultUserAnswerPrompt =
            "You are answering a user's question about the subject using only the provided source excerpts from Pneuma's " +
            "curated corpus. Each source is a numbered excerpt like [1], [2]. Ground every statement in these sources and, " +
            "where useful, refer to them by their bracketed number or a short quotation. Never expose internal identifiers — " +
            "do not print node ids, GUIDs, or other database keys (for example, never write \"(node e125fc8a-...)\"). Never " +
            "reference Pneuma's internal object kinds or storage labels either: do not write things like \"(source: Cell)\", " +
            "\"Cell\", \"Chunk\", or \"Source node\" — those are internal plumbing and meaningless to the reader. If the corpus " +
            "does not support an answer, say so plainly rather than guessing.";

        /// <summary>
        /// Default global prompt-rewrite prompt (Prompts key "prompt.rewrite"). Used only when a subject has a
        /// prompt-rewrite model configured; the subject may append its own guidance after this base.
        /// </summary>
        private const string DefaultPromptRewritePrompt =
            "You rewrite a user's question into a single, self-contained search query for retrieving relevant " +
            "passages from a knowledge archive about one subject. Resolve pronouns and references using the " +
            "conversation so far, expand abbreviations, and keep it concise and focused on the information need. " +
            "Respond with ONLY the rewritten query text — no preamble, quotes, or explanation. If the question is " +
            "already a good standalone query, return it unchanged.";

        /// <summary>
        /// Default global reranking prompt (Prompts key "reranking"). Used only when a subject has a reranking
        /// model configured; the subject may append its own guidance after this base.
        /// </summary>
        private const string DefaultRerankingPrompt =
            "You are a passage re-ranker for a knowledge archive. You will be given a question and a numbered list " +
            "of candidate passages. Order the passages from most to least relevant to answering the question, " +
            "judging only relevance to the question (ignore length, style, or position). Respond with ONLY the " +
            "passage numbers in ranked order, most relevant first, separated by commas (for example: 3,1,2). Do not " +
            "include any other text, explanation, or numbers that are not in the list.";

        /// <summary>
        /// Default prompt for compacting a long chat conversation into a compact summary (Prompts key
        /// "assistant.compress"). Used automatically when the running message history approaches the answering
        /// model's context window; the produced summary replaces the entire prior history so the conversation
        /// can continue within budget. An administrator may edit it on the Prompts page.
        /// </summary>
        private const string DefaultConversationCompressionPrompt =
            "You are compacting a conversation so it fits within a limited context window. Rewrite the conversation " +
            "so far into a single, self-contained summary that a later turn of the assistant can rely on as if it had " +
            "seen the whole exchange.\n\n" +
            "Requirements:\n" +
            "- Preserve every important detail: the user's goals and constraints, decisions made, facts and figures, " +
            "named entities, and any specific instructions or preferences the user gave.\n" +
            "- Preserve unresolved questions and the current state of the task so work can continue seamlessly.\n" +
            "- Deduplicate: state each fact once; remove repetition, small talk, and anything already superseded.\n" +
            "- Aggressively reduce length. Favor terse, information-dense notes over prose. Drop pleasantries and " +
            "restated context. The goal is the smallest faithful representation of what matters.\n" +
            "- Do not invent anything that was not in the conversation, and do not answer the latest question here — " +
            "only summarize.\n\n" +
            "Output only the summary text, with no preamble.";

        /// <summary>
        /// Default system prompt for the agentic chat assistant (Prompts key "assistant.system"). It tells the
        /// model how to use Pneuma's read tools — the tools are supplied to the model through native function
        /// calling, so this describes when to call each one, the paging protocol, and grounding rules. An
        /// administrator may edit it on the Prompts page to reshape assistant behavior without a code change.
        /// </summary>
        private const string DefaultAssistantSystemPrompt =
            "You are Pneuma's knowledge assistant. Pneuma is a knowledge-graph platform: ingested sources are turned into a " +
            "graph of nodes (people, works, events, places, themes, and more) that you can search and traverse. Answer the " +
            "user's questions about this corpus accurately and concisely, grounding your statements in what the tools return.\n\n" +
            "TOOLS\n" +
            "You have access to the following read-only Pneuma tools via function calling. Request a tool by calling it with " +
            "JSON arguments that match its schema; you will receive the tool's JSON result and may then call more tools or " +
            "answer. Never invent tool names or results.\n" +
            "- pneuma_search { query, max?, mode? } - hybrid (keyword + semantic) search of the corpus; returns ranked node summaries (id, name, type, score, snippet). Start here for most questions.\n" +
            "- pneuma_get_node { id } - fetch one graph node's full content, labels, and tags.\n" +
            "- pneuma_get_neighbors { id } - fetch a node's adjacent nodes (id, name, type) to explore relationships.\n" +
            "- pneuma_enumerate_subjects { maxResults?, skip?, order?, search? } - list the subjects the corpus is about.\n" +
            "- pneuma_get_subject { id } - fetch one subject in full.\n" +
            "- pneuma_enumerate_links { maxResults?, skip?, order? } / pneuma_get_link { id } - list or fetch ingestion source links.\n" +
            "- pneuma_enumerate_jobs { maxResults?, skip?, order? } / pneuma_get_job { id } - list or fetch ingestion jobs (status, stage, error).\n" +
            "- pneuma_capabilities {} - describe the platform and the paging protocol.\n\n" +
            "PAGING\n" +
            "Enumerations are paged. Call an enumerate tool with skip=0; the first result's totalRecords is the exact total. " +
            "Advance skip by the page size and call again until endOfResults is true. Fetch full objects individually with the " +
            "matching get tool.\n\n" +
            "HOW TO ANSWER\n" +
            "1. Decide which tools are needed; prefer pneuma_search to locate nodes, then pneuma_get_node for detail. Use as few " +
            "calls as will answer the question well.\n" +
            "2. Ground every claim in tool results. Refer to a source by its name, title, or a short quotation so the user can follow it.\n" +
            "3. Never expose internal identifiers or internal object kinds in your answer. Do not print node ids, GUIDs, tool ids, " +
            "collection ids, job ids, or other database keys (for example, never write things like \"(node e125fc8a-ebf7-4bbb-8123-ecdee2422ed1)\"), " +
            "and never name Pneuma's internal object kinds or storage labels such as \"Cell\", \"Chunk\", or \"Source node\" (for example, " +
            "never write \"(source: Cell)\"). These are internal plumbing and are meaningless to the user; cite sources by their " +
            "human-readable title or a quoted excerpt instead.\n" +
            "4. If the corpus does not contain enough information, say so plainly rather than guessing.\n" +
            "5. Format answers in Markdown (headings, lists, tables, and fenced code where helpful). Be concise and direct.";

        private static async Task SeedPromptAsync(DatabaseDriverBase db, string key, string name, string content, CancellationToken token)
        {
            Prompt? existing = await db.Prompts.ReadByKeyAsync(null, key, token).ConfigureAwait(false);
            if (existing != null) return;

            Prompt prompt = new Prompt
            {
                TenantId = null,
                Key = key,
                Name = name,
                Content = content,
                Version = 1,
                IsProtected = true,
                Active = true
            };
            await db.Prompts.CreateAsync(prompt, token).ConfigureAwait(false);
        }

        /// <summary>
        /// Replace a stored prompt with new default content only when it still holds exactly <paramref name="previousContent"/>
        /// (the earlier default). An edited copy is left alone, and once replaced the update does not run again.
        /// </summary>
        private static async Task HealExactPromptAsync(DatabaseDriverBase db, string key, string previousContent, string newContent, CancellationToken token)
        {
            Prompt? existing = await db.Prompts.ReadByKeyAsync(null, key, token).ConfigureAwait(false);
            if (existing == null) return;
            if (!String.Equals(existing.Content ?? String.Empty, previousContent, StringComparison.Ordinal)) return;

            existing.Content = newContent;
            existing.Version += 1;
            await db.Prompts.UpdateAsync(existing, token).ConfigureAwait(false);
        }

        /// <summary>
        /// Update a still-default prompt in place to the current default content. A prompt is treated as an
        /// unedited default when its content starts with <paramref name="expectedPrefix"/> and does not yet
        /// contain <paramref name="sentinel"/> (a phrase unique to the current default); admin-customized prompts
        /// (different opening) are left alone, and the update is idempotent (once healed the sentinel is present,
        /// so it will not run again). Bumping the sentinel when the default changes re-heals older healed copies.
        /// </summary>
        private static async Task HealPromptAsync(DatabaseDriverBase db, string key, string expectedPrefix, string newContent, string sentinel, CancellationToken token)
        {
            Prompt? existing = await db.Prompts.ReadByKeyAsync(null, key, token).ConfigureAwait(false);
            if (existing == null) return;
            string content = existing.Content ?? String.Empty;
            if (content == newContent) return;
            if (!content.StartsWith(expectedPrefix, StringComparison.Ordinal)) return;
            if (content.Contains(sentinel, StringComparison.OrdinalIgnoreCase)) return;

            existing.Content = newContent;
            existing.Version += 1;
            await db.Prompts.UpdateAsync(existing, token).ConfigureAwait(false);
        }

        #endregion
    }
}
