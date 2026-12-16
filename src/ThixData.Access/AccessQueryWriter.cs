using System.Text;

namespace ThixData.Access;

/// <summary>Access SQL that cannot become a saved query of an Access file (the message is German and names what is wrong).</summary>
public sealed class AccessQueryException(string message) : FormatException(message);

/// <summary>
/// A saved query's Access SQL as the attribute rows of MSysQueries – the way Jet 4.0 stores the SQL it is given (tests/ThixData.Core.Tests/Fixtures/
/// jet4-queries.mdb holds Jet's own rows for every shape, and the tests hold this writer to them):
/// <list type="bullet">
/// <item>every query starts with the rows 0 and 255; a selection has no type row (1), the others name their kind in its flag and the target table in Name1;</item>
/// <item>expressions are the text as written (trimmed, line breaks kept), names lose their brackets, aliases go into Name2 (tables) / Name1 (columns);</item>
/// <item>the flag row (3) holds * (1), DISTINCT (2), OWNERACCESS (4), DISTINCTROW (8), TOP (16, the number in Name1) and PERCENT (32);</item>
/// <item>an ON condition is a row per AND part (one pair of parentheses around all of it keeps it one row), naming the table of the join's left and right
/// side the part refers to – Jet refuses a part that does not refer to both sides, so does this;</item>
/// <item>a union is its last UNION: the text before it and the text after it as two table rows, the flag says UNION (3) or UNION ALL (1);</item>
/// <item>a crosstab's pivot is a column and a group with flag 1, the row headings have flag 2;</item>
/// <item>"Order" numbers the rows of one attribute from 1.</item>
/// </list>
/// </summary>
internal static class AccessQueryWriter
{
    /// <summary>The object flags of MSysObjects for a query of the type (a hidden query adds 8).</summary>
    public static int ObjectFlags(AccessQueryType type) => type switch
    {
        AccessQueryType.Crosstab => 16,
        AccessQueryType.Delete => 32,
        AccessQueryType.Update => 48,
        AccessQueryType.Append => 64,
        AccessQueryType.MakeTable => 80,
        AccessQueryType.DataDefinition => 96,
        AccessQueryType.PassThrough => 112,
        AccessQueryType.Union => 128,
        _ => 0,
    };

    /// <summary>The type and the MSysQueries rows of <paramref name="sql"/> (without object id); throws <see cref="AccessQueryException"/>.</summary>
    public static (AccessQueryType Type, List<QueryRow> Rows) Rows(string sql) => new Parser(sql).Parse();

    /// <summary>What is wrong with <paramref name="sql"/> as a saved query of an Access file (German), or null when it can be written.</summary>
    public static string? Problem(string sql)
    {
        try
        {
            _ = Rows(sql);
            return null;
        }
        catch (AccessQueryException exception)
        {
            return exception.Message;
        }
    }

    /// <summary>
    /// True when an ON condition written as <paramref name="condition"/> would not stay the one row it is (an AND outside parentheses splits it,
    /// parentheses around all of it are dropped) – the reader puts it in parentheses then.
    /// </summary>
    internal static bool SplitsAtAnd(string condition)
    {
        try
        {
            return new Parser(condition).ChangesAsCondition();
        }
        catch (AccessQueryException)
        {
            return false;
        }
    }

    /// <summary>A name as SQL has it, without its brackets.</summary>
    internal static string Unbracket(string text) => text.Length >= 2 && text[0] == '[' && text[^1] == ']' ? text[1..^1] : text;

    private enum TokenKind
    {
        Word,
        Bracket,
        String,
        Date,
        Number,
        Symbol,
        Open,
        Close,
        Comma,
        Semicolon,
    }

    /// <summary>A token of the SQL; <see cref="Depth"/> is the depth of parentheses it stands in (a parenthesis has the depth outside it).</summary>
    private readonly record struct Token(TokenKind Kind, int Start, int End, int Depth);

    /// <summary>A table of FROM, or a join of two of them.</summary>
    private abstract class Source;

    private sealed class TableSource(string? name, string? alias, string? expression) : Source
    {
        public string? Name { get; } = name;

        public string? Alias { get; } = alias;

        public string? Expression { get; } = expression;

        public string Key => Alias ?? Name ?? string.Empty;
    }

    private sealed class JoinSource(Source left, Source right, short kind, int conditionFrom, int conditionTo) : Source
    {
        public Source Left { get; } = left;

        public Source Right { get; } = right;

        public short Kind { get; } = kind;

        public int ConditionFrom { get; } = conditionFrom;

        public int ConditionTo { get; } = conditionTo;
    }

    private sealed class Parser
    {
        private static readonly HashSet<string> NotAnAlias = new(StringComparer.OrdinalIgnoreCase)
        {
            "INNER", "LEFT", "RIGHT", "OUTER", "FULL", "JOIN", "ON", "WHERE", "GROUP", "HAVING", "ORDER", "IN", "WITH", "PIVOT", "SET", "UNION", "INTO", "FROM",
        };

        private readonly string _sql;
        private readonly List<Token> _tokens;
        private readonly List<QueryRow> _rows = [];
        private readonly Dictionary<byte, int> _counters = [];

        public Parser(string sql)
        {
            _sql = sql;
            _tokens = Tokenize(sql);
        }

        public bool ChangesAsCondition()
        {
            if (_tokens.Count == 0)
            {
                return false;
            }

            var parts = Conditions(0, _tokens.Count);
            return parts.Count != 1 || parts[0] != (0, _tokens.Count);
        }

        public (AccessQueryType Type, List<QueryRow> Rows) Parse()
        {
            var end = _tokens.Count;
            while (end > 0 && _tokens[end - 1].Kind == TokenKind.Semicolon && _tokens[end - 1].Depth == 0)
            {
                end--;
            }

            var start = 0;
            if (Is(0, end, "PARAMETERS"))
            {
                var semicolon = Find(1, end, t => t.Kind == TokenKind.Semicolon);
                if (semicolon < 0)
                {
                    throw new AccessQueryException(T("Nach PARAMETERS fehlt das Semikolon vor der Abfrage.", "The semicolon before the query is missing after PARAMETERS."));
                }

                Parameters(1, semicolon);
                start = semicolon + 1;
            }

            if (start >= end)
            {
                throw new AccessQueryException(T("Die Abfrage ist leer.", "The query is empty."));
            }

            if (Find(start, end, t => t.Kind == TokenKind.Semicolon && t.Depth == 0) >= 0)
            {
                throw new AccessQueryException(T("Eine Abfrage kann nur eine SQL-Anweisung enthalten.", "A query can contain only one SQL statement."));
            }

            AccessQueryType type;
            if (Is(start, end, "CREATE") || Is(start, end, "ALTER") || Is(start, end, "DROP"))
            {
                type = AccessQueryType.DataDefinition;
                Add(AccessQueries.TypeAttribute, _sql[_tokens[start].Start..].Trim(), 7);
            }
            else if (Is(start, end, "TRANSFORM"))
            {
                type = AccessQueryType.Crosstab;
                Crosstab(start, end);
            }
            else if (FindLastWord(start, end, "UNION") >= 0)
            {
                type = AccessQueryType.Union;
                Union(start, end);
            }
            else if (Is(start, end, "SELECT"))
            {
                type = Select(start, end, SelectMode.Select, null);
            }
            else if (Is(start, end, "INSERT"))
            {
                type = AccessQueryType.Append;
                Append(start, end);
            }
            else if (Is(start, end, "UPDATE"))
            {
                type = AccessQueryType.Update;
                Update(start, end);
            }
            else if (Is(start, end, "DELETE"))
            {
                type = AccessQueryType.Delete;
                Delete(start, end);
            }
            else
            {
                throw new AccessQueryException(T($"„{Text(start, start + 1)}“ ist keine Abfrage, die Access speichern kann (SELECT, TRANSFORM, INSERT INTO, UPDATE, DELETE, UNION oder eine Datendefinition).", $"“{Text(start, start + 1)}” is not a query Access can store (SELECT, TRANSFORM, INSERT INTO, UPDATE, DELETE, UNION or a data definition)."));
            }

            var rows = new List<QueryRow>
            {
                new(0, null, 0, null, null, 1, null),
                new(255, null, null, null, null, 1, null),
            };
            rows.AddRange(_rows.OrderBy(r => r.Attribute));
            return (type, rows);
        }

        // ---------------------------------------------------------------------------------------------------- statements

        private enum SelectMode
        {
            Select,
            Crosstab,
            Append,
        }

        /// <summary>SELECT … [INTO …] [FROM …] [WHERE …] [GROUP BY …] [HAVING …] [ORDER BY …] [WITH OWNERACCESS OPTION] (a make-table query with INTO).</summary>
        private AccessQueryType Select(int from, int to, SelectMode mode, List<string?>? targets)
        {
            var at = from + 1;
            short flags = 0;
            string? top = null;
            if (Is(at, to, "ALL"))
            {
                at++;
            }
            else if (Is(at, to, "DISTINCT"))
            {
                flags |= 2;
                at++;
            }
            else if (Is(at, to, "DISTINCTROW"))
            {
                flags |= 8;
                at++;
            }

            if (Is(at, to, "TOP"))
            {
                if (at + 1 >= to || _tokens[at + 1].Kind != TokenKind.Number)
                {
                    throw new AccessQueryException(T("Nach TOP fehlt die Anzahl.", "The number is missing after TOP."));
                }

                flags |= 16;
                top = Text(at + 1, at + 2);
                at += 2;
                if (Is(at, to, "PERCENT"))
                {
                    flags |= 32;
                    at++;
                }
            }

            var depth = _tokens[from].Depth;
            int Clause(string word, int after) => FindWord(after, to, depth, word);
            var into = Clause("INTO", at);
            var fromClause = Clause("FROM", at);
            var where = Clause("WHERE", at);
            var group = FindPair(at, to, depth, "GROUP", "BY");
            var having = Clause("HAVING", at);
            var order = FindPair(at, to, depth, "ORDER", "BY");
            var with = FindPair(at, to, depth, "WITH", "OWNERACCESS");
            int Next(int index) => new[] { into, fromClause, where, group, having, order, with, to }.Where(i => i > index).DefaultIfEmpty(to).Min();

            var listEnd = Next(at - 1);
            if (listEnd <= at)
            {
                throw new AccessQueryException(T("Nach SELECT fehlen die Felder.", "The fields are missing after SELECT."));
            }

            var items = Split(at, listEnd);
            if (targets is { Count: > 0 } && targets.Count != items.Count)
            {
                throw new AccessQueryException(T("INSERT INTO nennt eine andere Anzahl Felder als die Abfrage liefert.", "INSERT INTO names a different number of fields than the query returns."));
            }

            for (var index = 0; index < items.Count; index++)
            {
                var (itemFrom, itemTo) = items[index];
                if (itemTo - itemFrom == 1 && IsSymbol(itemFrom, "*"))
                {
                    flags |= 1;
                    continue;
                }

                var (expression, alias) = Aliased(itemFrom, itemTo);
                switch (mode)
                {
                    case SelectMode.Crosstab:
                        Add(AccessQueries.ColumnAttribute, expression, 2, alias);
                        break;
                    case SelectMode.Append when targets is { Count: > 0 }:
                        Add(AccessQueries.ColumnAttribute, expression, 0, alias, targets[index]);
                        break;
                    case SelectMode.Append:
                        // without a list of fields, the column is the target's field of its name
                        Add(AccessQueries.ColumnAttribute, expression, 0, alias ?? ImplicitName(itemFrom, itemTo));
                        break;
                    default:
                        Add(AccessQueries.ColumnAttribute, expression, 0, alias);
                        break;
                }
            }

            var type = AccessQueryType.Select;
            if (into >= 0)
            {
                if (mode != SelectMode.Select)
                {
                    throw new AccessQueryException(T("INTO gehört nur in eine Tabellenerstellungsabfrage.", "INTO belongs only in a make-table query."));
                }

                var intoEnd = Next(into);
                if (intoEnd != into + 2 || !IsName(into + 1))
                {
                    throw new AccessQueryException(T("Nach INTO steht der Name der neuen Tabelle (eine andere Datenbank mit IN kann ThixData nicht speichern).", "INTO is followed by the name of the new table (ThixData can’t store another database with IN)."));
                }

                type = AccessQueryType.MakeTable;
                Add(AccessQueries.TypeAttribute, null, 2, Unbracket(Text(into + 1, into + 2)));
            }

            if (fromClause >= 0)
            {
                From(fromClause + 1, Next(fromClause));
            }

            if (where >= 0)
            {
                Add(AccessQueries.WhereAttribute, Expression(where + 1, Next(where), "WHERE"), null);
            }

            if (group >= 0)
            {
                foreach (var (itemFrom, itemTo) in Split(group + 2, Next(group)))
                {
                    Add(AccessQueries.GroupAttribute, Text(itemFrom, itemTo), (short)(mode == SelectMode.Crosstab ? 2 : 0));
                }
            }

            if (having >= 0)
            {
                Add(AccessQueries.HavingAttribute, Expression(having + 1, Next(having), "HAVING"), null);
            }

            if (order >= 0)
            {
                OrderBy(order + 2, Next(order));
            }

            if (with >= 0)
            {
                if (with + 3 != to || !Is(with + 2, to, "OPTION"))
                {
                    throw new AccessQueryException(T("Nach WITH OWNERACCESS folgt OPTION – und danach nichts mehr.", "WITH OWNERACCESS is followed by OPTION – and nothing after it."));
                }

                flags |= 4;
            }

            if (flags != 0)
            {
                Add(AccessQueries.FlagAttribute, null, flags, top);
            }

            return type;
        }

        private void OrderBy(int from, int to)
        {
            foreach (var (itemFrom, itemTo) in Split(from, to))
            {
                var last = itemTo - 1;
                var descending = Is(last, itemTo, "DESC");
                var expressionTo = descending || Is(last, itemTo, "ASC") ? last : itemTo;
                if (expressionTo <= itemFrom)
                {
                    throw new AccessQueryException(T("ORDER BY nennt kein Feld.", "ORDER BY names no field."));
                }

                Add(AccessQueries.OrderAttribute, Text(itemFrom, expressionTo), null, descending ? "d" : null);
            }
        }

        /// <summary>TRANSFORM value SELECT … PIVOT pivot [IN (…)]: the value is a column (flag 0), the pivot a group and a column (flag 1).</summary>
        private void Crosstab(int from, int to)
        {
            var depth = _tokens[from].Depth;
            var select = FindWord(from + 1, to, depth, "SELECT");
            var pivot = FindWord(from + 1, to, depth, "PIVOT");
            if (select < 0 || pivot < 0 || pivot < select || select == from + 1)
            {
                throw new AccessQueryException(T("Eine Kreuztabelle braucht TRANSFORM …, SELECT … und PIVOT ….", "A crosstab query needs TRANSFORM …, SELECT … and PIVOT …."));
            }

            Add(AccessQueries.TypeAttribute, null, 6);
            var (value, alias) = Aliased(from + 1, select);
            Add(AccessQueries.ColumnAttribute, value, 0, alias);
            Select(select, pivot, SelectMode.Crosstab, null);
            if (pivot + 1 >= to)
            {
                throw new AccessQueryException(T("Nach PIVOT fehlt das Feld.", "The field is missing after PIVOT."));
            }

            var inList = FindWord(pivot + 1, to, depth, "IN");
            Add(AccessQueries.GroupAttribute, Text(pivot + 1, inList > pivot + 1 ? inList : to), 1);
            Add(AccessQueries.ColumnAttribute, Text(pivot + 1, to), 1);
        }

        /// <summary>… UNION [ALL] …: the text before the last UNION and the one after it (up to ORDER BY) as the two "tables".</summary>
        private void Union(int from, int to)
        {
            var union = FindLastWord(from, to, "UNION");
            var right = union + 1;
            var all = Is(right, to, "ALL");
            if (all)
            {
                right++;
            }

            var order = FindPair(right, to, _tokens[from].Depth, "ORDER", "BY");
            var rightTo = order >= 0 ? order : to;
            if (union == from || rightTo <= right)
            {
                throw new AccessQueryException(T("Vor und nach UNION steht je eine Abfrage.", "UNION needs a query before and after it."));
            }

            Add(AccessQueries.TypeAttribute, null, 9);
            Add(AccessQueries.TableAttribute, _sql[_tokens[from].Start.._tokens[union].Start], null, null, "X7YZ_____1");
            Add(AccessQueries.TableAttribute, Text(right, rightTo), null, null, "X7YZ_____2");
            if (order >= 0)
            {
                OrderBy(order + 2, to);
            }

            Add(AccessQueries.FlagAttribute, null, (short)(all ? 1 : 3));
        }

        /// <summary>INSERT INTO table [(fields)] SELECT … | VALUES (…).</summary>
        private void Append(int from, int to)
        {
            if (!Is(from + 1, to, "INTO") || !IsName(from + 2))
            {
                throw new AccessQueryException(T("Eine Anfügeabfrage beginnt mit INSERT INTO und dem Namen der Tabelle.", "An append query starts with INSERT INTO and the name of the table."));
            }

            var target = Unbracket(Text(from + 2, from + 3));
            var at = from + 3;
            if (Is(at, to, "IN"))
            {
                throw new AccessQueryException(T("Anfügen an eine Tabelle einer anderen Datenbank (IN) kann ThixData nicht speichern.", "ThixData can’t store appending to a table of another database (IN)."));
            }

            List<string?>? fields = null;
            if (at < to && _tokens[at].Kind == TokenKind.Open && !Is(at + 1, to, "SELECT"))
            {
                var close = Match(at);
                fields = Split(at + 1, close).Select(f => (string?)Unbracket(Text(f.From, f.To))).ToList();
                at = close + 1;
            }

            Add(AccessQueries.TypeAttribute, null, 3, target);
            if (Is(at, to, "VALUES"))
            {
                if (at + 1 >= to || _tokens[at + 1].Kind != TokenKind.Open || Match(at + 1) != to - 1)
                {
                    throw new AccessQueryException(T("Nach VALUES stehen die Werte in Klammern.", "VALUES is followed by the values in parentheses."));
                }

                var values = Split(at + 2, to - 1);
                if (fields is not null && fields.Count != values.Count)
                {
                    throw new AccessQueryException(T("INSERT INTO nennt eine andere Anzahl Felder als Werte.", "INSERT INTO names a different number of fields than values."));
                }

                for (var index = 0; index < values.Count; index++)
                {
                    Add(AccessQueries.ColumnAttribute, Text(values[index].From, values[index].To), -32768, null, fields?[index]);
                }

                return;
            }

            var select = at < to && _tokens[at].Kind == TokenKind.Open && Is(at + 1, to, "SELECT") && Match(at) == to - 1 ? at + 1 : at;
            if (!Is(select, to, "SELECT"))
            {
                throw new AccessQueryException(T("Nach INSERT INTO folgt SELECT … oder VALUES (…).", "INSERT INTO is followed by SELECT … or VALUES (…)."));
            }

            Select(select, select == at ? to : to - 1, SelectMode.Append, fields);
        }

        /// <summary>UPDATE tables SET field = value, … [WHERE …].</summary>
        private void Update(int from, int to)
        {
            var at = from + 1;
            short flags = 0;
            if (Is(at, to, "DISTINCTROW"))
            {
                flags = 8;
                at++;
            }

            var depth = _tokens[from].Depth;
            var set = FindWord(at, to, depth, "SET");
            if (set < 0 || set == at)
            {
                throw new AccessQueryException(T("Eine Aktualisierungsabfrage lautet UPDATE Tabelle SET Feld = Wert.", "An update query reads UPDATE Table SET Field = Value."));
            }

            var where = FindWord(set, to, depth, "WHERE");
            Add(AccessQueries.TypeAttribute, null, 4);
            From(at, set);
            foreach (var (itemFrom, itemTo) in Split(set + 1, where >= 0 ? where : to))
            {
                var equals = Find(itemFrom, itemTo, t => t.Kind == TokenKind.Symbol && t.Depth == _tokens[itemFrom].Depth && t.End - t.Start == 1 && _sql[t.Start] == '=');
                if (equals <= itemFrom || equals + 1 >= itemTo)
                {
                    throw new AccessQueryException(T("Nach SET steht Feld = Wert.", "SET is followed by Field = Value."));
                }

                Add(AccessQueries.ColumnAttribute, Text(equals + 1, itemTo), 0, null, WithoutBrackets(itemFrom, equals));
            }

            if (where >= 0)
            {
                Add(AccessQueries.WhereAttribute, Expression(where + 1, to, "WHERE"), null);
            }

            if (flags != 0)
            {
                Add(AccessQueries.FlagAttribute, null, flags);
            }
        }

        /// <summary>DELETE [DISTINCTROW] [* | Tabelle.* | …] FROM … [WHERE …].</summary>
        private void Delete(int from, int to)
        {
            var at = from + 1;
            short flags = 0;
            if (Is(at, to, "DISTINCTROW"))
            {
                flags |= 8;
                at++;
            }

            var depth = _tokens[from].Depth;
            var fromClause = FindWord(at, to, depth, "FROM");
            if (fromClause < 0)
            {
                throw new AccessQueryException(T("Eine Löschabfrage lautet DELETE … FROM Tabelle.", "A delete query reads DELETE … FROM Table."));
            }

            Add(AccessQueries.TypeAttribute, null, 5);
            if (fromClause - at == 1 && IsSymbol(at, "*"))
            {
                flags |= 1;
            }
            else if (fromClause > at)
            {
                foreach (var (itemFrom, itemTo) in Split(at, fromClause))
                {
                    Add(AccessQueries.ColumnAttribute, Text(itemFrom, itemTo), 0);
                }
            }

            var where = FindWord(fromClause, to, depth, "WHERE");
            From(fromClause + 1, where >= 0 ? where : to);
            if (where >= 0)
            {
                Add(AccessQueries.WhereAttribute, Expression(where + 1, to, "WHERE"), null);
            }

            if (flags != 0)
            {
                Add(AccessQueries.FlagAttribute, null, flags);
            }
        }

        private void Parameters(int from, int to)
        {
            foreach (var (itemFrom, itemTo) in Split(from, to))
            {
                if (!IsName(itemFrom) || itemTo - itemFrom < 2 || _tokens[itemFrom + 1].Kind != TokenKind.Word)
                {
                    throw new AccessQueryException(T("PARAMETERS nennt je Parameter einen Namen und einen Datentyp.", "PARAMETERS names a name and a data type for each parameter."));
                }

                var name = Text(itemFrom, itemFrom + 1);
                var typeName = Text(itemFrom + 1, itemFrom + 2);
                int? size = null;
                var at = itemFrom + 2;
                if (at < itemTo && _tokens[at].Kind == TokenKind.Open)
                {
                    var close = Match(at);
                    if (close != at + 2 || _tokens[at + 1].Kind != TokenKind.Number || !int.TryParse(Text(at + 1, at + 2), out var length))
                    {
                        throw new AccessQueryException(T($"Die Länge des Parameters {name} ist keine Zahl.", $"The length of the parameter {name} is not a number."));
                    }

                    size = length;
                    at = close + 1;
                }

                if (at != itemTo)
                {
                    throw new AccessQueryException(T($"Der Datentyp des Parameters {name} ist unklar.", $"The data type of the parameter {name} is unclear."));
                }

                var type = ParameterType(typeName) ?? throw new AccessQueryException(T($"„{typeName}“ ist kein Datentyp für Parameter.", $"“{typeName}” is not a data type for parameters."));
                if (size is not null && type != 10)
                {
                    throw new AccessQueryException(T($"Nur Text-Parameter haben eine Länge ({name}).", $"Only text parameters have a length ({name})."));
                }

                Add(AccessQueries.ParameterAttribute, null, type, name, extra: type == 10 ? size ?? 0 : null);
            }
        }

        /// <summary>The code Jet stores for a parameter's type (the names and synonyms Jet 4.0 takes), or null.</summary>
        private static short? ParameterType(string name) => name.ToUpperInvariant() switch
        {
            "VALUE" => 0,
            "BIT" or "YESNO" or "LOGICAL" or "LOGICAL1" or "BOOLEAN" => 1,
            "BYTE" or "INTEGER1" or "TINYINT" => 2,
            "SHORT" or "SMALLINT" or "INTEGER2" => 3,
            "LONG" or "INTEGER" or "INT" or "INTEGER4" => 4,
            "CURRENCY" or "MONEY" => 5,
            "IEEESINGLE" or "SINGLE" or "REAL" or "FLOAT4" => 6,
            "IEEEDOUBLE" or "DOUBLE" or "FLOAT" or "FLOAT8" or "NUMBER" => 7,
            "DATETIME" or "DATE" or "TIME" or "TIMESTAMP" => 8,
            "BINARY" or "VARBINARY" => 9,
            "TEXT" or "CHAR" or "VARCHAR" or "STRING" or "ALPHANUMERIC" or "CHARACTER" or "NCHAR" or "NVARCHAR" => 10,
            "LONGBINARY" or "IMAGE" or "GENERAL" or "OLEOBJECT" => 11,
            "MEMO" or "LONGTEXT" or "LONGCHAR" or "NOTE" or "NTEXT" => 12,
            "GUID" or "UNIQUEIDENTIFIER" => 15,
            "DECIMAL" or "NUMERIC" => 16,
            _ => null,
        };

        // ---------------------------------------------------------------------------------------------------- FROM

        /// <summary>FROM's tables (rows 5) and joins (rows 7, the inner ones first), a database of IN (row 4).</summary>
        private void From(int from, int to)
        {
            if (to - from >= 2 && Is(to - 2, to, "IN") && _tokens[to - 1].Kind == TokenKind.String && _tokens[to - 2].Depth == _tokens[from].Depth)
            {
                var path = Text(to - 1, to);
                Add(AccessQueries.RemoteAttribute, null, null, path[1..^1].Replace(path[..1] + path[..1], path[..1], StringComparison.Ordinal));
                to -= 2;
            }

            if (to <= from)
            {
                throw new AccessQueryException(T("Nach FROM fehlt die Tabelle.", "The table is missing after FROM."));
            }

            foreach (var (itemFrom, itemTo) in Split(from, to))
            {
                var at = itemFrom;
                var source = Join(ref at, itemTo);
                if (at != itemTo)
                {
                    throw new AccessQueryException(T($"„{Text(at, itemTo)}“ in FROM ist unklar.", $"“{Text(at, itemTo)}” in FROM is unclear."));
                }

                Tables(source);
                Joins(source);
            }
        }

        private void Tables(Source source)
        {
            switch (source)
            {
                case TableSource table:
                    Add(AccessQueries.TableAttribute, table.Expression, null, table.Name, table.Alias);
                    break;
                case JoinSource join:
                    Tables(join.Left);
                    Tables(join.Right);
                    break;
            }
        }

        private void Joins(Source source)
        {
            if (source is not JoinSource join)
            {
                return;
            }

            Joins(join.Left);
            Joins(join.Right);
            var left = Keys(join.Left);
            var right = Keys(join.Right);
            foreach (var (partFrom, partTo) in Conditions(join.ConditionFrom, join.ConditionTo))
            {
                var qualifiers = Qualifiers(partFrom, partTo);
                var leftKey = qualifiers.FirstOrDefault(q => left.ContainsKey(q));
                var rightKey = qualifiers.FirstOrDefault(q => right.ContainsKey(q));
                if (leftKey is null || rightKey is null)
                {
                    throw new AccessQueryException(T($"Der Verknüpfungsausdruck „{Text(partFrom, partTo)}“ muss sich auf Felder beider Seiten beziehen (Tabelle.Feld).", $"The join expression “{Text(partFrom, partTo)}” must refer to fields of both sides (Table.Field)."));
                }

                Add(AccessQueries.JoinAttribute, Text(partFrom, partTo), join.Kind, left[leftKey], right[rightKey]);
            }
        }

        /// <summary>The tables of a side of a join by the name SQL uses for them (case does not matter), each with that name as written in FROM.</summary>
        private static Dictionary<string, string> Keys(Source source)
        {
            var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void Walk(Source s)
            {
                if (s is TableSource table)
                {
                    keys.TryAdd(table.Key, table.Key);
                }
                else if (s is JoinSource join)
                {
                    Walk(join.Left);
                    Walk(join.Right);
                }
            }

            Walk(source);
            return keys;
        }

        /// <summary>
        /// The rows of an ON condition: parentheses around all of it make one row of what is inside; otherwise each AND part is a row (without its own
        /// parentheses) – unless OR stands outside parentheses, then the condition is one row as written.
        /// </summary>
        private List<(int From, int To)> Conditions(int from, int to)
        {
            if (to <= from)
            {
                throw new AccessQueryException(T("Nach ON fehlt die Bedingung.", "The condition is missing after ON."));
            }

            if (_tokens[from].Kind == TokenKind.Open && Match(from) == to - 1)
            {
                return [(from + 1, to - 1)];
            }

            var depth = _tokens[from].Depth;
            if (FindWord(from, to, depth, "OR") >= 0)
            {
                return [(from, to)];
            }

            var parts = new List<(int From, int To)>();
            var start = from;
            for (var index = from; index <= to; index++)
            {
                if (index < to && !(Is(index, to, "AND") && _tokens[index].Depth == depth))
                {
                    continue;
                }

                if (index == start)
                {
                    throw new AccessQueryException(T("Die Bedingung nach ON ist unvollständig.", "The condition after ON is incomplete."));
                }

                parts.Add(_tokens[start].Kind == TokenKind.Open && Match(start) == index - 1 ? (start + 1, index - 1) : (start, index));
                start = index + 1;
            }

            return parts;
        }

        /// <summary>The tables a condition names (Tabelle.Feld, [Meine Tabelle].[Feld], Tabelle!Feld), in order.</summary>
        private List<string> Qualifiers(int from, int to)
        {
            var names = new List<string>();
            for (var index = from; index + 2 < to + 1 && index + 1 < to; index++)
            {
                if (IsName(index) && (IsSymbol(index + 1, ".") || IsSymbol(index + 1, "!")) && (index == from || !(IsSymbol(index - 1, ".") || IsSymbol(index - 1, "!"))))
                {
                    names.Add(Unbracket(Text(index, index + 1)));
                }
            }

            return names;
        }

        /// <summary>table [JOIN table ON condition]… from <paramref name="at"/> (moved behind it).</summary>
        private Source Join(ref int at, int to)
        {
            var left = Table(ref at, to);
            while (at < to && (Is(at, to, "INNER") || Is(at, to, "LEFT") || Is(at, to, "RIGHT")))
            {
                short kind = Is(at, to, "INNER") ? (short)1 : Is(at, to, "LEFT") ? (short)2 : (short)3;
                at++;
                if (Is(at, to, "OUTER"))
                {
                    at++;
                }

                if (!Is(at, to, "JOIN"))
                {
                    throw new AccessQueryException(T("Nach INNER, LEFT oder RIGHT folgt JOIN.", "INNER, LEFT or RIGHT is followed by JOIN."));
                }

                at++;
                var right = Table(ref at, to);
                if (!Is(at, to, "ON"))
                {
                    throw new AccessQueryException(T("Zu einem JOIN gehört ON mit der Bedingung.", "A JOIN needs ON with the condition."));
                }

                var depth = _tokens[at].Depth;
                at++;
                var condition = at;
                while (at < to && !(_tokens[at].Depth == depth && (Is(at, to, "INNER") || Is(at, to, "LEFT") || Is(at, to, "RIGHT"))))
                {
                    at++;
                }

                left = new JoinSource(left, right, kind, condition, at);
            }

            return left;
        }

        /// <summary>A table (with alias), a subquery in parentheses (or Jet's [SELECT …].) with alias, or joins in parentheses.</summary>
        private Source Table(ref int at, int to)
        {
            if (at >= to)
            {
                throw new AccessQueryException(T("In FROM fehlt eine Tabelle.", "A table is missing in FROM."));
            }

            var token = _tokens[at];
            if (token.Kind == TokenKind.Open)
            {
                var close = Match(at);
                if (close >= to)
                {
                    throw new AccessQueryException(T("In FROM fehlt eine schließende Klammer.", "A closing parenthesis is missing in FROM."));
                }

                if (Is(at + 1, close, "SELECT"))
                {
                    var expression = Text(at + 1, close);
                    at = close + 1;
                    return new TableSource(null, Alias(ref at, to), expression);
                }

                var inner = at + 1;
                var joined = Join(ref inner, close);
                if (inner != close)
                {
                    throw new AccessQueryException(T($"„{Text(inner, close)}“ in FROM ist unklar.", $"“{Text(inner, close)}” in FROM is unclear."));
                }

                at = close + 1;
                return joined;
            }

            if (token.Kind == TokenKind.Bracket && IsSymbol(at + 1, ".") && Unbracket(Text(at, at + 1)).TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                var expression = Unbracket(Text(at, at + 1)).Trim();
                at += 2;
                return new TableSource(null, Alias(ref at, to), expression);
            }

            if (!IsName(at) || (token.Kind == TokenKind.Word && NotAnAlias.Contains(Text(at, at + 1))))
            {
                throw new AccessQueryException(T($"„{Text(at, at + 1)}“ ist kein Tabellenname.", $"“{Text(at, at + 1)}” is not a table name."));
            }

            var name = Unbracket(Text(at, at + 1));
            at++;
            if (IsSymbol(at, "."))
            {
                throw new AccessQueryException(T($"Tabellen anderer Datenbanken ({name}.…) kann ThixData nicht speichern.", $"ThixData can’t store tables of other databases ({name}.…)."));
            }

            return new TableSource(name, Alias(ref at, to), null);
        }

        private string? Alias(ref int at, int to)
        {
            if (Is(at, to, "AS"))
            {
                if (!IsName(at + 1) || at + 1 >= to)
                {
                    throw new AccessQueryException(T("Nach AS fehlt der Name.", "The name is missing after AS."));
                }

                at += 2;
                return Unbracket(Text(at - 1, at));
            }

            if (at < to && (_tokens[at].Kind == TokenKind.Bracket || (_tokens[at].Kind == TokenKind.Word && !NotAnAlias.Contains(Text(at, at + 1)))))
            {
                at++;
                return Unbracket(Text(at - 1, at));
            }

            return null;
        }

        // ---------------------------------------------------------------------------------------------------- pieces

        /// <summary>"expression AS alias" split at its last AS (the alias without brackets).</summary>
        private (string Expression, string? Alias) Aliased(int from, int to)
        {
            var depth = _tokens[from].Depth;
            var @as = -1;
            for (var index = from + 1; index < to - 1; index++)
            {
                if (_tokens[index].Depth == depth && Is(index, to, "AS"))
                {
                    @as = index;
                }
            }

            if (@as < 0)
            {
                return (Text(from, to), null);
            }

            if (@as + 2 != to || !IsName(@as + 1))
            {
                throw new AccessQueryException(T($"Nach AS steht ein Name: „{Text(from, to)}“.", $"AS is followed by a name: “{Text(from, to)}”."));
            }

            return (Text(from, @as), Unbracket(Text(@as + 1, to)));
        }

        /// <summary>The name of a plain field reference (Feld, Tabelle.Feld, [Tabelle].[Feld]) – the field an INSERT without a list fills –, or null.</summary>
        private string? ImplicitName(int from, int to)
        {
            for (var index = from; index < to; index++)
            {
                var even = (index - from) % 2 == 0;
                if (even ? !IsName(index) : !(IsSymbol(index, ".") || IsSymbol(index, "!")))
                {
                    return null;
                }
            }

            return (to - from) % 2 == 1 ? Unbracket(Text(to - 1, to)) : null;
        }

        /// <summary>A field of SET as Jet stores it: the brackets of its parts removed.</summary>
        private string WithoutBrackets(int from, int to)
        {
            var text = new StringBuilder();
            for (var index = from; index < to; index++)
            {
                if (index > from && _tokens[index].Start > _tokens[index - 1].End)
                {
                    text.Append(_sql, _tokens[index - 1].End, _tokens[index].Start - _tokens[index - 1].End);
                }

                text.Append(Unbracket(Text(index, index + 1)));
            }

            return text.ToString();
        }

        private string Expression(int from, int to, string clause) =>
            to > from ? Text(from, to) : throw new AccessQueryException(T($"Nach {clause} fehlt die Bedingung.", $"The condition is missing after {clause}."));

        private void Add(byte attribute, string? expression, short? flag, string? name1 = null, string? name2 = null, int? extra = null)
        {
            var order = _counters[attribute] = _counters.GetValueOrDefault(attribute) + 1;
            _rows.Add(new QueryRow(attribute, expression, flag, name1, name2, order, extra));
        }

        /// <summary>The pieces of a list separated by commas outside parentheses.</summary>
        private List<(int From, int To)> Split(int from, int to)
        {
            var parts = new List<(int From, int To)>();
            if (to <= from)
            {
                return parts;
            }

            var depth = _tokens[from].Depth;
            var start = from;
            for (var index = from; index <= to; index++)
            {
                if (index < to && !(_tokens[index].Kind == TokenKind.Comma && _tokens[index].Depth == depth))
                {
                    continue;
                }

                if (index == start)
                {
                    throw new AccessQueryException(T("In einer Liste steht ein Komma zu viel.", "A list has one comma too many."));
                }

                parts.Add((start, index));
                start = index + 1;
            }

            return parts;
        }

        private string Text(int from, int to) => _sql[_tokens[from].Start.._tokens[to - 1].End];

        private bool Is(int index, int to, string word) =>
            index < to && index < _tokens.Count && _tokens[index].Kind == TokenKind.Word && string.Equals(Text(index, index + 1), word, StringComparison.OrdinalIgnoreCase);

        private bool IsSymbol(int index, string symbol) =>
            index < _tokens.Count && _tokens[index].Kind == TokenKind.Symbol && string.Equals(Text(index, index + 1), symbol, StringComparison.Ordinal);

        private bool IsName(int index) => index < _tokens.Count && _tokens[index].Kind is TokenKind.Word or TokenKind.Bracket;

        private int Find(int from, int to, Func<Token, bool> predicate)
        {
            for (var index = from; index < to; index++)
            {
                if (predicate(_tokens[index]))
                {
                    return index;
                }
            }

            return -1;
        }

        private int FindWord(int from, int to, int depth, string word)
        {
            for (var index = Math.Max(from, 0); index < to; index++)
            {
                if (_tokens[index].Depth == depth && Is(index, to, word))
                {
                    return index;
                }
            }

            return -1;
        }

        private int FindPair(int from, int to, int depth, string first, string second)
        {
            for (var index = from; index < to - 1; index++)
            {
                if (_tokens[index].Depth == depth && Is(index, to, first) && Is(index + 1, to, second))
                {
                    return index;
                }
            }

            return -1;
        }

        private int FindLastWord(int from, int to, string word)
        {
            var depth = _tokens[from].Depth;
            for (var index = to - 1; index > from; index--)
            {
                if (_tokens[index].Depth == depth && Is(index, to, word))
                {
                    return index;
                }
            }

            return -1;
        }

        /// <summary>The closing parenthesis of the one at <paramref name="open"/>.</summary>
        private int Match(int open)
        {
            for (var index = open + 1; index < _tokens.Count; index++)
            {
                if (_tokens[index].Kind == TokenKind.Close && _tokens[index].Depth == _tokens[open].Depth)
                {
                    return index;
                }
            }

            throw new AccessQueryException(T("Eine Klammer wird nicht geschlossen.", "A parenthesis is not closed."));
        }

        private static List<Token> Tokenize(string sql)
        {
            var tokens = new List<Token>();
            var depth = 0;
            var at = 0;
            while (at < sql.Length)
            {
                var c = sql[at];
                if (char.IsWhiteSpace(c))
                {
                    at++;
                    continue;
                }

                var start = at;
                switch (c)
                {
                    case '[':
                        at = sql.IndexOf(']', at + 1);
                        if (at < 0)
                        {
                            throw new AccessQueryException(T("Eine eckige Klammer wird nicht geschlossen.", "A square bracket is not closed."));
                        }

                        tokens.Add(new Token(TokenKind.Bracket, start, ++at, depth));
                        continue;
                    case '\'' or '"':
                        at++;
                        while (true)
                        {
                            if (at >= sql.Length)
                            {
                                throw new AccessQueryException(T("Ein Text in Anführungszeichen wird nicht beendet.", "A text in quotation marks is not ended."));
                            }

                            if (sql[at] == c)
                            {
                                if (at + 1 < sql.Length && sql[at + 1] == c)
                                {
                                    at += 2;
                                    continue;
                                }

                                break;
                            }

                            at++;
                        }

                        tokens.Add(new Token(TokenKind.String, start, ++at, depth));
                        continue;
                    case '#':
                        at = sql.IndexOf('#', at + 1);
                        if (at < 0)
                        {
                            throw new AccessQueryException(T("Ein Datum zwischen # wird nicht beendet.", "A date between # is not ended."));
                        }

                        tokens.Add(new Token(TokenKind.Date, start, ++at, depth));
                        continue;
                    case '(':
                        tokens.Add(new Token(TokenKind.Open, start, ++at, depth++));
                        continue;
                    case ')':
                        if (depth == 0)
                        {
                            throw new AccessQueryException(T("Eine Klammer wird geschlossen, die nie geöffnet wurde.", "A parenthesis is closed that was never opened."));
                        }

                        tokens.Add(new Token(TokenKind.Close, start, ++at, --depth));
                        continue;
                    case ',':
                        tokens.Add(new Token(TokenKind.Comma, start, ++at, depth));
                        continue;
                    case ';':
                        tokens.Add(new Token(TokenKind.Semicolon, start, ++at, depth));
                        continue;
                }

                if (char.IsDigit(c) || (c == '.' && at + 1 < sql.Length && char.IsDigit(sql[at + 1])))
                {
                    while (at < sql.Length && (char.IsDigit(sql[at]) || sql[at] == '.'))
                    {
                        at++;
                    }

                    if (at < sql.Length && (sql[at] is 'e' or 'E') && at + 1 < sql.Length && (char.IsDigit(sql[at + 1]) || (sql[at + 1] is '+' or '-' && at + 2 < sql.Length && char.IsDigit(sql[at + 2]))))
                    {
                        at += 2;
                        while (at < sql.Length && char.IsDigit(sql[at]))
                        {
                            at++;
                        }
                    }

                    tokens.Add(new Token(TokenKind.Number, start, at, depth));
                    continue;
                }

                if (char.IsLetter(c) || c == '_')
                {
                    while (at < sql.Length && (char.IsLetterOrDigit(sql[at]) || sql[at] is '_' or '$'))
                    {
                        at++;
                    }

                    tokens.Add(new Token(TokenKind.Word, start, at, depth));
                    continue;
                }

                at++;
                if ((c == '<' && at < sql.Length && sql[at] is '=' or '>') || (c == '>' && at < sql.Length && sql[at] == '='))
                {
                    at++;
                }

                tokens.Add(new Token(TokenKind.Symbol, start, at, depth));
            }

            if (depth != 0)
            {
                throw new AccessQueryException(T("Eine Klammer wird nicht geschlossen.", "A parenthesis is not closed."));
            }

            return tokens;
        }
    }
}
