namespace Pneuma.Core.Database.SqlServer.Implementations
{
    using System;
    using System.Collections.Generic;
    using System.Data;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Database.Interfaces;

    /// <summary>SQL Server crawl plan state methods.</summary>
    internal class CrawlPlanStateMethods : SqlServerMethodsBase, ICrawlPlanStateMethods
    {
        private const int _BatchSize = 200;

        internal CrawlPlanStateMethods(DatabaseDriverBase db) : base(db) { }

        /// <inheritdoc />
        public async Task<Dictionary<string, string>> ReadAsync(string tenantId, string planId, CancellationToken token = default)
        {
            DataTable table = await Query(
                "SELECT name, statevalue FROM crawlplanstates WHERE " + Scope(tenantId, planId, String.Empty) + ";", token).ConfigureAwait(false);
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (DataRow row in table.Rows) result[RowReader.GetString(row, "name")] = RowReader.GetNullableString(row, "statevalue") ?? String.Empty;
            return result;
        }

        /// <inheritdoc />
        public async Task SavePendingAsync(string tenantId, string planId, string operationId, Dictionary<string, string?> changes, CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(operationId)) throw new ArgumentNullException(nameof(operationId));
            if (changes == null) throw new ArgumentNullException(nameof(changes));
            string t = Sanitizer.Str(tenantId);
            string p = Sanitizer.Str(planId);
            List<string> statements = new List<string>
            {
                "DELETE FROM crawlplanstates WHERE tenantid = " + t + " AND planid = " + p + " AND operationid <> '';"
            };
            statements.AddRange(changes.Select(c =>
                "INSERT INTO crawlplanstates (tenantid, planid, operationid, name, statevalue, lastupdateutc) VALUES (" + t + ", " + p + ", " +
                Sanitizer.Str(operationId) + ", " + Sanitizer.Str(c.Key) + ", " + Unicode(c.Value) + ", " + Sanitizer.Ts(DateTime.UtcNow) + ");"));
            for (int i = 0; i < statements.Count; i += _BatchSize)
            {
                await QueryTransaction(statements.Skip(i).Take(_BatchSize).ToList(), token).ConfigureAwait(false);
            }
        }

        /// <inheritdoc />
        public async Task CommitAsync(string tenantId, string planId, string operationId, CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(operationId)) throw new ArgumentNullException(nameof(operationId));
            string pending = Scope(tenantId, planId, operationId);
            string committed = Scope(tenantId, planId, String.Empty);
            // One transaction: the derived table keeps MySQL from refusing a subquery on the table being changed.
            await QueryTransaction(new List<string>
            {
                "DELETE FROM crawlplanstates WHERE " + committed + " AND name IN (SELECT name FROM (SELECT name FROM crawlplanstates WHERE " + pending + ") pending);",
                "DELETE FROM crawlplanstates WHERE " + pending + " AND statevalue IS NULL;",
                "UPDATE crawlplanstates SET operationid = '' WHERE " + pending + ";"
            }, token).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task DiscardAsync(string tenantId, string planId, string operationId, CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(operationId)) throw new ArgumentNullException(nameof(operationId));
            await Query("DELETE FROM crawlplanstates WHERE " + Scope(tenantId, planId, operationId) + ";", token).ConfigureAwait(false);
        }

        // Without the N prefix SQL Server reads a literal in the database's code page and loses other characters.
        private static string Unicode(string? value)
        {
            return value == null ? "NULL" : "N" + Sanitizer.Str(value);
        }

        private static string Scope(string tenantId, string planId, string operationId)
        {
            return "tenantid = " + Sanitizer.Str(tenantId) + " AND planid = " + Sanitizer.Str(planId) + " AND operationid = '" + operationId.Replace("'", "''") + "'";
        }
    }
}
