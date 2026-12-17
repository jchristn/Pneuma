namespace Pneuma.Core.Database.Sqlite.Queries
{
    using System.Collections.Generic;
    using Pneuma.Core.Database;

    /// <summary>
    /// SQLite schema definition, expressed as ordered, idempotent migrations.
    /// </summary>
    internal static class SqliteSchema
    {
        /// <summary>Bootstrap statement for the leases table, run before migrations so they can be applied under a lease.</summary>
        internal const string LeasesTable = "CREATE TABLE IF NOT EXISTS leases (name TEXT PRIMARY KEY, holder TEXT NOT NULL, expiresutc TEXT NOT NULL, updatedutc TEXT NOT NULL);";

        /// <summary>
        /// All schema migrations in version order.
        /// </summary>
        internal static List<SchemaMigration> Migrations
        {
            get
            {
                List<SchemaMigration> list = new List<SchemaMigration>();
                list.Add(new SchemaMigration(1, "Initial Pneuma schema", InitialStatements()));
                list.Add(new SchemaMigration(2, "Add ingestion job embedding/completion endpoint ids", new List<string>
                {
                    "ALTER TABLE ingestionjobs ADD COLUMN embeddingendpointid TEXT;",
                    "ALTER TABLE ingestionjobs ADD COLUMN completionendpointid TEXT;"
                }));
                list.Add(new SchemaMigration(3, "Add ingestion job RecallDB collection id", new List<string>
                {
                    "ALTER TABLE ingestionjobs ADD COLUMN collectionid TEXT;"
                }));
                list.Add(new SchemaMigration(4, "Add tenant LiteGraph tenant/graph GUIDs", new List<string>
                {
                    "ALTER TABLE tenants ADD COLUMN litegraphtenantguid TEXT;",
                    "ALTER TABLE tenants ADD COLUMN litegraphgraphguid TEXT;"
                }));
                list.Add(new SchemaMigration(5, "Add ingestion job event queue duration", new List<string>
                {
                    "ALTER TABLE ingestionjobevents ADD COLUMN queuedurationms REAL;"
                }));
                list.Add(new SchemaMigration(6, "Add subject slug, prompts, thinking, retention, deletion status", new List<string>
                {
                    "ALTER TABLE subjects ADD COLUMN urlslug TEXT;",
                    "ALTER TABLE subjects ADD COLUMN thinkingenabled INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE subjects ADD COLUMN systemprompt TEXT;",
                    "ALTER TABLE subjects ADD COLUMN ontologyclassifyprompt TEXT;",
                    "ALTER TABLE subjects ADD COLUMN ontologydefinitionprompt TEXT;",
                    "ALTER TABLE subjects ADD COLUMN historyretentiondays INTEGER NOT NULL DEFAULT 90;",
                    "ALTER TABLE subjects ADD COLUMN deletionstatus TEXT NOT NULL DEFAULT 'None';",
                    "CREATE INDEX IF NOT EXISTS idx_subjects_slug ON subjects (tenantid, urlslug);"
                }));
                list.Add(new SchemaMigration(7, "Add chat history and feedback tables", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS chatturns (" +
                        "id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, subjectid TEXT, userid TEXT, " +
                        "question TEXT, answer TEXT, thinking TEXT, model TEXT, " +
                        "prompttokens INTEGER NOT NULL DEFAULT 0, completiontokens INTEGER NOT NULL DEFAULT 0, totaltokens INTEGER NOT NULL DEFAULT 0, " +
                        "timetofirsttokenms REAL, generationms REAL, thinkingms REAL, " +
                        "contextsize INTEGER NOT NULL DEFAULT 0, citationsjson TEXT, createdutc TEXT NOT NULL);",
                    "CREATE INDEX IF NOT EXISTS idx_chatturns_tenant_subject ON chatturns (tenantid, subjectid, createdutc);",
                    "CREATE TABLE IF NOT EXISTS chatfeedback (" +
                        "id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, turnid TEXT NOT NULL, subjectid TEXT, userid TEXT, " +
                        "rating TEXT, comment TEXT, createdutc TEXT NOT NULL);",
                    "CREATE INDEX IF NOT EXISTS idx_chatfeedback_tenant_subject ON chatfeedback (tenantid, subjectid, createdutc);",
                    "CREATE INDEX IF NOT EXISTS idx_chatfeedback_turn ON chatfeedback (turnid);"
                }));
                list.Add(new SchemaMigration(8, "Add subject id to ingestion job events", new List<string>
                {
                    "ALTER TABLE ingestionjobevents ADD COLUMN subjectid TEXT;",
                    "UPDATE ingestionjobevents SET subjectid = (SELECT j.subjectid FROM ingestionjobs j WHERE j.id = ingestionjobevents.jobid) WHERE subjectid IS NULL;",
                    "CREATE INDEX IF NOT EXISTS idx_jobevents_tenant_subject ON ingestionjobevents (tenantid, subjectid, createdutc);"
                }));
                list.Add(new SchemaMigration(9, "Add subject ask-page tagline", new List<string>
                {
                    "ALTER TABLE subjects ADD COLUMN tagline TEXT;",
                    "UPDATE subjects SET tagline = 'Get an answer grounded in the archive, with the sources that support it.' WHERE tagline IS NULL;"
                }));
                list.Add(new SchemaMigration(10, "Add subject models, collection, and rerank/rewrite prompts", new List<string>
                {
                    "ALTER TABLE subjects ADD COLUMN embeddingmodel TEXT;",
                    "ALTER TABLE subjects ADD COLUMN inferencemodel TEXT;",
                    "ALTER TABLE subjects ADD COLUMN rerankingmodel TEXT;",
                    "ALTER TABLE subjects ADD COLUMN promptrewritemodel TEXT;",
                    "ALTER TABLE subjects ADD COLUMN collection TEXT;",
                    "ALTER TABLE subjects ADD COLUMN rerankingprompt TEXT;",
                    "ALTER TABLE subjects ADD COLUMN promptrewriteprompt TEXT;",
                    "UPDATE subjects SET rerankingprompt = 'Rank the candidate passages by how well they help answer the question. Consider only relevance, not length or writing style.' WHERE rerankingprompt IS NULL;",
                    "UPDATE subjects SET promptrewriteprompt = 'Rewrite the question into a single, self-contained search query for this subject''s archive: resolve references, expand abbreviations, and keep it concise.' WHERE promptrewriteprompt IS NULL;"
                }));
                list.Add(new SchemaMigration(11, "Add chat-turn performance telemetry", new List<string>
                {
                    "ALTER TABLE chatturns ADD COLUMN performancejson TEXT;",
                    "ALTER TABLE chatturns ADD COLUMN performanceschemaversion INTEGER NOT NULL DEFAULT 0;",
                    "CREATE TABLE IF NOT EXISTS chatturnperfevents (" +
                        "id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, turnid TEXT NOT NULL, subjectid TEXT, " +
                        "stage TEXT, kind TEXT, provider TEXT, model TEXT, " +
                        "durationms REAL, timetofirsttokenms REAL, " +
                        "prompttokens INTEGER NOT NULL DEFAULT 0, completiontokens INTEGER NOT NULL DEFAULT 0, " +
                        "success INTEGER NOT NULL DEFAULT 1, createdutc TEXT NOT NULL);",
                    "CREATE INDEX IF NOT EXISTS idx_perfevents_tenant_subject ON chatturnperfevents (tenantid, subjectid, createdutc);",
                    "CREATE INDEX IF NOT EXISTS idx_perfevents_turn ON chatturnperfevents (turnid);"
                }));
                list.Add(new SchemaMigration(12, "Add subject and chat-turn retrieval facet filters", new List<string>
                {
                    "ALTER TABLE subjects ADD COLUMN retrievalfilterjson TEXT;",
                    "ALTER TABLE chatturns ADD COLUMN retrievalfilterjson TEXT;"
                }));
                list.Add(new SchemaMigration(13, "Add conversation threads and tool-call trace", new List<string>
                {
                    "ALTER TABLE chatturns ADD COLUMN threadid TEXT;",
                    "CREATE TABLE IF NOT EXISTS chatthreads (" +
                        "id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, subjectid TEXT, userid TEXT, " +
                        "title TEXT, createdutc TEXT NOT NULL, lastactivityutc TEXT NOT NULL);",
                    "CREATE INDEX IF NOT EXISTS idx_chatthreads_tenant_subject ON chatthreads (tenantid, subjectid, lastactivityutc);",
                    "CREATE TABLE IF NOT EXISTS chattoolcalls (" +
                        "id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, turnid TEXT NOT NULL, subjectid TEXT, " +
                        "toolname TEXT, argumentsjson TEXT, outputjson TEXT, success INTEGER NOT NULL DEFAULT 1, " +
                        "durationms REAL, sequence INTEGER NOT NULL DEFAULT 0, createdutc TEXT NOT NULL);",
                    "CREATE INDEX IF NOT EXISTS idx_chattoolcalls_turn ON chattoolcalls (turnid);",
                    "CREATE INDEX IF NOT EXISTS idx_chattoolcalls_tenant_subject ON chattoolcalls (tenantid, subjectid, createdutc);"
                }));
                list.Add(new SchemaMigration(14, "Add RAG evaluation facts, runs, and results", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS evalfacts (id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, subjectid TEXT NOT NULL, question TEXT, expectedanswer TEXT, category TEXT, createdutc TEXT NOT NULL);",
                    "CREATE INDEX IF NOT EXISTS idx_evalfacts_tenant_subject ON evalfacts (tenantid, subjectid, createdutc);",
                    "CREATE TABLE IF NOT EXISTS evalruns (id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, subjectid TEXT NOT NULL, status TEXT, category TEXT, totalfacts INTEGER NOT NULL DEFAULT 0, passcount INTEGER NOT NULL DEFAULT 0, partialcount INTEGER NOT NULL DEFAULT 0, failcount INTEGER NOT NULL DEFAULT 0, judgemodel TEXT, error TEXT, createdutc TEXT NOT NULL, finishedutc TEXT);",
                    "CREATE INDEX IF NOT EXISTS idx_evalruns_tenant_subject ON evalruns (tenantid, subjectid, createdutc);",
                    "CREATE TABLE IF NOT EXISTS evalresults (id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, runid TEXT NOT NULL, factid TEXT, question TEXT, expectedanswer TEXT, producedanswer TEXT, verdict TEXT, score REAL, reason TEXT, failuremode TEXT, category TEXT, createdutc TEXT NOT NULL);",
                    "CREATE INDEX IF NOT EXISTS idx_evalresults_run ON evalresults (runid);"
                }));
                list.Add(new SchemaMigration(15, "Add ingestion labels and tags to links and jobs", new List<string>
                {
                    "ALTER TABLE subjectlinks ADD COLUMN labelsjson TEXT;",
                    "ALTER TABLE subjectlinks ADD COLUMN tagsjson TEXT;",
                    "ALTER TABLE ingestionjobs ADD COLUMN labelsjson TEXT;",
                    "ALTER TABLE ingestionjobs ADD COLUMN tagsjson TEXT;"
                }));
                list.Add(new SchemaMigration(16, "Add subject consumer-chat publish flag and link content hash", new List<string>
                {
                    "ALTER TABLE subjects ADD COLUMN publishedforchat INTEGER NOT NULL DEFAULT 1;",
                    "ALTER TABLE subjectlinks ADD COLUMN contenthash TEXT;"
                }));
                list.Add(new SchemaMigration(17, "Add subject chunking configuration", new List<string>
                {
                    "ALTER TABLE subjects ADD COLUMN chunkstrategy TEXT;",
                    "ALTER TABLE subjects ADD COLUMN chunkmaxtokens INTEGER NOT NULL DEFAULT 256;",
                    "ALTER TABLE subjects ADD COLUMN chunkoverlaptokens INTEGER NOT NULL DEFAULT 32;"
                }));
                list.Add(new SchemaMigration(18, "Add subject reranker type", new List<string>
                {
                    "ALTER TABLE subjects ADD COLUMN rerankertype TEXT NOT NULL DEFAULT 'LlmListwise';"
                }));
                list.Add(new SchemaMigration(19, "Add model runner provider-specific fields", new List<string>
                {
                    "ALTER TABLE modelrunners ADD COLUMN deployment TEXT;",
                    "ALTER TABLE modelrunners ADD COLUMN apiversion TEXT;",
                    "ALTER TABLE modelrunners ADD COLUMN region TEXT;",
                    "ALTER TABLE modelrunners ADD COLUMN project TEXT;",
                    "ALTER TABLE modelrunners ADD COLUMN accesskeyid TEXT;",
                    "ALTER TABLE modelrunners ADD COLUMN sessiontokenencrypted TEXT;",
                    "ALTER TABLE modelrunners ADD COLUMN contextsize INTEGER NOT NULL DEFAULT 0;"
                }));
                list.Add(new SchemaMigration(20, "Add per-subject prompt overrides", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS subjectprompts (" +
                        "id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, subjectid TEXT NOT NULL, promptkey TEXT NOT NULL, " +
                        "content TEXT, mergemode TEXT NOT NULL DEFAULT 'Append', createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                    "CREATE UNIQUE INDEX IF NOT EXISTS idx_subjectprompts_key ON subjectprompts (tenantid, subjectid, promptkey);"
                }));
                list.Add(new SchemaMigration(21, "Add link background-deletion status", new List<string>
                {
                    "ALTER TABLE subjectlinks ADD COLUMN deletionstatus TEXT NOT NULL DEFAULT 'None';"
                }));
                list.Add(new SchemaMigration(22, "Add model runner health-check and concurrency config", new List<string>
                {
                    "ALTER TABLE modelrunners ADD COLUMN maxconcurrentrequests INTEGER NOT NULL DEFAULT 2;",
                    "ALTER TABLE modelrunners ADD COLUMN maxqueuedepth INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE modelrunners ADD COLUMN maximumtimeoutms INTEGER NOT NULL DEFAULT 60000;",
                    "ALTER TABLE modelrunners ADD COLUMN healthcheckenabled INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE modelrunners ADD COLUMN healthcheckurl TEXT;",
                    "ALTER TABLE modelrunners ADD COLUMN healthcheckmethod TEXT;",
                    "ALTER TABLE modelrunners ADD COLUMN healthcheckintervalms INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE modelrunners ADD COLUMN healthchecktimeoutms INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE modelrunners ADD COLUMN healthcheckexpectedstatuscode INTEGER NOT NULL DEFAULT 200;",
                    "ALTER TABLE modelrunners ADD COLUMN healthythreshold INTEGER NOT NULL DEFAULT 2;",
                    "ALTER TABLE modelrunners ADD COLUMN unhealthythreshold INTEGER NOT NULL DEFAULT 2;",
                    "ALTER TABLE modelrunners ADD COLUMN healthcheckuseauth INTEGER NOT NULL DEFAULT 0;"
                }));
                list.Add(new SchemaMigration(23, "Add tenant deletion status", new List<string>
                {
                    "ALTER TABLE tenants ADD COLUMN deletionstatus TEXT NOT NULL DEFAULT 'None';"
                }));
                list.Add(new SchemaMigration(24, "Enable health checks on existing model runners", new List<string>
                {
                    "UPDATE modelrunners SET healthcheckenabled = 1;"
                }));
                list.Add(new SchemaMigration(25, "Add ingestion job background-deletion status", new List<string>
                {
                    "ALTER TABLE ingestionjobs ADD COLUMN deletionstatus TEXT NOT NULL DEFAULT 'None';"
                }));
                list.Add(new SchemaMigration(26, "Add ingestion tuning singleton and subject concurrency overrides", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS ingestiontuning (" +
                        "id TEXT PRIMARY KEY, contentretrieval INTEGER NOT NULL, typedetection INTEGER NOT NULL, cellextraction INTEGER NOT NULL, " +
                        "classification INTEGER NOT NULL, graphmerge INTEGER NOT NULL, summarization INTEGER NOT NULL, chunking INTEGER NOT NULL, " +
                        "embedding INTEGER NOT NULL, indexing INTEGER NOT NULL, maxconcurrenttasks INTEGER NOT NULL, summarizationconcurrency INTEGER NOT NULL, " +
                        "summarizationmincelllength INTEGER NOT NULL, stagetimeoutseconds INTEGER NOT NULL, createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                    "ALTER TABLE subjects ADD COLUMN concurrencyoverridesjson TEXT;"
                }));
                list.Add(new SchemaMigration(27, "Add classification batching tuning", new List<string>
                {
                    "ALTER TABLE ingestiontuning ADD COLUMN classificationbatchsize INTEGER NOT NULL DEFAULT 25;",
                    "ALTER TABLE ingestiontuning ADD COLUMN classificationbatchoverlap INTEGER NOT NULL DEFAULT 3;",
                    "ALTER TABLE ingestiontuning ADD COLUMN classificationbatchconcurrency INTEGER NOT NULL DEFAULT 4;"
                }));
                list.Add(new SchemaMigration(28, "Add ingestion failure categories, warnings, completeness counters, and job attempts", new List<string>
                {
                    "ALTER TABLE ingestionjobs ADD COLUMN failurecategory TEXT;",
                    "ALTER TABLE ingestionjobs ADD COLUMN warningsjson TEXT;",
                    "ALTER TABLE ingestionjobs ADD COLUMN cellsextracted INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN classificationbatches INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN classificationbatchesfailed INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN cellnodescreated INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN cellnodesfailed INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN summariesattempted INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN summariesfailed INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN chunksproduced INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN chunksembedded INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN chunksindexed INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE subjectlinks ADD COLUMN failurecategory TEXT;",
                    "ALTER TABLE subjectlinks ADD COLUMN warningcount INTEGER NOT NULL DEFAULT 0;",
                    "CREATE TABLE IF NOT EXISTS ingestionjobattempts (id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, jobid TEXT NOT NULL, attemptnumber INTEGER NOT NULL DEFAULT 1, succeeded INTEGER NOT NULL DEFAULT 0, stage TEXT, failurecategory TEXT, message TEXT, startedutc TEXT NOT NULL, endedutc TEXT NOT NULL, createdutc TEXT NOT NULL);",
                    "CREATE INDEX IF NOT EXISTS idx_ingestionjobattempts_tenant_job ON ingestionjobattempts (tenantid, jobid, attemptnumber);"
                }));
                list.Add(new SchemaMigration(29, "Add model runner maximum retries", new List<string>
                {
                    "ALTER TABLE modelrunners ADD COLUMN maxretries INTEGER NOT NULL DEFAULT 5;"
                }));
                list.Add(new SchemaMigration(30, "Add link current job id", new List<string>
                {
                    "ALTER TABLE subjectlinks ADD COLUMN currentjobid TEXT;"
                }));
                list.Add(new SchemaMigration(31, "Add model runner maximum input tokens and subject chunk headers", new List<string>
                {
                    "ALTER TABLE modelrunners ADD COLUMN maxinputtokens INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE subjects ADD COLUMN chunkheaders TEXT DEFAULT 'None';"
                }));
                list.Add(new SchemaMigration(32, "Add link source kind, external key, content type, size, and crawl plan", new List<string>
                {
                    "ALTER TABLE subjectlinks ADD COLUMN sourcekind TEXT NOT NULL DEFAULT 'Url';",
                    "ALTER TABLE subjectlinks ADD COLUMN externalkey TEXT;",
                    "ALTER TABLE subjectlinks ADD COLUMN contenttype TEXT;",
                    "ALTER TABLE subjectlinks ADD COLUMN sizebytes INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE subjectlinks ADD COLUMN crawlplanid TEXT;",
                    "CREATE INDEX IF NOT EXISTS idx_subjectlinks_tenant_crawlplan ON subjectlinks (tenantid, crawlplanid);",
                    "CREATE UNIQUE INDEX IF NOT EXISTS idx_subjectlinks_tenant_subject_externalkey ON subjectlinks (tenantid, subjectid, externalkey);"
                }));
                list.Add(new SchemaMigration(33, "Add crawl plans, settings, secrets, objects, operations, and operation objects", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS crawlplans (id TEXT NOT NULL PRIMARY KEY, tenantid TEXT NOT NULL, subjectid TEXT NOT NULL, name TEXT NOT NULL, plantype TEXT NOT NULL, enabled INTEGER NOT NULL DEFAULT 1, status TEXT NOT NULL DEFAULT 'Idle', filterminsizebytes INTEGER NOT NULL DEFAULT 0, filtermaxsizebytes INTEGER NOT NULL DEFAULT 0, filtermaxobjects INTEGER NOT NULL DEFAULT 0, scheduletype TEXT NOT NULL DEFAULT 'Manual', scheduleintervalminutes INTEGER NOT NULL DEFAULT 1440, schedulecron TEXT, scheduletimezone TEXT NOT NULL DEFAULT 'UTC', processadditions INTEGER NOT NULL DEFAULT 1, processupdates INTEGER NOT NULL DEFAULT 1, processdeletions INTEGER NOT NULL DEFAULT 0, maxdeletionfraction REAL NOT NULL DEFAULT 0.2, retryfailedobjects INTEGER NOT NULL DEFAULT 1, operationretentiondays INTEGER NOT NULL DEFAULT 30, lastoperationid TEXT, lastrunutc TEXT, lastsuccessutc TEXT, nextrunutc TEXT, claimtoken TEXT, claimexpiresutc TEXT, createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                    "CREATE INDEX IF NOT EXISTS idx_crawlplans_tenant_subject ON crawlplans (tenantid, subjectid);",
                    "CREATE INDEX IF NOT EXISTS idx_crawlplans_nextrun ON crawlplans (nextrunutc);",
                    "CREATE TABLE IF NOT EXISTS crawlplansettings (tenantid TEXT NOT NULL, planid TEXT NOT NULL, name TEXT NOT NULL, ordinal INTEGER NOT NULL DEFAULT 0, settingvalue TEXT);",
                    "CREATE UNIQUE INDEX IF NOT EXISTS idx_crawlplansettings_plan_name_ordinal ON crawlplansettings (tenantid, planid, name, ordinal);",
                    "CREATE TABLE IF NOT EXISTS crawlplansecrets (tenantid TEXT NOT NULL, planid TEXT NOT NULL, name TEXT NOT NULL, ciphertext TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                    "CREATE UNIQUE INDEX IF NOT EXISTS idx_crawlplansecrets_plan_name ON crawlplansecrets (tenantid, planid, name);",
                    "CREATE TABLE IF NOT EXISTS crawlobjects (id TEXT NOT NULL PRIMARY KEY, tenantid TEXT NOT NULL, planid TEXT NOT NULL, externalkey TEXT NOT NULL, linkid TEXT, versiontoken TEXT, sizebytes INTEGER NOT NULL DEFAULT 0, contenttype TEXT, status TEXT NOT NULL DEFAULT 'Active', lasterror TEXT, lastoperationid TEXT, firstseenutc TEXT NOT NULL, lastseenutc TEXT NOT NULL);",
                    "CREATE INDEX IF NOT EXISTS idx_crawlobjects_tenant_plan ON crawlobjects (tenantid, planid);",
                    "CREATE INDEX IF NOT EXISTS idx_crawlobjects_tenant_link ON crawlobjects (tenantid, linkid);",
                    "CREATE TABLE IF NOT EXISTS crawloperations (id TEXT NOT NULL PRIMARY KEY, tenantid TEXT NOT NULL, planid TEXT NOT NULL, subjectid TEXT NOT NULL, triggeredby TEXT NOT NULL DEFAULT 'Manual', status TEXT NOT NULL DEFAULT 'Running', enumerated INTEGER NOT NULL DEFAULT 0, added INTEGER NOT NULL DEFAULT 0, updated INTEGER NOT NULL DEFAULT 0, retried INTEGER NOT NULL DEFAULT 0, unchanged INTEGER NOT NULL DEFAULT 0, deleted INTEGER NOT NULL DEFAULT 0, missing INTEGER NOT NULL DEFAULT 0, skipped INTEGER NOT NULL DEFAULT 0, failed INTEGER NOT NULL DEFAULT 0, bytesenumerated INTEGER NOT NULL DEFAULT 0, helddeletions INTEGER NOT NULL DEFAULT 0, error TEXT, startedutc TEXT NOT NULL, enumeratedutc TEXT, dispatchedutc TEXT, finishedutc TEXT);",
                    "CREATE INDEX IF NOT EXISTS idx_crawloperations_tenant_plan ON crawloperations (tenantid, planid);",
                    "CREATE INDEX IF NOT EXISTS idx_crawloperations_status ON crawloperations (status);",
                    "CREATE TABLE IF NOT EXISTS crawloperationobjects (id TEXT NOT NULL PRIMARY KEY, tenantid TEXT NOT NULL, operationid TEXT NOT NULL, externalkey TEXT NOT NULL, crawlaction TEXT NOT NULL, succeeded INTEGER, linkid TEXT, jobid TEXT, detail TEXT, createdutc TEXT NOT NULL);",
                    "CREATE INDEX IF NOT EXISTS idx_crawloperationobjects_tenant_operation ON crawloperationobjects (tenantid, operationid);",
                    "CREATE INDEX IF NOT EXISTS idx_crawloperationobjects_job ON crawloperationobjects (jobid);"
                }));
                list.Add(new SchemaMigration(34, "Add scheduled link refresh (link interval, next refresh, source ETag and Last-Modified; subject default) and job trigger", new List<string>
                {
                    "ALTER TABLE subjectlinks ADD COLUMN refreshintervalminutes INTEGER;",
                    "ALTER TABLE subjectlinks ADD COLUMN nextrefreshutc TEXT;",
                    "ALTER TABLE subjectlinks ADD COLUMN lastrefreshutc TEXT;",
                    "ALTER TABLE subjectlinks ADD COLUMN refreshfailures INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE subjectlinks ADD COLUMN sourceetag TEXT;",
                    "ALTER TABLE subjectlinks ADD COLUMN sourcelastmodifiedutc TEXT;",
                    "ALTER TABLE subjects ADD COLUMN defaultrefreshintervalminutes INTEGER NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN triggeredby TEXT NOT NULL DEFAULT 'Submit';",
                    "CREATE INDEX IF NOT EXISTS idx_subjectlinks_nextrefresh ON subjectlinks (nextrefreshutc);"
                }));
                list.Add(new SchemaMigration(35, "Add ontology governance: ontologies, versions, types, rules, taxonomy concepts, violations, operations, classification cache, subject pinned version and classification settings, and job counters", SqliteOntologySchema.Migration35()));
                list.Add(new SchemaMigration(36, "Add subject starter questions", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS subjectquestions (id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, subjectid TEXT NOT NULL, question TEXT NOT NULL, kind TEXT NOT NULL, position INTEGER NOT NULL DEFAULT 0, origin TEXT NOT NULL, createdutc TEXT NOT NULL);",
                    "CREATE INDEX IF NOT EXISTS idx_subjectquestions_tenant_subject ON subjectquestions (tenantid, subjectid, position);"
                }));
                list.Add(new SchemaMigration(37, "Add link file name", new List<string>
                {
                    "ALTER TABLE subjectlinks ADD COLUMN filename TEXT;"
                }));
                list.Add(new SchemaMigration(38, "Add graph curation edits and suppressions, the audit hash chain, and job source hashes", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS graphedits (id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, subjectid TEXT NOT NULL, entitykind TEXT NOT NULL, entityid TEXT NOT NULL, operation TEXT NOT NULL, beforejson TEXT, afterjson TEXT, reason TEXT, userid TEXT, revertseditid TEXT, revertedbyeditid TEXT, createdutc TEXT NOT NULL);",
                    "CREATE INDEX IF NOT EXISTS idx_graphedits_tenant_subject ON graphedits (tenantid, subjectid, createdutc);",
                    "CREATE INDEX IF NOT EXISTS idx_graphedits_tenant_entity ON graphedits (tenantid, entityid, createdutc);",
                    "CREATE TABLE IF NOT EXISTS graphsuppressions (id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, subjectid TEXT NOT NULL, entitykind TEXT NOT NULL, nodetype TEXT, canonicalname TEXT, fromnodeid TEXT, tonodeid TEXT, edgetype TEXT, editid TEXT, createdbyuserid TEXT, createdutc TEXT NOT NULL);",
                    "CREATE INDEX IF NOT EXISTS idx_graphsuppressions_tenant_subject ON graphsuppressions (tenantid, subjectid, createdutc);",
                    "ALTER TABLE audit ADD COLUMN sequence INTEGER;",
                    "ALTER TABLE audit ADD COLUMN previoushash TEXT;",
                    "ALTER TABLE audit ADD COLUMN hash TEXT;",
                    "ALTER TABLE audit ADD COLUMN sealedutc TEXT;",
                    "CREATE UNIQUE INDEX IF NOT EXISTS idx_audit_sequence ON audit (sequence);",
                    "CREATE INDEX IF NOT EXISTS idx_audit_unsealed ON audit (sequence, createdutc, id);",
                    "ALTER TABLE ingestionjobs ADD COLUMN sourcesha256 TEXT;"
                }));
                list.Add(new SchemaMigration(39, "Add entity resolution outcomes", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS entityresolutions (id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, subjectid TEXT NOT NULL, jobid TEXT, nodetype TEXT NOT NULL, candidatename TEXT NOT NULL, normalizedname TEXT NOT NULL, creatednodeid TEXT, matchednodeid TEXT, matchednodename TEXT, score REAL NOT NULL DEFAULT 0, method TEXT NOT NULL, decision TEXT NOT NULL, reason TEXT, editid TEXT, decidedbyuserid TEXT, decidedutc TEXT, createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                    "CREATE INDEX IF NOT EXISTS idx_entityresolutions_subject ON entityresolutions (tenantid, subjectid, decision, createdutc);",
                    "CREATE INDEX IF NOT EXISTS idx_entityresolutions_job ON entityresolutions (tenantid, jobid);"
                }));
                list.AddRange(SqliteCrawlerSchema.Migrations());
                return list;
            }
        }

        private static List<string> InitialStatements()
        {
            return new List<string>
            {
                "CREATE TABLE IF NOT EXISTS accounts (" +
                    "id TEXT PRIMARY KEY, name TEXT NOT NULL, active INTEGER NOT NULL DEFAULT 1, " +
                    "isprotected INTEGER NOT NULL DEFAULT 0, createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",

                "CREATE TABLE IF NOT EXISTS tenants (" +
                    "id TEXT PRIMARY KEY, accountid TEXT, parentid TEXT, name TEXT NOT NULL, region TEXT, " +
                    "active INTEGER NOT NULL DEFAULT 1, isprotected INTEGER NOT NULL DEFAULT 0, " +
                    "createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",

                "CREATE TABLE IF NOT EXISTS administrators (" +
                    "id TEXT PRIMARY KEY, accountid TEXT, firstname TEXT, lastname TEXT, email TEXT NOT NULL, " +
                    "passwordsha256 TEXT, telephone TEXT, active INTEGER NOT NULL DEFAULT 1, " +
                    "isprotected INTEGER NOT NULL DEFAULT 0, createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                "CREATE UNIQUE INDEX IF NOT EXISTS idx_administrators_email ON administrators (email);",

                "CREATE TABLE IF NOT EXISTS users (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, firstname TEXT, lastname TEXT, email TEXT NOT NULL, " +
                    "passwordsha256 TEXT, isadmin INTEGER NOT NULL DEFAULT 0, istenantadmin INTEGER NOT NULL DEFAULT 0, " +
                    "active INTEGER NOT NULL DEFAULT 1, isprotected INTEGER NOT NULL DEFAULT 0, " +
                    "createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                "CREATE UNIQUE INDEX IF NOT EXISTS idx_users_tenant_email ON users (tenantid, email);",

                "CREATE TABLE IF NOT EXISTS credentials (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, userid TEXT NOT NULL, name TEXT, accesskey TEXT NOT NULL, " +
                    "secretkeyencrypted TEXT, secretkeylast4 TEXT, authmode TEXT, lastusedutc TEXT, expiresutc TEXT, " +
                    "active INTEGER NOT NULL DEFAULT 1, isprotected INTEGER NOT NULL DEFAULT 0, " +
                    "createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                "CREATE UNIQUE INDEX IF NOT EXISTS idx_credentials_accesskey ON credentials (accesskey);",
                "CREATE INDEX IF NOT EXISTS idx_credentials_tenant_user ON credentials (tenantid, userid);",

                "CREATE TABLE IF NOT EXISTS authsessions (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT, accountid TEXT, administratorid TEXT, userid TEXT, credentialid TEXT, " +
                    "principaltype TEXT, authscheme TEXT, tokenid TEXT, sourceip TEXT, useragent TEXT, expiresutc TEXT NOT NULL, " +
                    "lastusedutc TEXT, revokedutc TEXT, revocationreason TEXT, active INTEGER NOT NULL DEFAULT 1, " +
                    "isprotected INTEGER NOT NULL DEFAULT 0, createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                "CREATE INDEX IF NOT EXISTS idx_authsessions_tenant ON authsessions (tenantid);",

                "CREATE TABLE IF NOT EXISTS userroles (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT, name TEXT NOT NULL, isbuiltin INTEGER NOT NULL DEFAULT 0, " +
                    "active INTEGER NOT NULL DEFAULT 1, isprotected INTEGER NOT NULL DEFAULT 0, " +
                    "createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                "CREATE INDEX IF NOT EXISTS idx_userroles_tenant_name ON userroles (tenantid, name);",

                "CREATE TABLE IF NOT EXISTS permissions (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT, name TEXT, resourcetypes TEXT, operationtypes TEXT, " +
                    "permissiontype TEXT, active INTEGER NOT NULL DEFAULT 1, isprotected INTEGER NOT NULL DEFAULT 0, " +
                    "createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",

                "CREATE TABLE IF NOT EXISTS rolepermissionmaps (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT, roleid TEXT NOT NULL, permissionid TEXT NOT NULL, " +
                    "active INTEGER NOT NULL DEFAULT 1, isprotected INTEGER NOT NULL DEFAULT 0, " +
                    "createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                "CREATE INDEX IF NOT EXISTS idx_rpm_role ON rolepermissionmaps (roleid);",

                "CREATE TABLE IF NOT EXISTS userroleassignments (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, userid TEXT NOT NULL, roleid TEXT, rolename TEXT, " +
                    "resourcescope TEXT, resourceid TEXT, inheritstochildren INTEGER NOT NULL DEFAULT 1, " +
                    "active INTEGER NOT NULL DEFAULT 1, isprotected INTEGER NOT NULL DEFAULT 0, " +
                    "createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                "CREATE INDEX IF NOT EXISTS idx_ura_tenant_user ON userroleassignments (tenantid, userid);",

                "CREATE TABLE IF NOT EXISTS userrolemaps (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, userid TEXT NOT NULL, roleid TEXT NOT NULL, " +
                    "active INTEGER NOT NULL DEFAULT 1, isprotected INTEGER NOT NULL DEFAULT 0, " +
                    "createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                "CREATE INDEX IF NOT EXISTS idx_urm_tenant_user ON userrolemaps (tenantid, userid);",

                "CREATE TABLE IF NOT EXISTS credentialscopeassignments (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, credentialid TEXT NOT NULL, roleid TEXT, rolename TEXT, " +
                    "resourcescope TEXT, resourceid TEXT, permissions TEXT, resourcetypes TEXT, " +
                    "active INTEGER NOT NULL DEFAULT 1, isprotected INTEGER NOT NULL DEFAULT 0, " +
                    "createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                "CREATE INDEX IF NOT EXISTS idx_csa_tenant_cred ON credentialscopeassignments (tenantid, credentialid);",

                "CREATE TABLE IF NOT EXISTS audit (" +
                    "id TEXT PRIMARY KEY, eventtype TEXT, tenantid TEXT, userid TEXT, credentialid TEXT, sessionid TEXT, " +
                    "resourceid TEXT, principaltype TEXT, authscheme TEXT, requestid TEXT, httpmethod TEXT, urlpath TEXT, " +
                    "sourceip TEXT, authenticationresult TEXT, authorizationresult TEXT, requiredresourcetype TEXT, " +
                    "requiredoperation TEXT, denialreason TEXT, bypassreason TEXT, statuscode INTEGER, createdutc TEXT NOT NULL);",
                "CREATE INDEX IF NOT EXISTS idx_audit_tenant_created ON audit (tenantid, createdutc);",

                "CREATE TABLE IF NOT EXISTS requesthistory (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT, userid TEXT, principalname TEXT, method TEXT, path TEXT, url TEXT, " +
                    "statuscode INTEGER, durationms REAL, sourceip TEXT, requestheaders TEXT, requestbody TEXT, " +
                    "requestbodybytes INTEGER, requestbodytruncated INTEGER, responseheaders TEXT, responsebody TEXT, " +
                    "responsebodybytes INTEGER, responsebodytruncated INTEGER, createdutc TEXT NOT NULL, completedutc TEXT);",
                "CREATE INDEX IF NOT EXISTS idx_reqhist_tenant_created ON requesthistory (tenantid, createdutc);",
                "CREATE INDEX IF NOT EXISTS idx_reqhist_created ON requesthistory (createdutc);",

                "CREATE TABLE IF NOT EXISTS subjects (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, displayname TEXT NOT NULL, type TEXT, description TEXT, " +
                    "graphrootnodeid TEXT, active INTEGER NOT NULL DEFAULT 1, isprotected INTEGER NOT NULL DEFAULT 0, " +
                    "createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                "CREATE INDEX IF NOT EXISTS idx_subjects_tenant ON subjects (tenantid);",

                "CREATE TABLE IF NOT EXISTS subjectlinks (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, subjectid TEXT NOT NULL, url TEXT NOT NULL, title TEXT, " +
                    "submittedbyuserid TEXT, status TEXT, lastingestedutc TEXT, lasterror TEXT, " +
                    "active INTEGER NOT NULL DEFAULT 1, isprotected INTEGER NOT NULL DEFAULT 0, " +
                    "createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                "CREATE INDEX IF NOT EXISTS idx_subjectlinks_tenant_subject ON subjectlinks (tenantid, subjectid);",

                "CREATE TABLE IF NOT EXISTS ingestionjobs (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, subjectid TEXT NOT NULL, linkid TEXT NOT NULL, sourceurl TEXT, " +
                    "status TEXT, stage TEXT, attemptcount INTEGER NOT NULL DEFAULT 0, error TEXT, documenttype TEXT, blobkey TEXT, " +
                    "graphnodeids TEXT, verbexdocumentids TEXT, startedutc TEXT, completedutc TEXT, " +
                    "createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                "CREATE INDEX IF NOT EXISTS idx_jobs_tenant_status ON ingestionjobs (tenantid, status);",
                "CREATE INDEX IF NOT EXISTS idx_jobs_status_created ON ingestionjobs (status, createdutc);",

                "CREATE TABLE IF NOT EXISTS ingestionjobevents (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT NOT NULL, jobid TEXT NOT NULL, stage TEXT, status TEXT, message TEXT, " +
                    "durationms REAL, createdutc TEXT NOT NULL);",
                "CREATE INDEX IF NOT EXISTS idx_jobevents_job ON ingestionjobevents (jobid, createdutc);",

                "CREATE TABLE IF NOT EXISTS modelrunners (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT, name TEXT NOT NULL, provider TEXT, baseurl TEXT, apitype TEXT, " +
                    "authmaterialencrypted TEXT, capabilities TEXT, runnerusage TEXT, defaultmodel TEXT, defaultembeddingmodel TEXT, " +
                    "active INTEGER NOT NULL DEFAULT 1, isprotected INTEGER NOT NULL DEFAULT 0, " +
                    "createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                "CREATE INDEX IF NOT EXISTS idx_modelrunners_tenant_name ON modelrunners (tenantid, name);",

                "CREATE TABLE IF NOT EXISTS prompts (" +
                    "id TEXT PRIMARY KEY, tenantid TEXT, promptkey TEXT NOT NULL, name TEXT, content TEXT, version INTEGER NOT NULL DEFAULT 1, " +
                    "active INTEGER NOT NULL DEFAULT 1, isprotected INTEGER NOT NULL DEFAULT 0, " +
                    "createdutc TEXT NOT NULL, lastupdateutc TEXT NOT NULL);",
                "CREATE INDEX IF NOT EXISTS idx_prompts_tenant_key ON prompts (tenantid, promptkey);"
            };
        }
    }
}
