namespace Pneuma.Core.Database.Mysql.Queries
{
    using System.Collections.Generic;
    using Pneuma.Core.Database;

    /// <summary>
    /// MySQL schema definition, expressed as ordered, idempotent migrations.
    /// </summary>
    internal static class MysqlSchema
    {
        /// <summary>Bootstrap statement for the leases table, run before migrations so they can be applied under a lease.</summary>
        internal const string LeasesTable = "CREATE TABLE IF NOT EXISTS leases (name VARCHAR(128) PRIMARY KEY, holder VARCHAR(256) NOT NULL, expiresutc VARCHAR(32) NOT NULL, updatedutc VARCHAR(32) NOT NULL) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;";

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
                    "ALTER TABLE ingestionjobevents ADD COLUMN queuedurationms DOUBLE;"
                }));
                list.Add(new SchemaMigration(6, "Add subject slug, prompts, thinking, retention, deletion status", new List<string>
                {
                    "ALTER TABLE subjects ADD COLUMN urlslug VARCHAR(255);",
                    "ALTER TABLE subjects ADD COLUMN thinkingenabled TINYINT NOT NULL DEFAULT 0;",
                    "ALTER TABLE subjects ADD COLUMN systemprompt TEXT;",
                    "ALTER TABLE subjects ADD COLUMN ontologyclassifyprompt TEXT;",
                    "ALTER TABLE subjects ADD COLUMN ontologydefinitionprompt TEXT;",
                    "ALTER TABLE subjects ADD COLUMN historyretentiondays INT NOT NULL DEFAULT 90;",
                    "ALTER TABLE subjects ADD COLUMN deletionstatus VARCHAR(32) NOT NULL DEFAULT 'None';",
                    "CREATE INDEX idx_subjects_slug ON subjects (tenantid, urlslug);"
                }));
                list.Add(new SchemaMigration(7, "Add chat history and feedback tables", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS chatturns (" +
                        "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, subjectid VARCHAR(64), userid VARCHAR(64), " +
                        "question TEXT, answer TEXT, thinking TEXT, model VARCHAR(512), " +
                        "prompttokens INT NOT NULL DEFAULT 0, completiontokens INT NOT NULL DEFAULT 0, totaltokens INT NOT NULL DEFAULT 0, " +
                        "timetofirsttokenms DOUBLE, generationms DOUBLE, thinkingms DOUBLE, " +
                        "contextsize INT NOT NULL DEFAULT 0, citationsjson TEXT, createdutc VARCHAR(32) NOT NULL, " +
                        "KEY idx_chatturns_tenant_subject (tenantid, subjectid, createdutc)" +
                        ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",
                    "CREATE TABLE IF NOT EXISTS chatfeedback (" +
                        "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, turnid VARCHAR(64) NOT NULL, subjectid VARCHAR(64), userid VARCHAR(64), " +
                        "rating VARCHAR(16), comment TEXT, createdutc VARCHAR(32) NOT NULL, " +
                        "KEY idx_chatfeedback_tenant_subject (tenantid, subjectid, createdutc), KEY idx_chatfeedback_turn (turnid)" +
                        ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;"
                }));
                list.Add(new SchemaMigration(8, "Add subject id to ingestion job events", new List<string>
                {
                    "ALTER TABLE ingestionjobevents ADD COLUMN subjectid VARCHAR(64);",
                    "UPDATE ingestionjobevents e JOIN ingestionjobs j ON j.id = e.jobid SET e.subjectid = j.subjectid;",
                    "CREATE INDEX idx_jobevents_tenant_subject ON ingestionjobevents (tenantid, subjectid, createdutc);"
                }));
                list.Add(new SchemaMigration(9, "Add subject ask-page tagline", new List<string>
                {
                    "ALTER TABLE subjects ADD COLUMN tagline TEXT;",
                    "UPDATE subjects SET tagline = 'Get an answer grounded in the archive, with the sources that support it.' WHERE tagline IS NULL;"
                }));
                list.Add(new SchemaMigration(10, "Add subject models, collection, and rerank/rewrite prompts", new List<string>
                {
                    "ALTER TABLE subjects ADD COLUMN embeddingmodel VARCHAR(64);",
                    "ALTER TABLE subjects ADD COLUMN inferencemodel VARCHAR(64);",
                    "ALTER TABLE subjects ADD COLUMN rerankingmodel VARCHAR(64);",
                    "ALTER TABLE subjects ADD COLUMN promptrewritemodel VARCHAR(64);",
                    "ALTER TABLE subjects ADD COLUMN collection VARCHAR(64);",
                    "ALTER TABLE subjects ADD COLUMN rerankingprompt TEXT;",
                    "ALTER TABLE subjects ADD COLUMN promptrewriteprompt TEXT;",
                    "UPDATE subjects SET rerankingprompt = 'Rank the candidate passages by how well they help answer the question. Consider only relevance, not length or writing style.' WHERE rerankingprompt IS NULL;",
                    "UPDATE subjects SET promptrewriteprompt = 'Rewrite the question into a single, self-contained search query for this subject''s archive: resolve references, expand abbreviations, and keep it concise.' WHERE promptrewriteprompt IS NULL;"
                }));
                list.Add(new SchemaMigration(11, "Add chat-turn performance telemetry", new List<string>
                {
                    "ALTER TABLE chatturns ADD COLUMN performancejson TEXT;",
                    "ALTER TABLE chatturns ADD COLUMN performanceschemaversion INT NOT NULL DEFAULT 0;",
                    "CREATE TABLE IF NOT EXISTS chatturnperfevents (" +
                        "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, turnid VARCHAR(64) NOT NULL, subjectid VARCHAR(64), " +
                        "stage VARCHAR(128), kind VARCHAR(64), provider VARCHAR(128), model VARCHAR(512), " +
                        "durationms DOUBLE, timetofirsttokenms DOUBLE, " +
                        "prompttokens INT NOT NULL DEFAULT 0, completiontokens INT NOT NULL DEFAULT 0, " +
                        "success TINYINT NOT NULL DEFAULT 1, createdutc VARCHAR(32) NOT NULL, " +
                        "KEY idx_perfevents_tenant_subject (tenantid, subjectid, createdutc), " +
                        "KEY idx_perfevents_turn (turnid));"
                }));
                list.Add(new SchemaMigration(12, "Add subject and chat-turn retrieval facet filters", new List<string>
                {
                    "ALTER TABLE subjects ADD COLUMN retrievalfilterjson TEXT;",
                    "ALTER TABLE chatturns ADD COLUMN retrievalfilterjson TEXT;"
                }));
                list.Add(new SchemaMigration(13, "Add conversation threads and tool-call trace", new List<string>
                {
                    "ALTER TABLE chatturns ADD COLUMN threadid VARCHAR(64);",
                    "CREATE TABLE IF NOT EXISTS chatthreads (" +
                        "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, subjectid VARCHAR(64), userid VARCHAR(64), " +
                        "title VARCHAR(512), createdutc VARCHAR(32) NOT NULL, lastactivityutc VARCHAR(32) NOT NULL, " +
                        "KEY idx_chatthreads_tenant_subject (tenantid, subjectid, lastactivityutc));",
                    "CREATE TABLE IF NOT EXISTS chattoolcalls (" +
                        "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, turnid VARCHAR(64) NOT NULL, subjectid VARCHAR(64), " +
                        "toolname VARCHAR(128), argumentsjson TEXT, outputjson TEXT, success TINYINT NOT NULL DEFAULT 1, " +
                        "durationms DOUBLE, sequence INT NOT NULL DEFAULT 0, createdutc VARCHAR(32) NOT NULL, " +
                        "KEY idx_chattoolcalls_turn (turnid), KEY idx_chattoolcalls_tenant_subject (tenantid, subjectid, createdutc));"
                }));
                list.Add(new SchemaMigration(14, "Add RAG evaluation facts, runs, and results", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS evalfacts (id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, subjectid VARCHAR(64) NOT NULL, question TEXT, expectedanswer TEXT, category VARCHAR(128), createdutc VARCHAR(32) NOT NULL, KEY idx_evalfacts_tenant_subject (tenantid, subjectid, createdutc));",
                    "CREATE TABLE IF NOT EXISTS evalruns (id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, subjectid VARCHAR(64) NOT NULL, status VARCHAR(32), category VARCHAR(128), totalfacts INT NOT NULL DEFAULT 0, passcount INT NOT NULL DEFAULT 0, partialcount INT NOT NULL DEFAULT 0, failcount INT NOT NULL DEFAULT 0, judgemodel VARCHAR(512), error TEXT, createdutc VARCHAR(32) NOT NULL, finishedutc VARCHAR(32), KEY idx_evalruns_tenant_subject (tenantid, subjectid, createdutc));",
                    "CREATE TABLE IF NOT EXISTS evalresults (id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, runid VARCHAR(64) NOT NULL, factid VARCHAR(64), question TEXT, expectedanswer TEXT, producedanswer TEXT, verdict VARCHAR(32), score DOUBLE, reason TEXT, failuremode VARCHAR(128), category VARCHAR(128), createdutc VARCHAR(32) NOT NULL, KEY idx_evalresults_run (runid));"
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
                    "ALTER TABLE subjects ADD COLUMN publishedforchat INT NOT NULL DEFAULT 1;",
                    "ALTER TABLE subjectlinks ADD COLUMN contenthash TEXT;"
                }));
                list.Add(new SchemaMigration(17, "Add subject chunking configuration", new List<string>
                {
                    "ALTER TABLE subjects ADD COLUMN chunkstrategy TEXT;",
                    "ALTER TABLE subjects ADD COLUMN chunkmaxtokens INT NOT NULL DEFAULT 256;",
                    "ALTER TABLE subjects ADD COLUMN chunkoverlaptokens INT NOT NULL DEFAULT 32;"
                }));
                list.Add(new SchemaMigration(18, "Add subject reranker type", new List<string>
                {
                    "ALTER TABLE subjects ADD COLUMN rerankertype VARCHAR(64) NOT NULL DEFAULT 'LlmListwise';"
                }));
                list.Add(new SchemaMigration(19, "Add model runner provider-specific fields", new List<string>
                {
                    "ALTER TABLE modelrunners ADD COLUMN deployment TEXT;",
                    "ALTER TABLE modelrunners ADD COLUMN apiversion TEXT;",
                    "ALTER TABLE modelrunners ADD COLUMN region TEXT;",
                    "ALTER TABLE modelrunners ADD COLUMN project TEXT;",
                    "ALTER TABLE modelrunners ADD COLUMN accesskeyid TEXT;",
                    "ALTER TABLE modelrunners ADD COLUMN sessiontokenencrypted TEXT;",
                    "ALTER TABLE modelrunners ADD COLUMN contextsize INT NOT NULL DEFAULT 0;"
                }));
                list.Add(new SchemaMigration(20, "Add per-subject prompt overrides", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS subjectprompts (" +
                        "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, subjectid VARCHAR(64) NOT NULL, promptkey VARCHAR(128) NOT NULL, " +
                        "content TEXT, mergemode VARCHAR(16) NOT NULL DEFAULT 'Append', createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, " +
                        "UNIQUE KEY idx_subjectprompts_key (tenantid, subjectid, promptkey)" +
                        ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;"
                }));
                list.Add(new SchemaMigration(21, "Add link background-deletion status", new List<string>
                {
                    "ALTER TABLE subjectlinks ADD COLUMN deletionstatus VARCHAR(32) NOT NULL DEFAULT 'None';"
                }));
                list.Add(new SchemaMigration(22, "Add model runner health-check and concurrency config", new List<string>
                {
                    "ALTER TABLE modelrunners ADD COLUMN maxconcurrentrequests INT NOT NULL DEFAULT 2;",
                    "ALTER TABLE modelrunners ADD COLUMN maxqueuedepth INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE modelrunners ADD COLUMN maximumtimeoutms INT NOT NULL DEFAULT 60000;",
                    "ALTER TABLE modelrunners ADD COLUMN healthcheckenabled TINYINT NOT NULL DEFAULT 0;",
                    "ALTER TABLE modelrunners ADD COLUMN healthcheckurl TEXT;",
                    "ALTER TABLE modelrunners ADD COLUMN healthcheckmethod VARCHAR(16);",
                    "ALTER TABLE modelrunners ADD COLUMN healthcheckintervalms INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE modelrunners ADD COLUMN healthchecktimeoutms INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE modelrunners ADD COLUMN healthcheckexpectedstatuscode INT NOT NULL DEFAULT 200;",
                    "ALTER TABLE modelrunners ADD COLUMN healthythreshold INT NOT NULL DEFAULT 2;",
                    "ALTER TABLE modelrunners ADD COLUMN unhealthythreshold INT NOT NULL DEFAULT 2;",
                    "ALTER TABLE modelrunners ADD COLUMN healthcheckuseauth TINYINT NOT NULL DEFAULT 0;"
                }));
                list.Add(new SchemaMigration(23, "Add tenant deletion status", new List<string>
                {
                    "ALTER TABLE tenants ADD COLUMN deletionstatus VARCHAR(32) NOT NULL DEFAULT 'None';"
                }));
                list.Add(new SchemaMigration(24, "Enable health checks on existing model runners", new List<string>
                {
                    "UPDATE modelrunners SET healthcheckenabled = 1;"
                }));
                list.Add(new SchemaMigration(25, "Add ingestion job background-deletion status", new List<string>
                {
                    "ALTER TABLE ingestionjobs ADD COLUMN deletionstatus VARCHAR(32) NOT NULL DEFAULT 'None';"
                }));
                list.Add(new SchemaMigration(26, "Add ingestion tuning singleton and subject concurrency overrides", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS ingestiontuning (" +
                        "id VARCHAR(64) PRIMARY KEY, contentretrieval INT NOT NULL, typedetection INT NOT NULL, cellextraction INT NOT NULL, " +
                        "classification INT NOT NULL, graphmerge INT NOT NULL, summarization INT NOT NULL, chunking INT NOT NULL, " +
                        "embedding INT NOT NULL, indexing INT NOT NULL, maxconcurrenttasks INT NOT NULL, summarizationconcurrency INT NOT NULL, " +
                        "summarizationmincelllength INT NOT NULL, stagetimeoutseconds INT NOT NULL, createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL" +
                        ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",
                    "ALTER TABLE subjects ADD COLUMN concurrencyoverridesjson TEXT;"
                }));
                list.Add(new SchemaMigration(27, "Add classification batching tuning", new List<string>
                {
                    "ALTER TABLE ingestiontuning ADD COLUMN classificationbatchsize INT NOT NULL DEFAULT 25;",
                    "ALTER TABLE ingestiontuning ADD COLUMN classificationbatchoverlap INT NOT NULL DEFAULT 3;",
                    "ALTER TABLE ingestiontuning ADD COLUMN classificationbatchconcurrency INT NOT NULL DEFAULT 4;"
                }));
                list.Add(new SchemaMigration(28, "Add ingestion failure categories, warnings, completeness counters, and job attempts", new List<string>
                {
                    "ALTER TABLE ingestionjobs ADD COLUMN failurecategory VARCHAR(256);",
                    "ALTER TABLE ingestionjobs ADD COLUMN warningsjson TEXT;",
                    "ALTER TABLE ingestionjobs ADD COLUMN cellsextracted INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN classificationbatches INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN classificationbatchesfailed INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN cellnodescreated INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN cellnodesfailed INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN summariesattempted INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN summariesfailed INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN chunksproduced INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN chunksembedded INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN chunksindexed INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE subjectlinks ADD COLUMN failurecategory VARCHAR(256);",
                    "ALTER TABLE subjectlinks ADD COLUMN warningcount INT NOT NULL DEFAULT 0;",
                    "CREATE TABLE IF NOT EXISTS ingestionjobattempts (id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, jobid VARCHAR(64) NOT NULL, attemptnumber INT NOT NULL DEFAULT 1, succeeded INT NOT NULL DEFAULT 0, stage VARCHAR(256), failurecategory VARCHAR(256), message TEXT, startedutc VARCHAR(32) NOT NULL, endedutc VARCHAR(32) NOT NULL, createdutc VARCHAR(32) NOT NULL, KEY idx_ingestionjobattempts_tenant_job (tenantid, jobid, attemptnumber));"
                }));
                list.Add(new SchemaMigration(29, "Add model runner maximum retries", new List<string>
                {
                    "ALTER TABLE modelrunners ADD COLUMN maxretries INT NOT NULL DEFAULT 5;"
                }));
                list.Add(new SchemaMigration(30, "Add link current job id", new List<string>
                {
                    "ALTER TABLE subjectlinks ADD COLUMN currentjobid VARCHAR(64);"
                }));
                list.Add(new SchemaMigration(31, "Add model runner maximum input tokens and subject chunk headers", new List<string>
                {
                    "ALTER TABLE modelrunners ADD COLUMN maxinputtokens INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE subjects ADD COLUMN chunkheaders VARCHAR(256) DEFAULT 'None';"
                }));
                list.Add(new SchemaMigration(32, "Add link source kind, external key, content type, size, and crawl plan", new List<string>
                {
                    "ALTER TABLE subjectlinks ADD COLUMN sourcekind VARCHAR(256) NOT NULL DEFAULT 'Url';",
                    "ALTER TABLE subjectlinks ADD COLUMN externalkey VARCHAR(256);",
                    "ALTER TABLE subjectlinks ADD COLUMN contenttype VARCHAR(256);",
                    "ALTER TABLE subjectlinks ADD COLUMN sizebytes BIGINT NOT NULL DEFAULT 0;",
                    "ALTER TABLE subjectlinks ADD COLUMN crawlplanid VARCHAR(64);",
                    "CREATE INDEX idx_subjectlinks_tenant_crawlplan ON subjectlinks (tenantid, crawlplanid);",
                    "CREATE UNIQUE INDEX idx_subjectlinks_tenant_subject_externalkey ON subjectlinks (tenantid, subjectid, externalkey);"
                }));
                list.Add(new SchemaMigration(33, "Add crawl plans, settings, secrets, objects, operations, and operation objects", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS crawlplans (id VARCHAR(64) NOT NULL PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, subjectid VARCHAR(64) NOT NULL, name VARCHAR(256) NOT NULL, plantype VARCHAR(256) NOT NULL, enabled INT NOT NULL DEFAULT 1, status VARCHAR(256) NOT NULL DEFAULT 'Idle', filterminsizebytes BIGINT NOT NULL DEFAULT 0, filtermaxsizebytes BIGINT NOT NULL DEFAULT 0, filtermaxobjects INT NOT NULL DEFAULT 0, scheduletype VARCHAR(256) NOT NULL DEFAULT 'Manual', scheduleintervalminutes INT NOT NULL DEFAULT 1440, schedulecron VARCHAR(256), scheduletimezone VARCHAR(256) NOT NULL DEFAULT 'UTC', processadditions INT NOT NULL DEFAULT 1, processupdates INT NOT NULL DEFAULT 1, processdeletions INT NOT NULL DEFAULT 0, maxdeletionfraction DOUBLE NOT NULL DEFAULT 0.2, retryfailedobjects INT NOT NULL DEFAULT 1, operationretentiondays INT NOT NULL DEFAULT 30, lastoperationid VARCHAR(64), lastrunutc VARCHAR(32), lastsuccessutc VARCHAR(32), nextrunutc VARCHAR(32), claimtoken VARCHAR(64), claimexpiresutc VARCHAR(32), createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, KEY idx_crawlplans_tenant_subject (tenantid, subjectid), KEY idx_crawlplans_nextrun (nextrunutc));",
                    "CREATE TABLE IF NOT EXISTS crawlplansettings (tenantid VARCHAR(64) NOT NULL, planid VARCHAR(64) NOT NULL, name VARCHAR(256) NOT NULL, ordinal INT NOT NULL DEFAULT 0, settingvalue TEXT, UNIQUE KEY idx_crawlplansettings_plan_name_ordinal (tenantid, planid, name, ordinal));",
                    "CREATE TABLE IF NOT EXISTS crawlplansecrets (tenantid VARCHAR(64) NOT NULL, planid VARCHAR(64) NOT NULL, name VARCHAR(256) NOT NULL, ciphertext TEXT NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, UNIQUE KEY idx_crawlplansecrets_plan_name (tenantid, planid, name));",
                    "CREATE TABLE IF NOT EXISTS crawlobjects (id VARCHAR(64) NOT NULL PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, planid VARCHAR(64) NOT NULL, externalkey TEXT NOT NULL, linkid VARCHAR(64), versiontoken TEXT, sizebytes BIGINT NOT NULL DEFAULT 0, contenttype VARCHAR(256), status VARCHAR(256) NOT NULL DEFAULT 'Active', lasterror TEXT, lastoperationid VARCHAR(64), firstseenutc VARCHAR(32) NOT NULL, lastseenutc VARCHAR(32) NOT NULL, KEY idx_crawlobjects_tenant_plan (tenantid, planid), KEY idx_crawlobjects_tenant_link (tenantid, linkid));",
                    "CREATE TABLE IF NOT EXISTS crawloperations (id VARCHAR(64) NOT NULL PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, planid VARCHAR(64) NOT NULL, subjectid VARCHAR(64) NOT NULL, triggeredby VARCHAR(256) NOT NULL DEFAULT 'Manual', status VARCHAR(256) NOT NULL DEFAULT 'Running', enumerated INT NOT NULL DEFAULT 0, added INT NOT NULL DEFAULT 0, updated INT NOT NULL DEFAULT 0, retried INT NOT NULL DEFAULT 0, unchanged INT NOT NULL DEFAULT 0, deleted INT NOT NULL DEFAULT 0, missing INT NOT NULL DEFAULT 0, skipped INT NOT NULL DEFAULT 0, failed INT NOT NULL DEFAULT 0, bytesenumerated BIGINT NOT NULL DEFAULT 0, helddeletions INT NOT NULL DEFAULT 0, error TEXT, startedutc VARCHAR(32) NOT NULL, enumeratedutc VARCHAR(32), dispatchedutc VARCHAR(32), finishedutc VARCHAR(32), KEY idx_crawloperations_tenant_plan (tenantid, planid), KEY idx_crawloperations_status (status));",
                    "CREATE TABLE IF NOT EXISTS crawloperationobjects (id VARCHAR(64) NOT NULL PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, operationid VARCHAR(64) NOT NULL, externalkey TEXT NOT NULL, crawlaction VARCHAR(256) NOT NULL, succeeded INT, linkid VARCHAR(64), jobid VARCHAR(64), detail TEXT, createdutc VARCHAR(32) NOT NULL, KEY idx_crawloperationobjects_tenant_operation (tenantid, operationid), KEY idx_crawloperationobjects_job (jobid));"
                }));
                list.Add(new SchemaMigration(34, "Add scheduled link refresh (link interval, next refresh, source ETag and Last-Modified; subject default) and job trigger", new List<string>
                {
                    "ALTER TABLE subjectlinks ADD COLUMN refreshintervalminutes INT;",
                    "ALTER TABLE subjectlinks ADD COLUMN nextrefreshutc VARCHAR(32);",
                    "ALTER TABLE subjectlinks ADD COLUMN lastrefreshutc VARCHAR(32);",
                    "ALTER TABLE subjectlinks ADD COLUMN refreshfailures INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE subjectlinks ADD COLUMN sourceetag VARCHAR(256);",
                    "ALTER TABLE subjectlinks ADD COLUMN sourcelastmodifiedutc VARCHAR(32);",
                    "ALTER TABLE subjects ADD COLUMN defaultrefreshintervalminutes INT NOT NULL DEFAULT 0;",
                    "ALTER TABLE ingestionjobs ADD COLUMN triggeredby VARCHAR(256) NOT NULL DEFAULT 'Submit';",
                    "CREATE INDEX idx_subjectlinks_nextrefresh ON subjectlinks (nextrefreshutc);"
                }));
                list.Add(new SchemaMigration(35, "Add ontology governance: ontologies, versions, types, rules, taxonomy concepts, violations, operations, classification cache, subject pinned version and classification settings, and job counters", MysqlOntologySchema.Migration35()));
                list.Add(new SchemaMigration(36, "Add subject starter questions", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS subjectquestions (id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, subjectid VARCHAR(64) NOT NULL, question TEXT NOT NULL, kind VARCHAR(32) NOT NULL, position INT NOT NULL DEFAULT 0, origin VARCHAR(16) NOT NULL, createdutc VARCHAR(32) NOT NULL, KEY idx_subjectquestions_tenant_subject (tenantid, subjectid, position));"
                }));
                list.Add(new SchemaMigration(37, "Add link file name", new List<string>
                {
                    "ALTER TABLE subjectlinks ADD COLUMN filename VARCHAR(256);"
                }));
                list.Add(new SchemaMigration(38, "Add graph curation edits and suppressions, the audit hash chain, and job source hashes", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS graphedits (id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, subjectid VARCHAR(64) NOT NULL, entitykind VARCHAR(16) NOT NULL, entityid VARCHAR(128) NOT NULL, operation VARCHAR(16) NOT NULL, beforejson LONGTEXT, afterjson LONGTEXT, reason TEXT, userid VARCHAR(64), revertseditid VARCHAR(64), revertedbyeditid VARCHAR(64), createdutc VARCHAR(32) NOT NULL, KEY idx_graphedits_tenant_subject (tenantid, subjectid, createdutc), KEY idx_graphedits_tenant_entity (tenantid, entityid, createdutc));",
                    "CREATE TABLE IF NOT EXISTS graphsuppressions (id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, subjectid VARCHAR(64) NOT NULL, entitykind VARCHAR(16) NOT NULL, nodetype VARCHAR(256), canonicalname VARCHAR(512), fromnodeid VARCHAR(128), tonodeid VARCHAR(128), edgetype VARCHAR(256), editid VARCHAR(64), createdbyuserid VARCHAR(64), createdutc VARCHAR(32) NOT NULL, KEY idx_graphsuppressions_tenant_subject (tenantid, subjectid, createdutc));",
                    "ALTER TABLE audit ADD COLUMN sequence BIGINT NULL, ADD COLUMN previoushash VARCHAR(64) NULL, ADD COLUMN hash VARCHAR(64) NULL, ADD COLUMN sealedutc VARCHAR(32) NULL, ADD UNIQUE KEY idx_audit_sequence (sequence), ADD KEY idx_audit_unsealed (sequence, createdutc, id);",
                    "ALTER TABLE ingestionjobs ADD COLUMN sourcesha256 VARCHAR(64) NULL;"
                }));
                list.Add(new SchemaMigration(39, "Add entity resolution outcomes", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS entityresolutions (id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, subjectid VARCHAR(64) NOT NULL, jobid VARCHAR(64), nodetype VARCHAR(256) NOT NULL, candidatename VARCHAR(512) NOT NULL, normalizedname VARCHAR(512) NOT NULL, creatednodeid VARCHAR(128), matchednodeid VARCHAR(128), matchednodename VARCHAR(512), score DOUBLE NOT NULL DEFAULT 0, method VARCHAR(16) NOT NULL, decision VARCHAR(16) NOT NULL, reason TEXT, editid VARCHAR(64), decidedbyuserid VARCHAR(64), decidedutc VARCHAR(32), createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, KEY idx_entityresolutions_subject (tenantid, subjectid, decision, createdutc), KEY idx_entityresolutions_job (tenantid, jobid));"
                }));
                list.AddRange(MysqlCrawlerSchema.Migrations());
                return list;
            }
        }

        private static List<string> InitialStatements()
        {
            return new List<string>
            {
                "CREATE TABLE IF NOT EXISTS accounts (" +
                    "id VARCHAR(64) PRIMARY KEY, name VARCHAR(512) NOT NULL, active TINYINT NOT NULL DEFAULT 1, " +
                    "isprotected TINYINT NOT NULL DEFAULT 0, createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS tenants (" +
                    "id VARCHAR(64) PRIMARY KEY, accountid VARCHAR(64), parentid VARCHAR(64), name VARCHAR(512) NOT NULL, region VARCHAR(64), " +
                    "active TINYINT NOT NULL DEFAULT 1, isprotected TINYINT NOT NULL DEFAULT 0, " +
                    "createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS administrators (" +
                    "id VARCHAR(64) PRIMARY KEY, accountid VARCHAR(64), firstname VARCHAR(512), lastname VARCHAR(512), email VARCHAR(320) NOT NULL, " +
                    "passwordsha256 VARCHAR(64), telephone VARCHAR(64), active TINYINT NOT NULL DEFAULT 1, " +
                    "isprotected TINYINT NOT NULL DEFAULT 0, createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, " +
                    "UNIQUE KEY idx_administrators_email (email)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS users (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, firstname VARCHAR(512), lastname VARCHAR(512), email VARCHAR(320) NOT NULL, " +
                    "passwordsha256 VARCHAR(64), isadmin TINYINT NOT NULL DEFAULT 0, istenantadmin TINYINT NOT NULL DEFAULT 0, " +
                    "active TINYINT NOT NULL DEFAULT 1, isprotected TINYINT NOT NULL DEFAULT 0, " +
                    "createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, " +
                    "UNIQUE KEY idx_users_tenant_email (tenantid, email)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS credentials (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, userid VARCHAR(64) NOT NULL, name VARCHAR(512), accesskey VARCHAR(512) NOT NULL, " +
                    "secretkeyencrypted TEXT, secretkeylast4 VARCHAR(64), authmode VARCHAR(64), lastusedutc VARCHAR(32), expiresutc VARCHAR(32), " +
                    "active TINYINT NOT NULL DEFAULT 1, isprotected TINYINT NOT NULL DEFAULT 0, " +
                    "createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, " +
                    "UNIQUE KEY idx_credentials_accesskey (accesskey), " +
                    "KEY idx_credentials_tenant_user (tenantid, userid)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS authsessions (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64), accountid VARCHAR(64), administratorid VARCHAR(64), userid VARCHAR(64), credentialid VARCHAR(64), " +
                    "principaltype VARCHAR(64), authscheme VARCHAR(64), tokenid VARCHAR(512), sourceip VARCHAR(64), useragent VARCHAR(512), expiresutc VARCHAR(32) NOT NULL, " +
                    "lastusedutc VARCHAR(32), revokedutc VARCHAR(32), revocationreason TEXT, active TINYINT NOT NULL DEFAULT 1, " +
                    "isprotected TINYINT NOT NULL DEFAULT 0, createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, " +
                    "KEY idx_authsessions_tenant (tenantid)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS userroles (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64), name VARCHAR(512) NOT NULL, isbuiltin TINYINT NOT NULL DEFAULT 0, " +
                    "active TINYINT NOT NULL DEFAULT 1, isprotected TINYINT NOT NULL DEFAULT 0, " +
                    "createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, " +
                    "KEY idx_userroles_tenant_name (tenantid, name)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS permissions (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64), name VARCHAR(512), resourcetypes TEXT, operationtypes TEXT, " +
                    "permissiontype VARCHAR(64), active TINYINT NOT NULL DEFAULT 1, isprotected TINYINT NOT NULL DEFAULT 0, " +
                    "createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS rolepermissionmaps (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64), roleid VARCHAR(64) NOT NULL, permissionid VARCHAR(64) NOT NULL, " +
                    "active TINYINT NOT NULL DEFAULT 1, isprotected TINYINT NOT NULL DEFAULT 0, " +
                    "createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, " +
                    "KEY idx_rpm_role (roleid)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS userroleassignments (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, userid VARCHAR(64) NOT NULL, roleid VARCHAR(64), rolename VARCHAR(512), " +
                    "resourcescope VARCHAR(64), resourceid VARCHAR(64), inheritstochildren TINYINT NOT NULL DEFAULT 1, " +
                    "active TINYINT NOT NULL DEFAULT 1, isprotected TINYINT NOT NULL DEFAULT 0, " +
                    "createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, " +
                    "KEY idx_ura_tenant_user (tenantid, userid)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS userrolemaps (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, userid VARCHAR(64) NOT NULL, roleid VARCHAR(64) NOT NULL, " +
                    "active TINYINT NOT NULL DEFAULT 1, isprotected TINYINT NOT NULL DEFAULT 0, " +
                    "createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, " +
                    "KEY idx_urm_tenant_user (tenantid, userid)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS credentialscopeassignments (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, credentialid VARCHAR(64) NOT NULL, roleid VARCHAR(64), rolename VARCHAR(512), " +
                    "resourcescope VARCHAR(64), resourceid VARCHAR(64), permissions TEXT, resourcetypes TEXT, " +
                    "active TINYINT NOT NULL DEFAULT 1, isprotected TINYINT NOT NULL DEFAULT 0, " +
                    "createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, " +
                    "KEY idx_csa_tenant_cred (tenantid, credentialid)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS audit (" +
                    "id VARCHAR(64) PRIMARY KEY, eventtype VARCHAR(64), tenantid VARCHAR(64), userid VARCHAR(64), credentialid VARCHAR(64), sessionid VARCHAR(64), " +
                    "resourceid VARCHAR(64), principaltype VARCHAR(64), authscheme VARCHAR(64), requestid VARCHAR(64), httpmethod VARCHAR(64), urlpath VARCHAR(512), " +
                    "sourceip VARCHAR(64), authenticationresult VARCHAR(64), authorizationresult VARCHAR(64), requiredresourcetype VARCHAR(64), " +
                    "requiredoperation VARCHAR(64), denialreason TEXT, bypassreason TEXT, statuscode INT, createdutc VARCHAR(32) NOT NULL, " +
                    "KEY idx_audit_tenant_created (tenantid, createdutc)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS requesthistory (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64), userid VARCHAR(64), principalname VARCHAR(512), method VARCHAR(64), path VARCHAR(512), url VARCHAR(512), " +
                    "statuscode INT, durationms DOUBLE, sourceip VARCHAR(64), requestheaders TEXT, requestbody TEXT, " +
                    "requestbodybytes BIGINT, requestbodytruncated TINYINT, responseheaders TEXT, responsebody TEXT, " +
                    "responsebodybytes BIGINT, responsebodytruncated TINYINT, createdutc VARCHAR(32) NOT NULL, completedutc VARCHAR(32), " +
                    "KEY idx_reqhist_tenant_created (tenantid, createdutc), " +
                    "KEY idx_reqhist_created (createdutc)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS subjects (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, displayname VARCHAR(512) NOT NULL, type VARCHAR(64), description TEXT, " +
                    "graphrootnodeid VARCHAR(64), active TINYINT NOT NULL DEFAULT 1, isprotected TINYINT NOT NULL DEFAULT 0, " +
                    "createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, " +
                    "KEY idx_subjects_tenant (tenantid)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS subjectlinks (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, subjectid VARCHAR(64) NOT NULL, url VARCHAR(512) NOT NULL, title VARCHAR(512), " +
                    "submittedbyuserid VARCHAR(64), status VARCHAR(64), lastingestedutc VARCHAR(32), lasterror TEXT, " +
                    "active TINYINT NOT NULL DEFAULT 1, isprotected TINYINT NOT NULL DEFAULT 0, " +
                    "createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, " +
                    "KEY idx_subjectlinks_tenant_subject (tenantid, subjectid)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS ingestionjobs (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, subjectid VARCHAR(64) NOT NULL, linkid VARCHAR(64) NOT NULL, sourceurl VARCHAR(512), " +
                    "status VARCHAR(64), stage VARCHAR(64), attemptcount INT NOT NULL DEFAULT 0, error TEXT, documenttype VARCHAR(64), blobkey VARCHAR(512), " +
                    "graphnodeids TEXT, verbexdocumentids TEXT, startedutc VARCHAR(32), completedutc VARCHAR(32), " +
                    "createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, " +
                    "KEY idx_jobs_tenant_status (tenantid, status), " +
                    "KEY idx_jobs_status_created (status, createdutc)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS ingestionjobevents (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64) NOT NULL, jobid VARCHAR(64) NOT NULL, stage VARCHAR(64), status VARCHAR(64), message TEXT, " +
                    "durationms DOUBLE, createdutc VARCHAR(32) NOT NULL, " +
                    "KEY idx_jobevents_job (jobid, createdutc)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS modelrunners (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64), name VARCHAR(512) NOT NULL, provider VARCHAR(64), baseurl VARCHAR(512), apitype VARCHAR(64), " +
                    "authmaterialencrypted TEXT, capabilities TEXT, runnerusage VARCHAR(64), defaultmodel VARCHAR(512), defaultembeddingmodel VARCHAR(512), " +
                    "active TINYINT NOT NULL DEFAULT 1, isprotected TINYINT NOT NULL DEFAULT 0, " +
                    "createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, " +
                    "KEY idx_modelrunners_tenant_name (tenantid, name)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",

                "CREATE TABLE IF NOT EXISTS prompts (" +
                    "id VARCHAR(64) PRIMARY KEY, tenantid VARCHAR(64), promptkey VARCHAR(512) NOT NULL, name VARCHAR(512), content TEXT, version INT NOT NULL DEFAULT 1, " +
                    "active TINYINT NOT NULL DEFAULT 1, isprotected TINYINT NOT NULL DEFAULT 0, " +
                    "createdutc VARCHAR(32) NOT NULL, lastupdateutc VARCHAR(32) NOT NULL, " +
                    "KEY idx_prompts_tenant_key (tenantid, promptkey)" +
                    ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;"
            };
        }
    }
}
