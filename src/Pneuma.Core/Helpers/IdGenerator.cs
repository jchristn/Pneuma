namespace Pneuma.Core.Helpers
{
    /// <summary>
    /// Generates application identifiers as k-sortable, prefixed strings.
    /// </summary>
    public static class IdGenerator
    {
        #region Private-Members

        // Fully qualified to avoid ambiguity with this class, which shares the name "IdGenerator".
        private static readonly PrettyId.IdGenerator _Generator = new PrettyId.IdGenerator();
        // Total ID length (prefix + k-sortable + random), passed as GenerateKSortable's maxLen.
        private static readonly int _MaxIdLength = Constants.IdLength;

        #endregion

        #region Public-Methods

        /// <summary>Generate an account identifier.</summary>
        /// <returns>Account identifier.</returns>
        public static string GenerateAccountId() => Generate(Constants.AccountPrefix);

        /// <summary>Generate a tenant identifier.</summary>
        /// <returns>Tenant identifier.</returns>
        public static string GenerateTenantId() => Generate(Constants.TenantPrefix);

        /// <summary>Generate an administrator identifier.</summary>
        /// <returns>Administrator identifier.</returns>
        public static string GenerateAdminId() => Generate(Constants.AdminPrefix);

        /// <summary>Generate a user identifier.</summary>
        /// <returns>User identifier.</returns>
        public static string GenerateUserId() => Generate(Constants.UserPrefix);

        /// <summary>Generate a credential identifier.</summary>
        /// <returns>Credential identifier.</returns>
        public static string GenerateCredentialId() => Generate(Constants.CredentialPrefix);

        /// <summary>Generate an authentication session identifier.</summary>
        /// <returns>Session identifier.</returns>
        public static string GenerateSessionId() => Generate(Constants.SessionPrefix);

        /// <summary>Generate a role identifier.</summary>
        /// <returns>Role identifier.</returns>
        public static string GenerateRoleId() => Generate(Constants.RolePrefix);

        /// <summary>Generate a permission identifier.</summary>
        /// <returns>Permission identifier.</returns>
        public static string GeneratePermissionId() => Generate(Constants.PermissionPrefix);

        /// <summary>Generate a role assignment identifier.</summary>
        /// <returns>Assignment identifier.</returns>
        public static string GenerateAssignmentId() => Generate(Constants.AssignmentPrefix);

        /// <summary>Generate a subject identifier.</summary>
        /// <returns>Subject identifier.</returns>
        public static string GenerateSubjectId() => Generate(Constants.SubjectPrefix);

        /// <summary>Generate a subject link identifier.</summary>
        /// <returns>Link identifier.</returns>
        public static string GenerateLinkId() => Generate(Constants.LinkPrefix);

        /// <summary>Generate an ingestion job identifier.</summary>
        /// <returns>Job identifier.</returns>
        public static string GenerateJobId() => Generate(Constants.JobPrefix);

        /// <summary>Generate an ingestion job event identifier.</summary>
        /// <returns>Job event identifier.</returns>
        public static string GenerateJobEventId() => Generate(Constants.JobEventPrefix);

        /// <summary>Generate a model runner identifier.</summary>
        /// <returns>Model runner identifier.</returns>
        public static string GenerateModelRunnerId() => Generate(Constants.ModelRunnerPrefix);

        /// <summary>Generate a prompt identifier.</summary>
        /// <returns>Prompt identifier.</returns>
        public static string GeneratePromptId() => Generate(Constants.PromptPrefix);

        /// <summary>Generate a per-subject prompt override identifier.</summary>
        /// <returns>Subject prompt identifier.</returns>
        public static string GenerateSubjectPromptId() => Generate(Constants.SubjectPromptPrefix);

        /// <summary>Generate a source identifier.</summary>
        /// <returns>Source identifier.</returns>
        public static string GenerateSourceId() => Generate(Constants.SourcePrefix);

        /// <summary>Generate a persisted chat-turn identifier.</summary>
        /// <returns>Chat-turn identifier.</returns>
        public static string GenerateChatTurnId() => Generate(Constants.ChatTurnPrefix);

        /// <summary>Generate a chat feedback identifier.</summary>
        /// <returns>Chat feedback identifier.</returns>
        public static string GenerateChatFeedbackId() => Generate(Constants.ChatFeedbackPrefix);

        /// <summary>Generate a chat-turn performance-event identifier.</summary>
        /// <returns>Performance-event identifier.</returns>
        public static string GeneratePerfEventId() => Generate(Constants.PerfEventPrefix);

        /// <summary>Generate a chat thread identifier.</summary>
        /// <returns>Chat thread identifier.</returns>
        public static string GenerateChatThreadId() => Generate(Constants.ChatThreadPrefix);

        /// <summary>Generate a chat tool-call identifier.</summary>
        /// <returns>Chat tool-call identifier.</returns>
        public static string GenerateChatToolCallId() => Generate(Constants.ChatToolCallPrefix);

        /// <summary>Generate an evaluation ground-truth fact identifier.</summary>
        /// <returns>Eval fact identifier.</returns>
        public static string GenerateEvalFactId() => Generate(Constants.EvalFactPrefix);

        /// <summary>Generate an evaluation run identifier.</summary>
        /// <returns>Eval run identifier.</returns>
        public static string GenerateEvalRunId() => Generate(Constants.EvalRunPrefix);

        /// <summary>Generate an evaluation result identifier.</summary>
        /// <returns>Eval result identifier.</returns>
        public static string GenerateEvalResultId() => Generate(Constants.EvalResultPrefix);

        /// <summary>Generate an ingestion job attempt identifier.</summary>
        /// <returns>Job attempt identifier.</returns>
        public static string GenerateJobAttemptId() => Generate(Constants.JobAttemptPrefix);

        /// <summary>Generate a crawl plan identifier.</summary>
        /// <returns>Crawl plan identifier.</returns>
        public static string GenerateCrawlPlanId() => Generate(Constants.CrawlPlanPrefix);

        /// <summary>Generate a crawl operation identifier.</summary>
        /// <returns>Crawl operation identifier.</returns>
        public static string GenerateCrawlOperationId() => Generate(Constants.CrawlOperationPrefix);

        /// <summary>Generate a crawl object identifier.</summary>
        /// <returns>Crawl object identifier.</returns>
        public static string GenerateCrawlObjectId() => Generate(Constants.CrawlObjectPrefix);

        /// <summary>Generate a crawl operation object identifier.</summary>
        /// <returns>Crawl operation object identifier.</returns>
        public static string GenerateCrawlOperationObjectId() => Generate(Constants.CrawlOperationObjectPrefix);

        /// <summary>Generate an ontology identifier.</summary>
        /// <returns>Ontology identifier.</returns>
        public static string GenerateOntologyId() => Generate(Constants.OntologyPrefix);

        /// <summary>Generate an ontology version identifier.</summary>
        /// <returns>Ontology version identifier.</returns>
        public static string GenerateOntologyVersionId() => Generate(Constants.OntologyVersionPrefix);

        /// <summary>Generate an ontology rule identifier.</summary>
        /// <returns>Ontology rule identifier.</returns>
        public static string GenerateOntologyRuleId() => Generate(Constants.OntologyRulePrefix);

        /// <summary>Generate an ontology violation identifier.</summary>
        /// <returns>Ontology violation identifier.</returns>
        public static string GenerateOntologyViolationId() => Generate(Constants.OntologyViolationPrefix);

        /// <summary>Generate an ontology operation identifier.</summary>
        /// <returns>Ontology operation identifier.</returns>
        public static string GenerateOntologyOperationId() => Generate(Constants.OntologyOperationPrefix);

        /// <summary>Generate a subject starter question identifier.</summary>
        /// <returns>Subject question identifier.</returns>
        public static string GenerateSubjectQuestionId() => Generate(Constants.SubjectQuestionPrefix);

        /// <summary>Generate a graph edit record identifier.</summary>
        /// <returns>Identifier.</returns>
        public static string GenerateGraphEditId() => Generate(Constants.GraphEditPrefix);

        /// <summary>Generate a graph suppression identifier.</summary>
        /// <returns>Identifier.</returns>
        public static string GenerateGraphSuppressionId() => Generate(Constants.GraphSuppressionPrefix);

        /// <summary>Generate an entity resolution record identifier.</summary>
        /// <returns>Identifier.</returns>
        public static string GenerateEntityResolutionId() => Generate(Constants.EntityResolutionPrefix);

        /// <summary>Generate a request history entry identifier.</summary>
        /// <returns>Request history identifier.</returns>
        public static string GenerateRequestHistoryId() => Generate(Constants.RequestHistoryPrefix);

        /// <summary>Generate an audit record identifier.</summary>
        /// <returns>Audit identifier.</returns>
        public static string GenerateAuditId() => Generate(Constants.AuditPrefix);

        /// <summary>Generate a RecallDB collection identifier.</summary>
        /// <returns>Collection identifier.</returns>
        public static string GenerateCollectionId() => Generate(Constants.CollectionPrefix);

        #endregion

        #region Private-Methods

        private static string Generate(string prefix)
        {
            return _Generator.GenerateKSortable(prefix, _MaxIdLength);
        }

        #endregion
    }
}
