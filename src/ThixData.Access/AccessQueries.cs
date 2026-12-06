using System.Buffers.Binary;
using System.Text;

namespace ThixData.Access;

/// <summary>
/// One row of MSysQueries (an attribute of a query): <see cref="Order"/> numbers the rows of one attribute from 1, <see cref="Extra"/> is LvExtra
/// (the length of a text parameter). A null flag is a row without one.
/// </summary>
internal sealed record QueryRow(byte Attribute, string? Expression, short? Flag, string? Name1, string? Name2, int Order, int? Extra)
{
    public int ObjectId { get; init; }
}

/// <summary>
/// The saved queries of MSysQueries as Access SQL: each query is a set of attribute rows (type, parameters, flags, tables, columns, joins,
/// WHERE, GROUP BY, HAVING, ORDER BY) that Access turns into the text of its SQL view; this does the same (after Jackcess's QueryImpl, checked
/// against the rows Jet 4.0 itself writes – <see cref="AccessQueryWriter"/> is the way back, and the SQL of every shape gives the rows again).
/// </summary>
internal static class AccessQueries
{
    public const byte TypeAttribute = 1;
    public const byte ParameterAttribute = 2;
    public const byte FlagAttribute = 3;
    public const byte RemoteAttribute = 4;
    public const byte TableAttribute = 5;
    public const byte ColumnAttribute = 6;
    public const byte JoinAttribute = 7;
    public const byte WhereAttribute = 8;
    public const byte GroupAttribute = 9;
    public const byte HavingAttribute = 10;
    public const byte OrderAttribute = 11;

    /// <summary>A column of VALUES (INSERT INTO … VALUES).</summary>
    private const short ValueFlag = -32768;

    /// <summary>The rows of MSysQueries.</summary>
    public static List<QueryRow> Rows(List<Dictionary<string, object?>> rows) => rows.Select(r => new QueryRow(
        Convert.ToByte(r.GetValueOrDefault("Attribute") ?? (byte)0),
        r.GetValueOrDefault("Expression") as string,
        r.GetValueOrDefault("Flag") is { } flag ? Convert.ToInt16(flag) : null,
        r.GetValueOrDefault("Name1") as string,
        r.GetValueOrDefault("Name2") as string,
        r.GetValueOrDefault("Order") is byte[] { Length: 4 } order ? BinaryPrimitives.ReadInt32BigEndian(order) : 0,
        r.GetValueOrDefault("LvExtra") is { } extra ? Convert.ToInt32(extra) : null)
    {
        ObjectId = Convert.ToInt32(r.GetValueOrDefault("ObjectId") ?? 0),
    }).ToList();

    /// <summary>A row of MSysQueries for the writer (the column names of the system table).</summary>
    public static Dictionary<string, object?> Values(QueryRow row) => new(StringComparer.OrdinalIgnoreCase)
    {
        ["Attribute"] = row.Attribute,
        ["Expression"] = row.Expression,
        ["Flag"] = row.Flag,
        ["LvExtra"] = row.Extra,
        ["Name1"] = row.Name1,
        ["Name2"] = row.Name2,
        ["ObjectId"] = row.ObjectId,
        ["Order"] = BigEndian(row.Order),
    };

    private static byte[] BigEndian(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }

    public static List<AccessQuery> Read(AccessDatabase database, List<(int Id, string Name, bool Hidden)> queries)
    {
        if (queries.Count == 0 || database.SystemTable("MSysQueries") is not { } table)
        {
            return [];
        }

        var byObject = Rows(table.Rows).GroupBy(r => r.ObjectId).ToDictionary(g => g.Key, g => g.ToList());
        var result = new List<AccessQuery>();
        foreach (var (id, name, hidden) in queries)
        {
            if (!byObject.TryGetValue(id, out var attributes))
            {
                continue;
            }

            var type = attributes.FirstOrDefault(r => r.Attribute == TypeAttribute)?.Flag ?? (short)AccessQueryType.Select; // a selection has no type row
            var queryType = Enum.IsDefined(typeof(AccessQueryType), (int)type) ? (AccessQueryType)type : AccessQueryType.Unknown;
            string sql;
            try
            {
                sql = ToSql(queryType, attributes.OrderBy(r => r.Attribute).ThenBy(r => r.Order).ToList());
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or FormatException or KeyNotFoundException)
            {
                sql = string.Empty;
            }

            result.Add(new AccessQuery(name, queryType, sql, hidden) { ObjectId = id });
        }

        return result.OrderBy(q => q.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>A name as Access writes it in SQL: in brackets when it is not a plain word.</summary>
    internal static string Name(string name) =>
        name.Length > 0 && name.All(c => char.IsLetterOrDigit(c) || c == '_') && !char.IsDigit(name[0]) ? name : "[" + name + "]";

    /// <summary>The SQL of a query's rows (sorted by attribute and order).</summary>
    internal static string ToSql(AccessQueryType type, List<QueryRow> rows)
    {
        var typeRow = rows.FirstOrDefault(r => r.Attribute == TypeAttribute);
        switch (type)
        {
            case AccessQueryType.PassThrough or AccessQueryType.DataDefinition:
                return (typeRow?.Expression ?? string.Empty).Trim();
            case AccessQueryType.Union:
                return Union(rows);
        }

        var sql = new StringBuilder();
        var parameters = rows.Where(r => r.Attribute == ParameterAttribute).ToList();
        if (parameters.Count > 0)
        {
            sql.Append("PARAMETERS ").Append(string.Join(", ", parameters.Select(p => ParameterName(p.Name1 ?? string.Empty) + " " + ParameterType(p.Flag ?? 0, p.Extra)))).Append(";\r\n");
        }

        var flagRow = rows.FirstOrDefault(r => r.Attribute == FlagAttribute);
        var flags = flagRow?.Flag ?? 0;
        var columns = rows.Where(r => r.Attribute == ColumnAttribute).ToList();
        var from = From(rows);
        var where = rows.FirstOrDefault(r => r.Attribute == WhereAttribute)?.Expression;
        // a crosstab's pivot is grouped too (flag 1); its GROUP BY names only the row headings
        var groups = rows.Where(r => r.Attribute == GroupAttribute && !(type == AccessQueryType.Crosstab && r.Flag == 1)).Select(r => r.Expression ?? string.Empty).ToList();
        var having = rows.FirstOrDefault(r => r.Attribute == HavingAttribute)?.Expression;
        var orders = Orders(rows);

        string Column(QueryRow c) => c.Expression + (string.IsNullOrEmpty(c.Name1) ? string.Empty : " AS " + Name(c.Name1));

        string SelectList(IEnumerable<QueryRow> list)
        {
            var items = list.Select(Column).ToList();
            if ((flags & 0x01) != 0)
            {
                items.Insert(0, "*");
            }

            return string.Join(", ", items);
        }

        string Predicate()
        {
            var text = new StringBuilder();
            if ((flags & 0x02) != 0)
            {
                text.Append("DISTINCT ");
            }
            else if ((flags & 0x08) != 0)
            {
                text.Append("DISTINCTROW ");
            }

            if ((flags & 0x10) != 0 && (flagRow?.Name1 ?? typeRow?.Name1) is { Length: > 0 } top)
            {
                text.Append("TOP ").Append(top).Append((flags & 0x20) != 0 ? " PERCENT " : " ");
            }

            return text.ToString();
        }

        void AppendFrom(StringBuilder text)
        {
            if (from.Length > 0)
            {
                text.Append("\r\nFROM ").Append(from);
            }
        }

        void Tail(StringBuilder text, bool withGroup)
        {
            if (!string.IsNullOrEmpty(where))
            {
                text.Append("\r\nWHERE ").Append(where);
            }

            if (withGroup && groups.Count > 0)
            {
                text.Append("\r\nGROUP BY ").Append(string.Join(", ", groups));
            }

            if (withGroup && !string.IsNullOrEmpty(having))
            {
                text.Append("\r\nHAVING ").Append(having);
            }

            if (orders.Count > 0)
            {
                text.Append("\r\nORDER BY ").Append(string.Join(", ", orders));
            }
        }

        switch (type)
        {
            case AccessQueryType.Select:
                sql.Append("SELECT ").Append(Predicate()).Append(SelectList(columns));
                AppendFrom(sql);
                Tail(sql, withGroup: true);
                break;
            case AccessQueryType.MakeTable:
                sql.Append("SELECT ").Append(Predicate()).Append(SelectList(columns)).Append(" INTO ").Append(Name(typeRow?.Name1 ?? string.Empty));
                AppendFrom(sql);
                Tail(sql, withGroup: true);
                break;
            case AccessQueryType.Append:
                var targets = columns.Select(c => c.Name2).ToList();
                sql.Append("INSERT INTO ").Append(Name(typeRow?.Name1 ?? string.Empty));
                if (targets.Count > 0 && targets.All(t => !string.IsNullOrEmpty(t)))
                {
                    sql.Append(" ( ").Append(string.Join(", ", targets.Select(t => Name(t!)))).Append(" )");
                }

                if (columns.Count > 0 && columns.All(c => c.Flag == ValueFlag))
                {
                    sql.Append("\r\nVALUES (").Append(string.Join(", ", columns.Select(c => c.Expression))).Append(')');
                    break;
                }

                // without a list of fields each column names the field it fills; a plain field of that name needs no AS
                var withoutList = targets.Any(string.IsNullOrEmpty);
                sql.Append("\r\nSELECT ").Append(Predicate())
                    .Append(SelectList(columns.Select(c => withoutList && string.Equals(c.Name1, ImplicitName(c.Expression), StringComparison.Ordinal) ? c with { Name1 = null } : c)));
                AppendFrom(sql);
                Tail(sql, withGroup: true);
                break;
            case AccessQueryType.Update:
                sql.Append("UPDATE ").Append((flags & 0x08) != 0 ? "DISTINCTROW " : string.Empty).Append(from).Append(" SET ")
                    .Append(string.Join(", ", columns.Select(c => (c.Name2 is { Length: > 0 } field ? Field(field) : string.Empty) + " = " + c.Expression)));
                Tail(sql, withGroup: false);
                break;
            case AccessQueryType.Delete:
                // without columns Jet shows "DELETE *" whether the row of * is there or not (DELETE FROM is stored without it)
                sql.Append("DELETE ").Append((flags & 0x08) != 0 ? "DISTINCTROW " : string.Empty)
                    .Append(columns.Count > 0 && (flags & 0x01) == 0 ? string.Join(", ", columns.Select(c => c.Expression)) + " " : "* ");

                sql.Append("FROM ").Append(from);
                Tail(sql, withGroup: false);
                break;
            case AccessQueryType.Crosstab:
                // flag 1: the pivot, flag 2: a row heading, 0: the value of TRANSFORM
                var pivot = columns.FirstOrDefault(c => c.Flag == 1);
                var value = columns.FirstOrDefault(c => c.Flag == 0);
                var heads = columns.Where(c => c != pivot && c != value).ToList();
                sql.Append("TRANSFORM ").Append(value is null ? string.Empty : Column(value))
                    .Append("\r\nSELECT ").Append(Predicate()).Append(SelectList(heads));
                AppendFrom(sql);
                Tail(sql, withGroup: true);
                sql.Append("\r\nPIVOT ").Append(pivot?.Expression);
                break;
            default:
                return string.Empty;
        }

        if ((flags & 0x04) != 0)
        {
            sql.Append("\r\nWITH OWNERACCESS OPTION");
        }

        return sql.Append(';').ToString();
    }

    /// <summary>A parameter's name as written (Jet keeps the brackets it was given).</summary>
    private static string ParameterName(string name) => name.StartsWith('[') ? name : Name(name);

    /// <summary>A field of SET (Jet stores it without brackets: "Meine Tabelle.Mein Feld").</summary>
    private static string Field(string text) => string.Join(".", text.Split('.').Select(part => Name(part)));

    /// <summary>The field a plain reference names (its last part), or null.</summary>
    private static string? ImplicitName(string? expression)
    {
        if (string.IsNullOrEmpty(expression))
        {
            return null;
        }

        var parts = expression.Split('.', '!');
        return parts.All(p => p.Length > 0 && (p.StartsWith('[') && p.EndsWith(']') || Name(p) == p)) ? AccessQueryWriter.Unbracket(parts[^1]) : null;
    }

    private static List<string> Orders(List<QueryRow> rows) => rows.Where(r => r.Attribute == OrderAttribute)
        .Select(r => (r.Expression ?? string.Empty) + (string.Equals(r.Name1, "D", StringComparison.OrdinalIgnoreCase) ? " DESC" : string.Empty)).ToList();

    private static string ParameterType(short type, int? extra) => type switch
    {
        1 => "Bit",
        2 => "Byte",
        3 => "Short",
        4 => "Long",
        5 => "Currency",
        6 => "IEEESingle",
        7 => "IEEEDouble",
        8 => "DateTime",
        9 => "Binary",
        10 => extra is > 0 ? $"Text ( {extra} )" : "Text",
        11 => "LongBinary",
        12 => "Memo",
        15 => "Guid",
        16 => "Decimal",
        _ => "Value",
    };

    /// <summary>A join of FROM: its two sides and the conditions of its rows.</summary>
    private sealed class JoinNode(Group left, Group right, short kind)
    {
        public Group Left { get; } = left;

        public Group Right { get; } = right;

        public short Kind { get; } = kind;

        public List<string> Conditions { get; } = [];
    }

    /// <summary>Tables joined so far: their names, and the join that made them one (null for a single table).</summary>
    private sealed class Group(string text, HashSet<string> members, JoinNode? join)
    {
        public string Text { get; } = text;

        public HashSet<string> Members { get; } = members;

        public JoinNode? Join { get; } = join;
    }

    /// <summary>
    /// The FROM clause: the tables (with aliases, subqueries in parentheses, a database of IN), joined like Access nests its joins – each join row
    /// joins the groups of its two tables; a further row between tables already joined is one more AND part of that join's ON.
    /// </summary>
    private static string From(List<QueryRow> rows)
    {
        var tables = rows.Where(r => r.Attribute == TableAttribute && (!string.IsNullOrEmpty(r.Name1) || !string.IsNullOrEmpty(r.Expression))).ToList();
        var joins = rows.Where(r => r.Attribute == JoinAttribute).ToList();
        if (tables.Count == 0)
        {
            return string.Empty;
        }

        string TableText(QueryRow table)
        {
            var text = string.IsNullOrEmpty(table.Name1) ? "(" + table.Expression!.Trim() + ")" : Name(table.Name1);
            return string.IsNullOrEmpty(table.Name2) ? text : text + " AS " + Name(table.Name2);
        }

        string KeyOf(QueryRow table) => string.IsNullOrEmpty(table.Name2) ? table.Name1! : table.Name2!;

        var groups = new Dictionary<string, Group>(StringComparer.OrdinalIgnoreCase);
        foreach (var table in tables)
        {
            groups[KeyOf(table)] = new Group(TableText(table), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { KeyOf(table) }, null);
        }

        var nodes = new List<JoinNode>();
        foreach (var join in joins)
        {
            var leftKey = join.Name1 ?? string.Empty;
            var rightKey = join.Name2 ?? string.Empty;
            if (!groups.TryGetValue(leftKey, out var left) || !groups.TryGetValue(rightKey, out var right))
            {
                continue;
            }

            if (left == right)
            {
                // both tables are joined already: an AND part of the join between their sides
                var node = nodes.LastOrDefault(n => (n.Left.Members.Contains(leftKey) && n.Right.Members.Contains(rightKey))
                                                    || (n.Left.Members.Contains(rightKey) && n.Right.Members.Contains(leftKey)));
                node?.Conditions.Add(join.Expression ?? string.Empty);
                continue;
            }

            var made = new JoinNode(left, right, join.Flag ?? 1);
            made.Conditions.Add(join.Expression ?? string.Empty);
            nodes.Add(made);
            var merged = new Group(string.Empty, new HashSet<string>(left.Members.Concat(right.Members), StringComparer.OrdinalIgnoreCase), made);
            foreach (var member in merged.Members)
            {
                groups[member] = merged;
            }
        }

        string Render(Group group) => group.Join is not { } node ? group.Text : Join(node);

        string Join(JoinNode node)
        {
            var kind = node.Kind switch { 2 => "LEFT JOIN", 3 => "RIGHT JOIN", _ => "INNER JOIN" };
            string Side(Group side) => side.Join is null ? Render(side) : "(" + Render(side) + ")";
            var condition = node.Conditions.Count == 1
                ? AccessQueryWriter.SplitsAtAnd(node.Conditions[0]) ? "(" + node.Conditions[0] + ")" : node.Conditions[0]
                : string.Join(" AND ", node.Conditions.Select(c => "(" + c + ")"));
            return $"{Side(node.Left)} {kind} {Side(node.Right)} ON {condition}";
        }

        var distinct = new List<string>();
        var seen = new HashSet<HashSet<string>>();
        foreach (var table in tables)
        {
            var group = groups[KeyOf(table)];
            if (seen.Add(group.Members))
            {
                distinct.Add(Render(group));
            }
        }

        var text = string.Join(", ", distinct);
        return rows.FirstOrDefault(r => r.Attribute == RemoteAttribute) is { Name1: { Length: > 0 } database }
            ? text + " IN '" + database.Replace("'", "''", StringComparison.Ordinal) + "'"
            : text;
    }

    private static string Union(List<QueryRow> rows)
    {
        var parts = rows.Where(r => r.Attribute == TableAttribute && r.Expression is { Length: > 0 }).Select(r => r.Expression!.Trim().TrimEnd(';').TrimEnd()).ToList();
        var flags = rows.FirstOrDefault(r => r.Attribute == FlagAttribute)?.Flag ?? 0;
        var orders = Orders(rows);
        var parameters = rows.Where(r => r.Attribute == ParameterAttribute).ToList();
        // flag 0x02: UNION (without duplicates); without it UNION ALL
        var sql = string.Join((flags & 0x02) != 0 ? "\r\nUNION " : "\r\nUNION ALL ", parts);
        if (parameters.Count > 0)
        {
            sql = "PARAMETERS " + string.Join(", ", parameters.Select(p => ParameterName(p.Name1 ?? string.Empty) + " " + ParameterType(p.Flag ?? 0, p.Extra))) + ";\r\n" + sql;
        }

        if (orders.Count > 0)
        {
            sql += "\r\nORDER BY " + string.Join(", ", orders);
        }

        return sql + ";";
    }
}
