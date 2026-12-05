using System.Text;

namespace ThixData.Access;

/// <summary>One row of MSysQueries (an attribute of a query).</summary>
internal sealed record QueryRow(byte Attribute, string? Expression, short Flag, string? Name1, string? Name2, int ObjectId, byte[]? Order);

/// <summary>
/// The saved queries of MSysQueries as Access SQL: each query is a set of attribute rows (type, parameters, flags, tables, columns, joins,
/// WHERE, GROUP BY, HAVING, ORDER BY) that Access turns into the text of its SQL view; this does the same (after Jackcess's QueryImpl).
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

    public static List<AccessQuery> Read(AccessDatabase database, List<(int Id, string Name, bool Hidden)> queries)
    {
        if (queries.Count == 0 || database.SystemTable("MSysQueries") is not { } table)
        {
            return [];
        }

        var rows = table.Rows.Select(r => new QueryRow(
            Convert.ToByte(r.GetValueOrDefault("Attribute") ?? (byte)0),
            r.GetValueOrDefault("Expression") as string,
            Convert.ToInt16(r.GetValueOrDefault("Flag") ?? (short)0),
            r.GetValueOrDefault("Name1") as string,
            r.GetValueOrDefault("Name2") as string,
            Convert.ToInt32(r.GetValueOrDefault("ObjectId") ?? 0),
            r.GetValueOrDefault("Order") as byte[])).ToList();
        var byObject = rows.GroupBy(r => r.ObjectId).ToDictionary(g => g.Key, g => g.ToList());
        var result = new List<AccessQuery>();
        foreach (var (id, name, hidden) in queries)
        {
            if (!byObject.TryGetValue(id, out var attributes))
            {
                continue;
            }

            var ordered = attributes; // MSysQueries rows of one query are stored in their order
            var type = attributes.FirstOrDefault(r => r.Attribute == TypeAttribute)?.Flag ?? (short)AccessQueryType.Select; // a selection has no type row
            var queryType = Enum.IsDefined(typeof(AccessQueryType), (int)type) ? (AccessQueryType)type : AccessQueryType.Unknown;
            string sql;
            try
            {
                sql = ToSql(queryType, ordered);
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or FormatException)
            {
                sql = string.Empty;
            }

            result.Add(new AccessQuery(name, queryType, sql, hidden));
        }

        return result.OrderBy(q => q.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>A name as Access writes it in SQL: in brackets when it is not a plain word.</summary>
    internal static string Name(string name) =>
        name.Length > 0 && name.All(c => char.IsLetterOrDigit(c) || c == '_') && !char.IsDigit(name[0]) ? name : "[" + name + "]";

    private static string ToSql(AccessQueryType type, List<QueryRow> rows)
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
            sql.Append("PARAMETERS ").Append(string.Join(", ", parameters.Select(p => Name(p.Name1 ?? string.Empty) + " " + ParameterType(p.Flag)))).Append(";\r\n");
        }

        var flags = rows.FirstOrDefault(r => r.Attribute == FlagAttribute)?.Flag ?? 0;
        var columns = rows.Where(r => r.Attribute == ColumnAttribute).ToList();
        var from = From(rows);
        var where = rows.FirstOrDefault(r => r.Attribute == WhereAttribute)?.Expression;
        // a crosstab's pivot is grouped too (flag 1); its GROUP BY names only the row headings
        var groups = rows.Where(r => r.Attribute == GroupAttribute && !(type == AccessQueryType.Crosstab && r.Flag == 1)).Select(r => r.Expression ?? string.Empty).ToList();
        var having = rows.FirstOrDefault(r => r.Attribute == HavingAttribute)?.Expression;
        var orders = rows.Where(r => r.Attribute == OrderAttribute)
            .Select(r => (r.Expression ?? string.Empty) + (string.Equals(r.Name1, "D", StringComparison.OrdinalIgnoreCase) ? " DESC" : string.Empty)).ToList();

        string SelectList()
        {
            var items = columns.Select(c => c.Expression + (string.IsNullOrEmpty(c.Name1) ? string.Empty : " AS " + Name(c.Name1))).ToList();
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

            if ((flags & 0x10) != 0 && typeRow?.Name1 is { Length: > 0 } top)
            {
                text.Append("TOP ").Append(top).Append((flags & 0x20) != 0 ? " PERCENT " : " ");
            }

            return text.ToString();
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
                sql.Append("SELECT ").Append(Predicate()).Append(SelectList());
                if (from.Length > 0)
                {
                    sql.Append("\r\nFROM ").Append(from);
                }

                Tail(sql, withGroup: true);
                break;
            case AccessQueryType.MakeTable:
                sql.Append("SELECT ").Append(Predicate()).Append(SelectList()).Append(" INTO ").Append(Name(typeRow?.Name1 ?? string.Empty));
                if (from.Length > 0)
                {
                    sql.Append("\r\nFROM ").Append(from);
                }

                Tail(sql, withGroup: true);
                break;
            case AccessQueryType.Append:
                var target = typeRow?.Name1 ?? string.Empty;
                var targets = columns.Select(c => c.Name2).ToList();
                sql.Append("INSERT INTO ").Append(Name(target));
                if (targets.All(t => !string.IsNullOrEmpty(t)) && targets.Count > 0)
                {
                    sql.Append(" ( ").Append(string.Join(", ", targets.Select(t => Name(t!)))).Append(" )");
                }

                var values = columns.Select(c => c.Expression + (string.IsNullOrEmpty(c.Name1) ? string.Empty : " AS " + Name(c.Name1))).ToList();
                if (from.Length == 0)
                {
                    sql.Append("\r\nVALUES (").Append(string.Join(", ", columns.Select(c => c.Expression))).Append(')');
                }
                else
                {
                    sql.Append("\r\nSELECT ").Append(Predicate()).Append(string.Join(", ", values)).Append("\r\nFROM ").Append(from);
                    Tail(sql, withGroup: true);
                }

                break;
            case AccessQueryType.Update:
                sql.Append("UPDATE ").Append(from).Append(" SET ")
                    .Append(string.Join(", ", columns.Select(c => (c.Name2 is { Length: > 0 } field ? Field(field) : string.Empty) + " = " + c.Expression)));
                Tail(sql, withGroup: false);
                break;
            case AccessQueryType.Delete:
                var deleted = columns.Count > 0 ? string.Join(", ", columns.Select(c => c.Expression)) : "*";
                sql.Append("DELETE ").Append(deleted).Append("\r\nFROM ").Append(from);
                Tail(sql, withGroup: false);
                break;
            case AccessQueryType.Crosstab:
                // flag 1: the pivot, flag 2: a row heading, 0: the value of TRANSFORM
                var pivot = columns.FirstOrDefault(c => c.Flag == 1);
                var value = columns.FirstOrDefault(c => c.Flag == 0);
                var heads = columns.Where(c => c != pivot && c != value).ToList();
                sql.Append("TRANSFORM ").Append(value?.Expression).Append(string.IsNullOrEmpty(value?.Name1) ? string.Empty : " AS " + Name(value!.Name1!))
                    .Append("\r\nSELECT ").Append(Predicate())
                    .Append(string.Join(", ", heads.Select(c => c.Expression + (string.IsNullOrEmpty(c.Name1) ? string.Empty : " AS " + Name(c.Name1)))));
                if (from.Length > 0)
                {
                    sql.Append("\r\nFROM ").Append(from);
                }

                Tail(sql, withGroup: true);
                sql.Append("\r\nPIVOT ").Append(pivot?.Expression);
                if (pivot?.Name1 is { Length: > 0 } inList)
                {
                    sql.Append(" IN (").Append(inList).Append(')');
                }

                break;
            default:
                return string.Empty;
        }

        return sql.Append(';').ToString();
    }

    /// <summary>A field of SET: "Tabelle.Feld" as Access writes it.</summary>
    private static string Field(string text) => text;

    private static string ParameterType(short type) => type switch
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
        10 => "Text ( 255 )",
        11 => "LongBinary",
        12 => "Memo",
        15 => "Guid",
        16 => "Decimal",
        _ => "Value",
    };

    /// <summary>The FROM clause: the tables (with aliases), joined like Access nests its joins.</summary>
    private static string From(List<QueryRow> rows)
    {
        var tables = rows.Where(r => r.Attribute == TableAttribute && !string.IsNullOrEmpty(r.Name1)).ToList();
        var joins = rows.Where(r => r.Attribute == JoinAttribute).ToList();
        if (tables.Count == 0)
        {
            return string.Empty;
        }

        string TableText(QueryRow table)
        {
            var text = table.Name1!.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) ? "(" + table.Name1 + ")" : Name(table.Name1!);
            return string.IsNullOrEmpty(table.Name2) ? text : text + " AS " + Name(table.Name2);
        }

        string KeyOf(QueryRow table) => string.IsNullOrEmpty(table.Name2) ? table.Name1! : table.Name2!;

        // each joined group starts as its table; a join merges the groups of its two sides
        var groups = tables.ToDictionary(KeyOf, t => (Text: TableText(t), Members: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { KeyOf(t) }), StringComparer.OrdinalIgnoreCase);
        foreach (var join in joins)
        {
            var leftKey = join.Name1 ?? string.Empty;
            var rightKey = join.Name2 ?? string.Empty;
            var left = groups.Values.FirstOrDefault(g => g.Members.Contains(leftKey));
            var right = groups.Values.FirstOrDefault(g => g.Members.Contains(rightKey));
            if (left.Text is null || right.Text is null || left.Members == right.Members)
            {
                continue;
            }

            var kind = join.Flag switch { 2 => "LEFT JOIN", 3 => "RIGHT JOIN", _ => "INNER JOIN" };
            var leftText = left.Members.Count > 1 ? "(" + left.Text + ")" : left.Text;
            var rightText = right.Members.Count > 1 ? "(" + right.Text + ")" : right.Text;
            var merged = (Text: $"{leftText} {kind} {rightText} ON {join.Expression}", Members: new HashSet<string>(left.Members.Concat(right.Members), StringComparer.OrdinalIgnoreCase));
            foreach (var member in merged.Members)
            {
                groups[member] = merged;
            }
        }

        var distinct = new List<string>();
        var seen = new HashSet<HashSet<string>>();
        foreach (var table in tables)
        {
            var group = groups[KeyOf(table)];
            if (seen.Add(group.Members))
            {
                distinct.Add(group.Text);
            }
        }

        return string.Join(", ", distinct);
    }

    private static string Union(List<QueryRow> rows)
    {
        var parts = rows.Where(r => r.Attribute == TableAttribute && r.Expression is { Length: > 0 }).Select(r => r.Expression!.Trim().TrimEnd(';')).ToList();
        var flags = rows.FirstOrDefault(r => r.Attribute == FlagAttribute)?.Flag ?? 0;
        var orders = rows.Where(r => r.Attribute == OrderAttribute)
            .Select(r => (r.Expression ?? string.Empty) + (string.Equals(r.Name1, "D", StringComparison.OrdinalIgnoreCase) ? " DESC" : string.Empty)).ToList();
        // flag 0x02: UNION (without duplicates); without it UNION ALL
        var sql = string.Join((flags & 0x02) != 0 ? "\r\nUNION " : "\r\nUNION ALL ", parts);
        if (orders.Count > 0)
        {
            sql += "\r\nORDER BY " + string.Join(", ", orders);
        }

        return sql + ";";
    }
}
