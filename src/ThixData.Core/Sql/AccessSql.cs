using System.Globalization;
using System.Text;
using ThixData.Core.Model;
using ThixData.Core.Store;

namespace ThixData.Core.Sql;

/// <summary>A crosstab query (TRANSFORM … PIVOT) as the parts the executor puts together once it knows the column values.</summary>
public sealed record CrosstabPlan(string SelectList, string FromWhere, string GroupBy, string? Having, string? OrderBy, string Aggregate, string ValueSql, string PivotSql,
    IReadOnlyList<string>? FixedValues);

/// <summary>An Access SQL statement translated for SQLite: what it does, the SQL to run and, for action queries, the table it changes.</summary>
public sealed record TranslatedStatement(QueryKind Kind, string Sql, string? Target = null, CrosstabPlan? Crosstab = null, IReadOnlyList<string>? TargetColumns = null);

/// <summary>
/// Access's SQL dialect translated into SQLite's for the working copy of an Access database: names in [ ] and `, strings in " ", dates in # #
/// (stored as days since 30.12.1899), the operators with Access's precedence (&amp;, \, Mod, ^, Like with * ? #, Between, In, Is Null, Not,
/// Xor, Eqv, Imp), comparisons and sorting without case, IIf/Switch/Choose/Nz, Access's functions (<see cref="AccessFunctions"/>), DLookup and
/// the domain functions with fixed arguments, TOP, DISTINCTROW, nested joins, UNION, make-table (SELECT … INTO), append, update and delete with
/// joins, crosstabs (TRANSFORM … PIVOT) and PARAMETERS. Unknown functions are refused like Access does ("Undefinierte Funktion").
/// </summary>
public static class AccessSql
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "FROM", "WHERE", "GROUP", "ORDER", "BY", "HAVING", "UNION", "AS", "AND", "OR", "NOT", "ON", "INNER", "LEFT", "RIGHT", "OUTER", "FULL", "JOIN",
        "INTO", "SET", "PIVOT", "TRANSFORM", "IN", "BETWEEN", "LIKE", "ALIKE", "IS", "MOD", "XOR", "EQV", "IMP", "VALUES", "WITH", "ASC", "DESC", "TOP", "PERCENT",
        "DISTINCT", "DISTINCTROW", "ALL", "INSERT", "UPDATE", "DELETE", "PARAMETERS", "OWNERACCESS", "OPTION",
    };

    private static readonly HashSet<string> SqliteAggregates = new(StringComparer.OrdinalIgnoreCase) { "sum", "avg", "count", "min", "max" };

    private static readonly HashSet<string> AccessAggregates = new(StringComparer.OrdinalIgnoreCase) { "first", "last", "stdev", "stdevp", "var", "varp" };

    private static readonly HashSet<string> KnownFunctions = new(AccessFunctions.All.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);

    /// <summary>Translates a whole statement. <paramref name="parameters"/> give values to parameters (declared or asked for), by name.</summary>
    public static TranslatedStatement Translate(string sql, IReadOnlyDictionary<string, object?>? parameters = null)
    {
        var parser = new Parser(sql, parameters, raw: null);
        return parser.Statement();
    }

    /// <summary>The parameters a PARAMETERS clause declares (names), in order.</summary>
    public static IReadOnlyList<string> DeclaredParameters(string sql)
    {
        var tokens = AccessSqlTokenizer.Tokenize(sql);
        if (!tokens[0].Is("PARAMETERS"))
        {
            return [];
        }

        var names = new List<string>();
        var expectName = true;
        for (var index = 1; index < tokens.Count && !tokens[index].IsSymbol(";"); index++)
        {
            if (expectName && tokens[index].Kind is TokenKind.Name or TokenKind.QuotedName)
            {
                names.Add(tokens[index].Text);
                expectName = false;
            }
            else if (tokens[index].IsSymbol(","))
            {
                expectName = true;
            }
        }

        return names;
    }

    /// <summary>Translates an expression (a Standardwert, a calculated field).</summary>
    public static string TranslateExpression(string expression, IReadOnlyDictionary<string, string>? raw = null)
    {
        var parser = new Parser(expression, null, raw);
        var result = parser.Expression();
        parser.ExpectEnd();
        return result;
    }

    /// <summary>
    /// Translates a field's Gültigkeitsregel on the value <paramref name="valueSql"/>: a rule that starts with an operator ("&gt;0", "Between 1 And 9",
    /// "Like "A*"", "In ("a","b")", "Is Not Null") compares the value; a rule without one is taken as it is.
    /// </summary>
    public static string TranslateRule(string rule, string valueSql)
    {
        var text = rule.Trim();
        var first = AccessSqlTokenizer.Tokenize(text)[0];
        var compares = first.Kind == TokenKind.Symbol && first.Text is "=" or "<" or ">" or "<>" or "<=" or ">="
                       || first.Is("Like") || first.Is("Between") || first.Is("In") || first.Is("Is") || first.Is("Not") || first.Is("ALike");
        var raw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["thix_value"] = valueSql };
        return TranslateExpression(compares ? "[thix_value] " + text : text, raw);
    }

    /// <summary>A CLR value as a SQL literal of the working copy (dates as day numbers, Ja/Nein as 1/0).</summary>
    public static string Literal(object? value) => value switch
    {
        null => "NULL",
        string text => SqliteSchema.Literal(text),
        bool flag => flag ? "1" : "0",
        DateTime date => date.ToOADate().ToString("R", CultureInfo.InvariantCulture),
        double real => real.ToString("R", CultureInfo.InvariantCulture),
        float single => ((double)single).ToString("R", CultureInfo.InvariantCulture),
        decimal exact => exact.ToString(CultureInfo.InvariantCulture),
        Guid guid => SqliteSchema.Literal(guid.ToString("B").ToUpperInvariant()),
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => SqliteSchema.Literal(value.ToString() ?? string.Empty),
    };

    /// <summary>Access's date literal (#12/31/2026#, #2026-12-31 10:00#, #10:30#) as a day number.</summary>
    public static double DateLiteral(string text)
    {
        string[] formats =
        [
            "M/d/yyyy", "M/d/yy", "M/d/yyyy H:m:s", "M/d/yyyy H:m", "M/d/yyyy h:m:s tt", "M/d/yyyy h:m tt", "yyyy-M-d", "yyyy-M-d H:m:s", "yyyy-M-d H:m",
            "H:m:s", "H:m", "h:m:s tt", "h:m tt", "d.M.yyyy", "d.M.yyyy H:m:s", "d.M.yyyy H:m",
        ];
        if (!DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.NoCurrentDateDefault, out var date))
        {
            throw new AccessSqlException(T($"Syntaxfehler im Datum in Abfrageausdruck „#{text}#“.", $"Syntax error in date in query expression “#{text}#”."));
        }

        return date.Year == 1 && date.Month == 1 && date.Day == 1 ? (FieldValues.DayZero + date.TimeOfDay).ToOADate() : date.ToOADate();
    }

    private static string Quote(string name) => SqliteSchema.Quote(name);

    /// <summary>The recursive-descent translator over the tokens of one text.</summary>
    private sealed class Parser
    {
        private readonly List<Token> _tokens;
        private readonly IReadOnlyDictionary<string, object?>? _parameters;
        private readonly IReadOnlyDictionary<string, string>? _raw;
        private int _at;

        public Parser(string sql, IReadOnlyDictionary<string, object?>? parameters, IReadOnlyDictionary<string, string>? raw)
        {
            _tokens = AccessSqlTokenizer.Tokenize(sql);
            _parameters = parameters;
            _raw = raw;
        }

        private Token Current => _tokens[_at];

        private Token Peek(int ahead = 1) => _tokens[Math.Min(_at + ahead, _tokens.Count - 1)];

        private Token Next() => _tokens[_at++ < _tokens.Count - 1 ? _at - 1 : _tokens.Count - 1];

        private bool Accept(string word)
        {
            if (!Current.Is(word))
            {
                return false;
            }

            _at++;
            return true;
        }

        private bool AcceptSymbol(string symbol)
        {
            if (!Current.IsSymbol(symbol))
            {
                return false;
            }

            _at++;
            return true;
        }

        private void Expect(string word)
        {
            if (!Accept(word))
            {
                throw Error(T($"„{word}“ erwartet", $"“{word}” expected"));
            }
        }

        private void ExpectSymbol(string symbol)
        {
            if (!AcceptSymbol(symbol))
            {
                throw Error(T($"„{symbol}“ erwartet", $"“{symbol}” expected"));
            }
        }

        public void ExpectEnd()
        {
            AcceptSymbol(";");
            if (Current.Kind != TokenKind.End)
            {
                throw Error(T("Zeichen am Ende der SQL-Anweisung gefunden", "characters found after end of SQL statement"));
            }
        }

        private AccessSqlException Error(string what) =>
            new(T($"Syntaxfehler: {what}{(Current.Kind == TokenKind.End ? " (am Ende)" : $" bei „{Current}“")}.",
                $"Syntax error: {what}{(Current.Kind == TokenKind.End ? " (at the end)" : $" at “{Current}”")}."));

        // ---------------------------------------------------------------- statements

        public TranslatedStatement Statement()
        {
            if (Accept("PARAMETERS"))
            {
                while (Current.Kind != TokenKind.End && !AcceptSymbol(";"))
                {
                    _at++;
                }
            }

            TranslatedStatement result;
            if (Current.Is("SELECT") || Current.IsSymbol("("))
            {
                result = SelectStatement();
            }
            else if (Accept("TRANSFORM"))
            {
                result = Crosstab();
            }
            else if (Accept("INSERT"))
            {
                result = Insert();
            }
            else if (Accept("UPDATE"))
            {
                result = Update();
            }
            else if (Accept("DELETE"))
            {
                result = Delete();
            }
            else if (Current.Is("CREATE") || Current.Is("ALTER") || Current.Is("DROP"))
            {
                throw new AccessSqlException(T("Datendefinitionsabfragen (CREATE, ALTER, DROP) führt ThixData in Access-Datenbanken noch nicht aus – ändern Sie den Entwurf in der Entwurfsansicht.", "ThixData doesn’t run data-definition queries (CREATE, ALTER, DROP) in Access databases yet – change the design in Design View."));
            }
            else
            {
                throw new AccessSqlException(T("Ungültige SQL-Anweisung; „DELETE“, „INSERT“, „PROCEDURE“, „SELECT“ oder „UPDATE“ erwartet.", "Invalid SQL statement; expected “DELETE”, “INSERT”, “PROCEDURE”, “SELECT” or “UPDATE”."));
            }

            Accept("WITH");
            Accept("OWNERACCESS");
            Accept("OPTION");
            ExpectEnd();
            return result;
        }

        private TranslatedStatement SelectStatement()
        {
            var (sql, into) = Select(allowInto: true);
            while (Current.Is("UNION"))
            {
                _at++;
                var all = Accept("ALL");
                string next;
                if (Accept("TABLE"))
                {
                    next = "SELECT * FROM " + Quote(Next().Text);
                }
                else if (Current.IsSymbol("(") && Peek().Is("SELECT"))
                {
                    _at++;
                    next = Select(allowInto: false).Sql;
                    ExpectSymbol(")");
                }
                else
                {
                    next = Select(allowInto: false).Sql;
                }

                sql += (all ? " UNION ALL " : " UNION ") + next;
            }

            if (Current.Is("ORDER"))
            {
                sql += OrderBy();
            }

            return into is null
                ? new TranslatedStatement(sql.Contains(" UNION ", StringComparison.Ordinal) ? QueryKind.Union : QueryKind.Select, sql)
                : new TranslatedStatement(QueryKind.MakeTable, sql, into);
        }

        /// <summary>One SELECT (without UNION and the final ORDER BY when it belongs to a union).</summary>
        private (string Sql, string? Into) Select(bool allowInto)
        {
            if (AcceptSymbol("("))
            {
                var inner = Select(allowInto);
                ExpectSymbol(")");
                return inner;
            }

            Expect("SELECT");
            var head = new StringBuilder("SELECT ");
            if (Accept("DISTINCT"))
            {
                head.Append("DISTINCT ");
            }
            else
            {
                Accept("DISTINCTROW");
                Accept("ALL");
            }

            string? top = null;
            var percent = false;
            if (Accept("TOP"))
            {
                top = Next() is { Kind: TokenKind.Number } count ? count.Text : throw Error(T("Zahl nach TOP erwartet", "number expected after TOP"));
                percent = Accept("PERCENT");
            }

            head.Append(SelectList());
            string? into = null;
            if (allowInto && Accept("INTO"))
            {
                into = Next().Text;
                if (Accept("IN"))
                {
                    throw new AccessSqlException(T("Tabellen in anderen Datenbanken (IN …) unterstützt ThixData nicht.", "ThixData doesn’t support tables in other databases (IN …)."));
                }
            }

            var rest = new StringBuilder();
            if (Accept("FROM"))
            {
                rest.Append(" FROM ").Append(FromList());
            }

            if (Accept("WHERE"))
            {
                rest.Append(" WHERE ").Append(Expression());
            }

            if (Current.Is("GROUP"))
            {
                _at++;
                Expect("BY");
                rest.Append(" GROUP BY ").Append(string.Join(", ", ExpressionList()));
            }

            if (Accept("HAVING"))
            {
                rest.Append(" HAVING ").Append(Expression());
            }

            var order = string.Empty;
            if (Current.Is("ORDER") && !IsUnionAhead())
            {
                order = OrderBy();
            }

            var sql = head + rest.ToString() + order;
            if (top is not null)
            {
                sql = percent
                    ? $"SELECT * FROM ({sql}) LIMIT (SELECT CAST((count(*) * {top} + 99) / 100 AS INTEGER) FROM ({sql}))"
                    : sql + " LIMIT " + top;
            }

            return (sql, into);
        }

        private bool IsUnionAhead()
        {
            var depth = 0;
            for (var index = _at; index < _tokens.Count; index++)
            {
                var token = _tokens[index];
                depth += token.IsSymbol("(") ? 1 : token.IsSymbol(")") ? -1 : 0;
                if (depth == 0 && token.Is("UNION"))
                {
                    return true;
                }
            }

            return false;
        }

        private string SelectList()
        {
            var items = new List<string>();
            do
            {
                if (AcceptSymbol("*"))
                {
                    items.Add("*");
                    continue;
                }

                if (Current.Kind is TokenKind.Name or TokenKind.QuotedName && Peek().IsSymbol(".") && Peek(2).IsSymbol("*"))
                {
                    items.Add(Quote(Next().Text) + ".*");
                    _at += 2;
                    continue;
                }

                var start = _at;
                var expression = Expression();
                if (Accept("AS"))
                {
                    items.Add(expression + " AS " + Quote(Next().Text));
                }
                else if (_at - start == 1 && _tokens[start].Kind is TokenKind.Name or TokenKind.QuotedName && !_tokens[start].Is("Null"))
                {
                    items.Add(expression);
                }
                else if (_at - start == 3 && _tokens[start + 1].IsSymbol(".") || _at - start == 3 && _tokens[start + 1].IsSymbol("!"))
                {
                    items.Add(expression + " AS " + Quote(_tokens[start + 2].Text));
                }
                else
                {
                    // Access names an unnamed expression "Ausdr1000"; the text itself is closer to what people expect to see
                    items.Add(expression + " AS " + Quote("Ausdr" + (1000 + items.Count).ToString(CultureInfo.InvariantCulture)));
                }
            }
            while (AcceptSymbol(","));

            return string.Join(", ", items);
        }

        private string FromList()
        {
            var items = new List<string> { JoinChain() };
            while (AcceptSymbol(","))
            {
                items.Add(JoinChain());
            }

            return string.Join(", ", items);
        }

        private string JoinChain()
        {
            var left = FromPrimary();
            while (true)
            {
                string? kind = null;
                if (Accept("INNER"))
                {
                    kind = "INNER JOIN";
                }
                else if (Accept("LEFT"))
                {
                    Accept("OUTER");
                    kind = "LEFT JOIN";
                }
                else if (Accept("RIGHT"))
                {
                    Accept("OUTER");
                    kind = "RIGHT JOIN";
                }
                else if (Accept("FULL"))
                {
                    Accept("OUTER");
                    kind = "FULL JOIN";
                }

                if (kind is null)
                {
                    return left;
                }

                Expect("JOIN");
                var right = FromPrimary();
                Expect("ON");
                left = $"{left} {kind} {right} ON {Expression()}";
            }
        }

        private string FromPrimary()
        {
            if (AcceptSymbol("("))
            {
                string inner;
                if (Current.Is("SELECT"))
                {
                    inner = "(" + SelectStatementInner() + ")";
                    ExpectSymbol(")");
                    Accept("AS");
                    if (Current.Kind is TokenKind.Name or TokenKind.QuotedName && !Reserved.Contains(Current.Text))
                    {
                        inner += " AS " + Quote(Next().Text);
                    }

                    return inner;
                }

                inner = "(" + JoinChain() + ")";
                ExpectSymbol(")");
                return inner;
            }

            if (Current.Kind is not (TokenKind.Name or TokenKind.QuotedName))
            {
                throw Error(T("Tabellenname erwartet", "table name expected"));
            }

            var name = Quote(Next().Text);
            if (Accept("IN"))
            {
                throw new AccessSqlException(T("Tabellen in anderen Datenbanken (IN …) unterstützt ThixData nicht.", "ThixData doesn’t support tables in other databases (IN …)."));
            }

            if (Accept("AS") || Current.Kind is TokenKind.Name or TokenKind.QuotedName && !Reserved.Contains(Current.Text))
            {
                name += " AS " + Quote(Next().Text);
            }

            return name;
        }

        private string SelectStatementInner()
        {
            var (sql, _) = Select(allowInto: false);
            while (Accept("UNION"))
            {
                var all = Accept("ALL");
                sql += (all ? " UNION ALL " : " UNION ") + Select(allowInto: false).Sql;
            }

            if (Current.Is("ORDER"))
            {
                sql += OrderBy();
            }

            return sql;
        }

        private string OrderBy()
        {
            Expect("ORDER");
            Expect("BY");
            var items = new List<string>();
            do
            {
                var expression = Expression();
                var descending = Accept("DESC");
                if (!descending)
                {
                    Accept("ASC");
                }

                items.Add(expression + " COLLATE THIX" + (descending ? " DESC" : string.Empty));
            }
            while (AcceptSymbol(","));

            return " ORDER BY " + string.Join(", ", items);
        }

        private TranslatedStatement Crosstab()
        {
            var aggregateStart = _at;
            if (Current.Kind is not (TokenKind.Name or TokenKind.QuotedName) || !Peek().IsSymbol("("))
            {
                throw Error(T("Aggregatfunktion nach TRANSFORM erwartet", "aggregate function expected after TRANSFORM"));
            }

            var function = Next().Text;
            ExpectSymbol("(");
            var value = Current.IsSymbol("*") ? (Next().Text == "*" ? "1" : "1") : Expression();
            ExpectSymbol(")");
            if (Accept("AS"))
            {
                Next(); // the name of the value column is not shown: its columns are the pivot's values
            }
            if (Current.Kind == TokenKind.Symbol && Current.Text is not ("," or ";") && !Current.Is("SELECT"))
            {
                throw new AccessSqlException(T("ThixData führt Kreuztabellen mit einer einfachen Aggregatfunktion nach TRANSFORM aus (z. B. Sum([Betrag])).", "ThixData runs crosstab queries with a simple aggregate function after TRANSFORM (for example Sum([Betrag]))."));
            }

            _ = aggregateStart;
            var aggregate = function.ToLowerInvariant() switch
            {
                "sum" or "avg" or "count" or "min" or "max" => function.ToLowerInvariant(),
                "first" or "last" or "stdev" or "stdevp" or "var" or "varp" => "access_" + function.ToLowerInvariant(),
                _ => throw new AccessSqlException(T($"Undefinierte Funktion „{function}“ in Ausdruck.", $"Undefined function “{function}” in expression.")),
            };

            Expect("SELECT");
            Accept("DISTINCTROW");
            var selectList = SelectList();
            Expect("FROM");
            var fromWhere = "FROM " + FromList();
            if (Accept("WHERE"))
            {
                fromWhere += " WHERE " + Expression();
            }

            Expect("GROUP");
            Expect("BY");
            var groupBy = string.Join(", ", ExpressionList());
            string? having = Accept("HAVING") ? Expression() : null;
            string? orderBy = Current.Is("ORDER") ? OrderBy() : null;
            Expect("PIVOT");
            var pivot = Expression();
            List<string>? values = null;
            if (Accept("IN"))
            {
                ExpectSymbol("(");
                values = [];
                do
                {
                    values.Add(Expression());
                }
                while (AcceptSymbol(","));

                ExpectSymbol(")");
            }

            return new TranslatedStatement(QueryKind.Crosstab, string.Empty, Crosstab: new CrosstabPlan(selectList, fromWhere, groupBy, having, orderBy, aggregate, value, pivot, values));
        }

        private TranslatedStatement Insert()
        {
            Expect("INTO");
            var target = Next().Text;
            if (Accept("IN"))
            {
                throw new AccessSqlException(T("Tabellen in anderen Datenbanken (IN …) unterstützt ThixData nicht.", "ThixData doesn’t support tables in other databases (IN …)."));
            }

            List<string>? columns = null;
            if (Current.IsSymbol("(") && !Peek().Is("SELECT"))
            {
                _at++;
                columns = [];
                do
                {
                    var name = Next();
                    if (AcceptSymbol(".") || AcceptSymbol("!"))
                    {
                        name = Next();
                    }

                    columns.Add(name.Text);
                }
                while (AcceptSymbol(","));

                ExpectSymbol(")");
            }

            var head = "INSERT INTO " + Quote(target) + (columns is null ? string.Empty : " (" + string.Join(", ", columns.Select(Quote)) + ")");
            if (Accept("VALUES"))
            {
                ExpectSymbol("(");
                var values = ExpressionList();
                ExpectSymbol(")");
                return new TranslatedStatement(QueryKind.Append, head + " VALUES (" + string.Join(", ", values) + ")", target, TargetColumns: columns);
            }

            var select = SelectStatementInner();
            return new TranslatedStatement(QueryKind.Append, head + " " + select, target, TargetColumns: columns);
        }

        private TranslatedStatement Update()
        {
            var tables = new List<(string Name, string? Alias)>();
            var conditions = new List<string>();
            CollectJoin(tables, conditions);
            Expect("SET");
            var assignments = new List<(string? Qualifier, string Column, string Value)>();
            do
            {
                var first = Next();
                string? qualifier = null;
                var column = first.Text;
                if (AcceptSymbol(".") || AcceptSymbol("!"))
                {
                    qualifier = first.Text;
                    column = Next().Text;
                }

                ExpectSymbol("=");
                assignments.Add((qualifier, column, Expression()));
            }
            while (AcceptSymbol(","));

            string? where = Accept("WHERE") ? Expression() : null;
            var target = tables[0];
            if (assignments.FirstOrDefault(a => a.Qualifier is not null).Qualifier is { } qualified)
            {
                target = tables.FirstOrDefault(t => string.Equals(t.Alias ?? t.Name, qualified, StringComparison.OrdinalIgnoreCase) || string.Equals(t.Name, qualified, StringComparison.OrdinalIgnoreCase), target);
            }

            var sql = new StringBuilder("UPDATE ").Append(Quote(target.Name));
            if (target.Alias is not null)
            {
                sql.Append(" AS ").Append(Quote(target.Alias));
            }

            sql.Append(" SET ").Append(string.Join(", ", assignments.Select(a => Quote(a.Column) + " = " + a.Value)));
            var others = tables.Where(t => t != target).ToList();
            if (others.Count > 0)
            {
                sql.Append(" FROM ").Append(string.Join(", ", others.Select(t => Quote(t.Name) + (t.Alias is null ? string.Empty : " AS " + Quote(t.Alias)))));
            }

            var filters = conditions.Concat(where is null ? [] : [where]).ToList();
            if (filters.Count > 0)
            {
                sql.Append(" WHERE ").Append(string.Join(" AND ", filters.Select(f => "(" + f + ")")));
            }

            return new TranslatedStatement(QueryKind.Update, sql.ToString(), target.Name);
        }

        /// <summary>The tables and ON conditions of a join chain (for UPDATE/DELETE, where SQLite has no joins of its own).</summary>
        private void CollectJoin(List<(string Name, string? Alias)> tables, List<string> conditions)
        {
            if (AcceptSymbol("("))
            {
                CollectJoin(tables, conditions);
                ExpectSymbol(")");
            }
            else
            {
                var name = Next().Text;
                string? alias = null;
                if (Accept("AS") || Current.Kind is TokenKind.Name or TokenKind.QuotedName && !Reserved.Contains(Current.Text))
                {
                    alias = Next().Text;
                }

                tables.Add((name, alias));
            }

            while (Current.Is("INNER") || Current.Is("LEFT") || Current.Is("RIGHT"))
            {
                _at++;
                Accept("OUTER");
                Expect("JOIN");
                CollectJoin(tables, conditions);
                Expect("ON");
                conditions.Add(Expression());
            }
        }

        private TranslatedStatement Delete()
        {
            string? qualifier = null;
            if (!Current.Is("FROM"))
            {
                if (AcceptSymbol("*"))
                {
                    // DELETE * FROM t
                }
                else
                {
                    qualifier = Next().Text;
                    if (AcceptSymbol(".") || AcceptSymbol("!"))
                    {
                        Next();
                    }

                    while (AcceptSymbol(","))
                    {
                        Next();
                        if (AcceptSymbol(".") || AcceptSymbol("!"))
                        {
                            Next();
                        }
                    }
                }
            }

            Expect("FROM");
            var start = _at;
            var tables = new List<(string Name, string? Alias)>();
            var conditions = new List<string>();
            CollectJoin(tables, conditions);
            string? where = Accept("WHERE") ? Expression() : null;
            var target = tables.FirstOrDefault(t => qualifier is not null && (string.Equals(t.Alias, qualifier, StringComparison.OrdinalIgnoreCase) || string.Equals(t.Name, qualifier, StringComparison.OrdinalIgnoreCase)), tables[0]);
            if (tables.Count == 1)
            {
                var single = "DELETE FROM " + Quote(target.Name) + (target.Alias is null ? string.Empty : " AS " + Quote(target.Alias)) + (where is null ? string.Empty : " WHERE " + where);
                return new TranslatedStatement(QueryKind.Delete, single, target.Name);
            }

            // a join: the rows of the target that the join finds
            _at = start;
            var join = FromList();
            Accept("WHERE");
            var reference = Quote(target.Alias ?? target.Name);
            var sql = $"DELETE FROM {Quote(target.Name)} WHERE rowid IN (SELECT {reference}.rowid FROM {join}{(where is null ? string.Empty : " WHERE " + where)})";
            if (where is not null)
            {
                Expression();
            }

            return new TranslatedStatement(QueryKind.Delete, sql, target.Name);
        }

        // ---------------------------------------------------------------- expressions

        private List<string> ExpressionList()
        {
            var items = new List<string> { Expression() };
            while (AcceptSymbol(","))
            {
                items.Add(Expression());
            }

            return items;
        }

        public string Expression() => Imp();

        private string Imp()
        {
            var left = Eqv();
            while (Accept("IMP"))
            {
                left = $"(({left}) = 0 OR ({Eqv()}) <> 0)";
            }

            return left;
        }

        private string Eqv()
        {
            var left = Xor();
            while (Accept("EQV"))
            {
                left = $"((({left}) <> 0) = (({Xor()}) <> 0))";
            }

            return left;
        }

        private string Xor()
        {
            var left = Or();
            while (Accept("XOR"))
            {
                left = $"((({left}) <> 0) <> (({Or()}) <> 0))";
            }

            return left;
        }

        private string Or()
        {
            var left = And();
            while (Accept("OR"))
            {
                left = $"({left} OR {And()})";
            }

            return left;
        }

        private string And()
        {
            var left = Not();
            while (Accept("AND"))
            {
                left = $"({left} AND {Not()})";
            }

            return left;
        }

        private string Not()
        {
            if (Accept("NOT"))
            {
                return $"(NOT {Not()})";
            }

            return Comparison();
        }

        private string Comparison()
        {
            var left = Concatenation();
            while (true)
            {
                if (Current.Kind == TokenKind.Symbol && Current.Text is "=" or "<>" or "<" or ">" or "<=" or ">=")
                {
                    var op = Next().Text;
                    left = $"({left} {op} {Concatenation()} COLLATE THIX)";
                    continue;
                }

                var negated = false;
                var mark = _at;
                if (Accept("NOT"))
                {
                    negated = true;
                }

                if (Accept("LIKE") || Accept("ALIKE"))
                {
                    left = $"({left} {(negated ? "NOT " : string.Empty)}LIKE {Concatenation()})";
                    continue;
                }

                if (Accept("BETWEEN"))
                {
                    var low = Concatenation();
                    Expect("AND");
                    var high = Concatenation();
                    left = $"({left} {(negated ? "NOT " : string.Empty)}BETWEEN {low} AND {high})";
                    continue;
                }

                if (Accept("IN"))
                {
                    ExpectSymbol("(");
                    if (Current.Is("SELECT"))
                    {
                        var select = SelectStatementInner();
                        ExpectSymbol(")");
                        left = $"({left} {(negated ? "NOT " : string.Empty)}IN ({select}))";
                    }
                    else
                    {
                        var items = ExpressionList();
                        ExpectSymbol(")");
                        left = $"({left} COLLATE THIX {(negated ? "NOT " : string.Empty)}IN ({string.Join(", ", items)}))";
                    }

                    continue;
                }

                if (negated)
                {
                    _at = mark;
                }

                if (Accept("IS"))
                {
                    var not = Accept("NOT");
                    Expect("NULL");
                    left = $"({left} IS {(not ? "NOT " : string.Empty)}NULL)";
                    continue;
                }

                return left;
            }
        }

        private string Concatenation()
        {
            var left = Additive();
            while (AcceptSymbol("&"))
            {
                left = $"access_concat({left}, {Additive()})";
            }

            return left;
        }

        private string Additive()
        {
            var leftStart = _at;
            var left = Modulo();
            var leftIsText = _at - leftStart == 1 && _tokens[leftStart].Kind == TokenKind.String;
            while (Current.IsSymbol("+") || Current.IsSymbol("-"))
            {
                var op = Next().Text;
                var rightStart = _at;
                var right = Modulo();
                var rightIsText = _at - rightStart == 1 && _tokens[rightStart].Kind == TokenKind.String;
                // "+" between texts joins them (and keeps Null as Null) like Access
                left = op == "+" && (leftIsText || rightIsText) ? $"({left} || {right})" : $"({left} {op} {right})";
                leftIsText = false;
            }

            return left;
        }

        private string Modulo()
        {
            var left = IntegerDivision();
            while (Accept("MOD"))
            {
                left = $"access_mod({left}, {IntegerDivision()})";
            }

            return left;
        }

        private string IntegerDivision()
        {
            var left = Multiplicative();
            while (AcceptSymbol("\\"))
            {
                left = $"access_intdiv({left}, {Multiplicative()})";
            }

            return left;
        }

        private string Multiplicative()
        {
            var left = Negation();
            while (Current.IsSymbol("*") || Current.IsSymbol("/"))
            {
                var op = Next().Text;
                var right = Negation();
                left = op == "/" ? $"(CAST({left} AS REAL) / {right})" : $"({left} * {right})";
            }

            return left;
        }

        private string Negation()
        {
            if (AcceptSymbol("-"))
            {
                return $"(- {Negation()})";
            }

            if (AcceptSymbol("+"))
            {
                return Negation();
            }

            return Power();
        }

        private string Power()
        {
            var left = Primary();
            while (AcceptSymbol("^"))
            {
                left = $"access_pow({left}, {Primary()})";
            }

            return left;
        }

        private string Primary()
        {
            var token = Current;
            switch (token.Kind)
            {
                case TokenKind.Number:
                    _at++;
                    return token.Text.StartsWith('.') ? "0" + token.Text : token.Text;
                case TokenKind.String:
                    _at++;
                    return SqliteSchema.Literal(token.Text);
                case TokenKind.Date:
                    _at++;
                    return DateLiteral(token.Text).ToString("R", CultureInfo.InvariantCulture);
                case TokenKind.Symbol when token.Text == "(":
                    _at++;
                    if (Current.Is("SELECT"))
                    {
                        var select = SelectStatementInner();
                        ExpectSymbol(")");
                        return "(" + select + ")";
                    }

                    var inner = Expression();
                    ExpectSymbol(")");
                    return "(" + inner + ")";
                case TokenKind.Name when token.Is("NULL"):
                    _at++;
                    return "NULL";
                case TokenKind.Name when token.Is("TRUE") || token.Is("YES") || token.Is("ON") && !Peek().IsSymbol("("):
                    _at++;
                    return "1";
                case TokenKind.Name when token.Is("FALSE") || token.Is("NO") || token.Is("OFF"):
                    _at++;
                    return "0";
                case TokenKind.Name when token.Is("EXISTS"):
                    _at++;
                    ExpectSymbol("(");
                    var exists = SelectStatementInner();
                    ExpectSymbol(")");
                    return "EXISTS (" + exists + ")";
                case TokenKind.Name or TokenKind.QuotedName:
                    if (token.Kind == TokenKind.Name && Peek().IsSymbol("("))
                    {
                        return Call();
                    }

                    if (token.Kind == TokenKind.Name && Reserved.Contains(token.Text))
                    {
                        throw Error(T("Ausdruck erwartet", "expression expected"));
                    }

                    return Name();
                default:
                    throw Error(T("Ausdruck erwartet", "expression expected"));
            }
        }

        private string Name()
        {
            var parts = new List<string> { Next().Text };
            while ((Current.IsSymbol(".") || Current.IsSymbol("!")) && Peek().Kind is TokenKind.Name or TokenKind.QuotedName)
            {
                _at++;
                parts.Add(Next().Text);
            }

            var full = string.Join("!", parts);
            if (_raw is not null && _raw.TryGetValue(full, out var raw))
            {
                return raw;
            }

            if (_parameters is not null && (_parameters.TryGetValue(full, out var value) || _parameters.TryGetValue(string.Join(".", parts), out value)))
            {
                return Literal(value);
            }

            return string.Join(".", parts.Select(Quote));
        }

        private string Call()
        {
            var name = Next().Text;
            ExpectSymbol("(");
            var lower = name.ToLowerInvariant();
            if (SqliteAggregates.Contains(lower) || AccessAggregates.Contains(lower))
            {
                var function = SqliteAggregates.Contains(lower) ? lower : "access_" + lower;
                if (AcceptSymbol("*"))
                {
                    ExpectSymbol(")");
                    return function == "count" ? "count(*)" : throw Error(T("* ist nur in Count(*) erlaubt", "* is allowed only in Count(*)"));
                }

                var distinct = Accept("DISTINCT") ? "DISTINCT " : string.Empty;
                var argument = Expression();
                ExpectSymbol(")");
                return $"{function}({distinct}{argument})";
            }

            var arguments = Current.IsSymbol(")") ? [] : ExpressionList();
            ExpectSymbol(")");
            switch (lower)
            {
                case "iif":
                    if (arguments.Count != 3)
                    {
                        throw new AccessSqlException(T("Falsche Anzahl an Argumenten für IIf: drei erwartet.", "Wrong number of arguments for IIf: three expected."));
                    }

                    return $"(CASE WHEN {arguments[0]} THEN {arguments[1]} ELSE {arguments[2]} END)";
                case "switch":
                    if (arguments.Count < 2 || arguments.Count % 2 != 0)
                    {
                        throw new AccessSqlException(T("Switch erwartet Paare aus Bedingung und Wert.", "Switch expects pairs of condition and value."));
                    }

                    var cases = new StringBuilder("(CASE");
                    for (var index = 0; index < arguments.Count; index += 2)
                    {
                        cases.Append(" WHEN ").Append(arguments[index]).Append(" THEN ").Append(arguments[index + 1]);
                    }

                    return cases.Append(" END)").ToString();
                case "choose":
                    var choose = new StringBuilder($"(CASE CAST({arguments[0]} AS INTEGER)");
                    for (var index = 1; index < arguments.Count; index++)
                    {
                        choose.Append(" WHEN ").Append(index.ToString(CultureInfo.InvariantCulture)).Append(" THEN ").Append(arguments[index]);
                    }

                    return choose.Append(" END)").ToString();
                case "nz" when arguments.Count == 2:
                    return $"coalesce({arguments[0]}, {arguments[1]})";
                case "dlookup" or "dcount" or "dsum" or "davg" or "dmin" or "dmax" or "dfirst" or "dlast":
                    return Domain(lower, arguments);
                case "pow" or "mod" or "intdiv" or "concat":
                    return $"access_{lower}({string.Join(", ", arguments)})";
            }

            if (!KnownFunctions.Contains(lower))
            {
                throw new AccessSqlException(T($"Undefinierte Funktion „{name}“ in Ausdruck.", $"Undefined function “{name}” in expression."));
            }

            return $"access_{lower}({string.Join(", ", arguments)})";
        }

        /// <summary>DLookup("Feld", "Tabelle", "Kriterium") with fixed texts: a subquery.</summary>
        private static string Domain(string function, List<string> arguments)
        {
            if (arguments.Count is < 2 or > 3 || arguments.Any(a => !a.StartsWith('\'')))
            {
                throw new AccessSqlException(T($"{function} versteht ThixData nur mit festen Texten als Argumenten (z. B. DLookup(\"[Preis]\"; \"Artikel\"; \"[Nr]=5\")).", $"ThixData understands {function} only with fixed texts as arguments (for example DLookup(\"[Preis]\"; \"Artikel\"; \"[Nr]=5\"))."));
            }

            static string Unquote(string literal) => literal[1..^1].Replace("''", "'", StringComparison.Ordinal);
            var expression = new Parser(Unquote(arguments[0]), null, null).Expression();
            var domain = Unquote(arguments[1]);
            var where = arguments.Count == 3 ? " WHERE " + new Parser(Unquote(arguments[2]), null, null).Expression() : string.Empty;
            var select = function switch
            {
                "dcount" => $"count({expression})",
                "dsum" => $"sum({expression})",
                "davg" => $"avg({expression})",
                "dmin" => $"min({expression})",
                "dmax" => $"max({expression})",
                "dlast" => $"access_last({expression})",
                "dfirst" => $"access_first({expression})",
                _ => expression,
            };
            var from = domain.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) ? "(" + new Parser(domain, null, null).SelectStatementInner() + ")" : Quote(domain.Trim('[', ']'));
            return $"(SELECT {select} FROM {from}{where}{(function == "dlookup" ? " LIMIT 1" : string.Empty)})";
        }
    }
}
