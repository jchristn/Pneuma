namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    /// <summary>
    /// What a plan's query is: a single query that can run as a subquery, so Pneuma can add conditions and an order, or
    /// something that must run exactly as written (a stored procedure, several statements). It only splits the text into
    /// words, skipping comments and quoted text; the database decides whether the text is valid.
    /// </summary>
    internal sealed class SqlStatement
    {
        #region Public-Members

        /// <summary>The query as a subquery, without its final semicolon, or null when it must run as written.</summary>
        internal string? Subquery { get; private set; } = null;

        /// <summary>Why the query cannot run at all, or null.</summary>
        internal string? Refusal { get; private set; } = null;

        #endregion

        #region Private-Members

        private static readonly HashSet<string> _TransactionWords = new HashSet<string>(StringComparer.Ordinal) { "COMMIT", "ROLLBACK", "BEGIN", "START", "END", "ABORT", "LOCK", "XA" };
        private static readonly HashSet<string> _SetWords = new HashSet<string>(StringComparer.Ordinal) { "UNION", "EXCEPT", "INTERSECT" };
        private static readonly HashSet<string> _SqlServerScriptWords = new HashSet<string>(StringComparer.Ordinal) { "INTO", "OPTION", "DECLARE", "EXEC", "EXECUTE" };

        private readonly string _Query;
        private readonly bool _IsPostgreSql;
        private readonly bool _IsMySql;
        private readonly bool _IsSqlServer;
        private readonly bool _IsSqlite;
        private readonly List<SqlWord> _Words = new List<SqlWord>();

        private int _Statements = 0;
        private bool _InStatement = false;
        private bool _Balanced = true;
        private int _Depth = 0;
        private int _Start = 0;
        private int _End = 0;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Read a query.</summary>
        /// <param name="query">The query.</param>
        /// <param name="provider">PostgreSql, MySql, SqlServer, or Sqlite, whose quoting and comments differ.</param>
        internal SqlStatement(string? query, string provider)
        {
            _Query = query ?? String.Empty;
            _IsPostgreSql = provider == "PostgreSql";
            _IsMySql = provider == "MySql";
            _IsSqlServer = provider == "SqlServer";
            _IsSqlite = provider == "Sqlite";
            _End = _Query.Length;
            Scan();
            if (_Depth != 0) _Balanced = false;
            Refusal = FindRefusal();
            if (Refusal == null) Subquery = FindSubquery();
            // Running SQLite text as written would let ATTACH open files outside the folders the administrator allows.
            if (_IsSqlite && Refusal == null && Subquery == null) Refusal = "SQLite has no stored procedures, so the query must be one SELECT or WITH statement with balanced parentheses.";
        }

        #endregion

        #region Private-Methods

        private string? FindRefusal()
        {
            if (_Statements == 0) return "The query is empty.";
            SqlWord? word = _Words.FirstOrDefault(w => _IsSqlServer ? w.Text == "COMMIT" || w.Text == "ROLLBACK" : w.StartsStatement && _TransactionWords.Contains(w.Text));
            return word == null ? null : "The query cannot use " + word.Text + ": Pneuma runs it in its own transaction, which never saves changes.";
        }

        private string? FindSubquery()
        {
            if (_Statements != 1 || !_Balanced || _Words.Count == 0) return null;
            string first = _Words[0].Text;
            if (first != "SELECT" && first != "VALUES" && first != "TABLE" && (first != "WITH" || _IsSqlServer)) return null;
            string text = _Query.Substring(_Start, _End - _Start).Trim();
            return _IsSqlServer ? SqlServerSubquery(text) : text;
        }

        /// <summary>SQL Server refuses some clauses in a subquery, and needs no semicolon between statements.</summary>
        private string? SqlServerSubquery(string text)
        {
            List<SqlWord> outer = _Words.Where(w => w.Depth == 0).ToList();
            if (outer.Any(w => _SqlServerScriptWords.Contains(w.Text))) return null;
            int sets = outer.Count(w => _SetWords.Contains(w.Text));
            if (outer.Count(w => w.Text == "SELECT") > sets + 1) return null;
            for (int i = 0; i < outer.Count - 1; i++)
                if (outer[i].Text == "FOR" && (outer[i + 1].Text == "XML" || outer[i + 1].Text == "JSON" || outer[i + 1].Text == "BROWSE")) return null;

            int order = outer.FindLastIndex(w => w.Text == "ORDER");
            if (order < 0 || outer.Skip(order).Any(w => w.Text == "OFFSET")) return text;
            // ORDER BY is allowed in a subquery only with TOP or OFFSET. Skipping no rows changes nothing.
            if (!outer.Any(w => w.Text == "TOP")) return text + "\nOFFSET 0 ROWS";
            return sets == 0 ? text : null;
        }

        private void Scan()
        {
            int i = 0;
            while (i < _Query.Length)
            {
                char c = _Query[i];
                char next = i + 1 < _Query.Length ? _Query[i + 1] : '\0';
                if (Char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '-' && next == '-' && (!_IsMySql || i + 2 >= _Query.Length || _Query[i + 2] <= ' ')) { i = LineEnd(i); continue; }
                if (c == '#' && _IsMySql) { i = LineEnd(i); continue; }
                // MySQL runs the text of a /*! comment.
                if (c == '/' && next == '*' && _IsMySql && i + 2 < _Query.Length && _Query[i + 2] == '!') { i += 3; continue; }
                if (c == '/' && next == '*') { i = CommentEnd(i); continue; }
                if (c == ';')
                {
                    if (_Statements == 0) _Start = i + 1;
                    else if (_Statements == 1 && _InStatement) _End = i;
                    _InStatement = false;
                    i++;
                    continue;
                }

                bool starts = !_InStatement;
                if (starts)
                {
                    _InStatement = true;
                    _Statements++;
                }
                if (IsWordStart(c))
                {
                    int end = i;
                    while (end < _Query.Length && (IsWordStart(_Query[end]) || Char.IsDigit(_Query[end]) || _Query[end] == '$')) end++;
                    string word = _Query.Substring(i, end - i);
                    _Words.Add(new SqlWord { Text = word.ToUpperInvariant(), Depth = _Depth, StartsStatement = starts });
                    i = end;
                    // A PostgreSQL E'...' string has backslash escapes.
                    if (_IsPostgreSql && i < _Query.Length && _Query[i] == '\'' && String.Equals(word, "E", StringComparison.OrdinalIgnoreCase)) i = QuoteEnd(i, '\'', true);
                    continue;
                }
                if (Char.IsDigit(c))
                {
                    while (i < _Query.Length && (Char.IsLetterOrDigit(_Query[i]) || _Query[i] == '.')) i++;
                    continue;
                }
                if (c == '\'' || c == '"') { i = QuoteEnd(i, c, _IsMySql); continue; }
                if (c == '`' && (_IsMySql || _IsSqlite)) { i = QuoteEnd(i, c, false); continue; }
                if (c == '[' && _IsSqlServer) { i = QuoteEnd(i, ']', false); continue; }
                if (c == '[' && _IsSqlite) { i = After("]", i + 1); continue; }
                if (c == '$' && _IsPostgreSql) { i = DollarEnd(i); continue; }
                if (c == '(') _Depth++;
                if (c == ')' && --_Depth < 0) _Balanced = false;
                i++;
            }
        }

        private bool IsWordStart(char c)
        {
            // @name and #name are variables and temporary tables, not keywords.
            return Char.IsLetter(c) || c == '_' || c == '@' || (c == '#' && _IsSqlServer);
        }

        private int LineEnd(int i)
        {
            int end = _Query.IndexOf('\n', i);
            return end < 0 ? _Query.Length : end + 1;
        }

        private int After(string text, int from)
        {
            int at = _Query.IndexOf(text, from, StringComparison.Ordinal);
            return at < 0 ? _Query.Length : at + text.Length;
        }

        private int CommentEnd(int i)
        {
            if (!_IsPostgreSql && !_IsSqlServer) return After("*/", i + 2);
            int depth = 0;
            while (i < _Query.Length)
            {
                if (String.CompareOrdinal(_Query, i, "/*", 0, 2) == 0) { depth++; i += 2; }
                else if (String.CompareOrdinal(_Query, i, "*/", 0, 2) == 0)
                {
                    i += 2;
                    if (--depth == 0) return i;
                }
                else i++;
            }
            return i;
        }

        private int QuoteEnd(int i, char close, bool backslash)
        {
            i++;
            while (i < _Query.Length)
            {
                if (backslash && _Query[i] == '\\') { i += 2; continue; }
                if (_Query[i] != close) { i++; continue; }
                // A doubled quote stands for the quote itself.
                if (i + 1 < _Query.Length && _Query[i + 1] == close) { i += 2; continue; }
                return i + 1;
            }
            return _Query.Length;
        }

        private int DollarEnd(int i)
        {
            int end = i + 1;
            while (end < _Query.Length && (Char.IsLetterOrDigit(_Query[end]) || _Query[end] == '_')) end++;
            if (end >= _Query.Length || _Query[end] != '$' || (end > i + 1 && Char.IsDigit(_Query[i + 1]))) return i + 1;
            return After(_Query.Substring(i, end + 1 - i), end + 1);
        }

        #endregion
    }
}
