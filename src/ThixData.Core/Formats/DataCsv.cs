using System.Globalization;
using System.Text;
using ThixData.Core.Editing;
using ThixData.Core.Model;
using ThixData.Core.Store;
using ThixOffice.Core.Models;

namespace ThixData.Core.Formats;

/// <summary>
/// Externe Daten › Textdatei: a CSV file into a new table (separator ; , or tab detected, UTF-8 or Windows-1252, the first line as field names,
/// each column's type from its values – Zahl, Währung-like numbers, Datum/Uhrzeit, Ja/Nein, else Kurzer/Langer Text) and rows out as CSV the way
/// the German Access writes it (semicolons, German numbers and dates, UTF-8 with a byte order mark).
/// </summary>
public static class DataCsv
{
    static DataCsv() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>The rows of a CSV text (quoted fields with "" escapes and line breaks inside quotes).</summary>
    public static List<string[]> Parse(string text, char separator)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < text.Length; index++)
        {
            var ch = text[index];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (index + 1 < text.Length && text[index + 1] == '"')
                    {
                        field.Append('"');
                        index++;
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    field.Append(ch);
                }

                continue;
            }

            if (ch == '"' && field.Length == 0)
            {
                quoted = true;
            }
            else if (ch == separator)
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (ch is '\n' or '\r')
            {
                if (ch == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index++;
                }

                row.Add(field.ToString());
                field.Clear();
                if (row.Count > 1 || row[0].Length > 0)
                {
                    rows.Add([.. row]);
                }

                row.Clear();
            }
            else
            {
                field.Append(ch);
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add([.. row]);
        }

        return rows;
    }

    /// <summary>The text of a file: UTF-8 (with or without BOM) when it is valid, else Windows-1252.</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }

    /// <summary>The separator most lines agree on (; , tab).</summary>
    public static char DetectSeparator(string text)
    {
        var lines = text.Split('\n', 20);
        return new[] { ';', '\t', ',' }
            .OrderByDescending(separator => lines.Count(line => line.Contains(separator, StringComparison.Ordinal)) * 100 + lines.FirstOrDefault()?.Count(c => c == separator) ?? 0)
            .First();
    }

    /// <summary>
    /// Imports a CSV file into a new table <paramref name="tableName"/> (a free name when it is taken) as ONE undoable step; returns the table's name.
    /// </summary>
    public static string Import(DataSession session, byte[] file, string tableName)
    {
        var text = Decode(file);
        var rows = Parse(text, DetectSeparator(text));
        if (rows.Count == 0)
        {
            throw new BusinessException(T("Die Datei enthält keine Daten.", "The file contains no data."));
        }

        var headings = rows[0];
        var width = rows.Max(row => row.Length);
        var names = new List<string>();
        for (var column = 0; column < width; column++)
        {
            var name = column < headings.Length ? Clean(headings[column]) : string.Empty;
            if (name.Length == 0)
            {
                name = T("Feld", "Field") + (column + 1).ToString(CultureInfo.InvariantCulture);
            }

            var unique = name;
            for (var number = 2; names.Contains(unique, StringComparer.OrdinalIgnoreCase); number++)
            {
                unique = name + number.ToString(CultureInfo.InvariantCulture);
            }

            names.Add(unique);
        }

        var data = rows.Skip(1).ToList();
        var fields = names.Select((name, column) => InferField(name, data.Select(row => column < row.Length ? row[column] : string.Empty))).ToList();
        var key = new FieldSchema("ID", FieldType.Long) { IsAutoNumber = true };
        var useKey = !names.Contains("ID", StringComparer.OrdinalIgnoreCase);
        var table = new TableSchema(session.Schema.HasObjectNamed(tableName) ? session.FreeName(Clean(tableName)) : Clean(tableName), useKey ? [key, .. fields] : fields)
        {
            Indexes = useKey ? [new IndexSchema("PrimaryKey", [new IndexColumn("ID")], IsUnique: true, IsPrimary: true)] : [],
        };
        var values = data.Select((row, index) =>
        {
            var result = new object?[table.Fields.Count];
            var offset = useKey ? 1 : 0;
            if (useKey)
            {
                result[0] = (long)(index + 1);
            }

            for (var column = 0; column < fields.Count; column++)
            {
                var cell = column < row.Length ? row[column] : string.Empty;
                result[column + offset] = ParseCell(fields[column], cell);
            }

            return result;
        }).ToList();
        session.ImportTable(table, values);
        return table.Name;
    }

    private static string Clean(string name)
    {
        var cleaned = new string(name.Trim().Where(ch => ch is not ('.' or '!' or '`' or '[' or ']') && !char.IsControl(ch)).ToArray()).Trim();
        return cleaned.Length > DataSession.MaxNameLength ? cleaned[..DataSession.MaxNameLength] : cleaned;
    }

    private static object? ParseCell(FieldSchema field, string cell)
    {
        try
        {
            return FieldValues.Parse(field, cell);
        }
        catch (BusinessException)
        {
            return null;
        }
    }

    /// <summary>The type a column's values have in common (empty cells do not count).</summary>
    private static FieldSchema InferField(string name, IEnumerable<string> cells)
    {
        var values = cells.Where(cell => !string.IsNullOrWhiteSpace(cell)).Select(cell => cell.Trim()).ToList();
        bool All(FieldSchema candidate) => values.Count > 0 && values.All(value =>
        {
            try
            {
                FieldValues.Parse(candidate, value);
                return true;
            }
            catch (BusinessException)
            {
                return false;
            }
        });

        if (values.Count > 0 && values.All(v => v is "Ja" or "Nein" or "Wahr" or "Falsch" or "WAHR" or "FALSCH" or "ja" or "nein"))
        {
            return new FieldSchema(name, FieldType.YesNo);
        }

        if (values.All(v => long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) && All(new FieldSchema(name, FieldType.Long)))
        {
            return new FieldSchema(name, FieldType.Long);
        }

        if (values.Any(v => v.Contains('€', StringComparison.Ordinal)) && All(new FieldSchema(name, FieldType.Currency)))
        {
            return new FieldSchema(name, FieldType.Currency);
        }

        if (values.All(v => v.Any(char.IsDigit) && !v.Contains(':', StringComparison.Ordinal) && v.Count(c => c == '.') <= 1 && !v.Any(char.IsLetter)) && All(new FieldSchema(name, FieldType.Double)))
        {
            return new FieldSchema(name, FieldType.Double);
        }

        if (values.All(v => v.Contains('.', StringComparison.Ordinal) || v.Contains('-', StringComparison.Ordinal) || v.Contains(':', StringComparison.Ordinal)) && All(new FieldSchema(name, FieldType.DateTime)))
        {
            return new FieldSchema(name, FieldType.DateTime);
        }

        var longest = values.Count == 0 ? 0 : values.Max(v => v.Length);
        return longest <= 255 ? new FieldSchema(name, FieldType.ShortText) { Size = 255 } : new FieldSchema(name, FieldType.LongText);
    }

    /// <summary>Rows as CSV like Access's export with German settings: ; between fields, texts in quotes when needed, a heading line.</summary>
    public static byte[] Export(IReadOnlyList<FieldSchema> fields, IEnumerable<object?[]> rows)
    {
        var text = new StringBuilder();
        text.AppendJoin(';', fields.Select(field => Quote(field.Name))).Append("\r\n");
        foreach (var row in rows)
        {
            text.AppendJoin(';', fields.Select((field, column) => Quote(row[column] switch
            {
                null => string.Empty,
                bool flag => flag ? "Wahr" : "Falsch",
                _ => FieldValues.EditText(field, row[column]),
            }))).Append("\r\n");
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    private static string Quote(string value) =>
        value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
}
