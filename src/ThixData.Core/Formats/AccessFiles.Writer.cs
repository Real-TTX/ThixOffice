using ThixData.Access;
using ThixData.Core.Editing;
using ThixData.Core.Model;
using ThixData.Core.Store;
using ThixOffice.Core.Models;

namespace ThixData.Core.Formats;

public static partial class AccessFiles
{
    /// <summary>
    /// The database as an Access file of <paramref name="format"/>: into <paramref name="baseFile"/> (the file it was read from) only the tables that
    /// changed are written – the rest of the file stays as it was; without a base (a new database, a SQLite file, another Access version) every table
    /// goes into an empty Access file.
    /// </summary>
    public static byte[] Write(DataSession session, byte[]? baseFile, DatabaseFormat format, string? password = null)
    {
        var sameFamily = baseFile is not null && session.Format == format;
        var needsBigInt = session.Schema.Tables.SelectMany(t => t.Fields).Any(f => f.Type == FieldType.BigInt && f.Source is null);
        if (format == DatabaseFormat.Mdb && needsBigInt)
        {
            throw new BusinessException("Großzahl-Felder kann eine Access-2000-Datenbank (.mdb) nicht speichern. Speichern Sie als .accdb.");
        }

        var editor = sameFamily
            ? new AccessEditor(baseFile!, password)
            : new AccessEditor(AccessEditor.CreateEmpty(format == DatabaseFormat.Mdb ? AccessFormat.Jet4 : needsBigInt ? AccessFormat.Ace16 : AccessFormat.Ace14));
        var original = editor.Database;
        CheckRelationships(session, sameFamily ? original : null);

        var kept = new HashSet<int>();
        foreach (var table in session.Schema.Tables)
        {
            var source = sameFamily && table.Source is AccessTable known ? original.Tables.FirstOrDefault(t => t.Definition.Page == known.Definition.Page) : null;
            if (source is not null)
            {
                kept.Add(source.Definition.Page);
                if (!session.ChangedTables.Contains(table.Name) && string.Equals(source.Name, table.Name, StringComparison.Ordinal))
                {
                    continue; // untouched: the file keeps it byte for byte
                }
            }

            editor.WriteTable(DefinitionOf(table, source, session), RowsOf(session, table));
        }

        if (sameFamily)
        {
            foreach (var table in original.Tables.Where(t => !kept.Contains(t.Definition.Page)))
            {
                editor.DropTable(table.Name);
            }
        }

        try
        {
            return editor.Commit();
        }
        catch (InvalidDataException exception)
        {
            throw new BusinessException("Die Access-Datei konnte nicht geschrieben werden: " + exception.Message);
        }
    }

    /// <summary>
    /// Relationships ThixData writes into Access files: those the file had (kept, renamed with their tables, dropped with them). New or changed
    /// relationships are refused in words for now.
    /// </summary>
    private static void CheckRelationships(DataSession session, AccessDatabase? original)
    {
        var wanted = session.Schema.Relationships;
        if (wanted.Count == 0)
        {
            return;
        }

        var tableNames = session.Schema.Tables.ToDictionary(t => t.Name, t => (t.Source as AccessTable)?.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var relationship in wanted)
        {
            var primary = tableNames.GetValueOrDefault(relationship.PrimaryTable);
            var foreign = tableNames.GetValueOrDefault(relationship.ForeignTable);
            var match = original?.Relationships.FirstOrDefault(r =>
                string.Equals(r.PrimaryTable, primary, StringComparison.OrdinalIgnoreCase) && string.Equals(r.ForeignTable, foreign, StringComparison.OrdinalIgnoreCase)
                && r.EnforceIntegrity == relationship.EnforceIntegrity && r.CascadeDeletes == relationship.CascadeDeletes && r.CascadeUpdates == relationship.CascadeUpdates
                && r.PrimaryColumns.Count == relationship.PrimaryFields.Count);
            if (match is null)
            {
                throw new BusinessException($"Die Beziehung zwischen „{relationship.PrimaryTable}“ und „{relationship.ForeignTable}“ ist neu oder geändert. " +
                                            "Neue Beziehungen speichert ThixData in Access-Dateien noch nicht – speichern Sie als SQLite-Datenbank oder legen Sie die Beziehung in Access an.");
            }
        }
    }

    private static AccessTableDefinition DefinitionOf(TableSchema table, AccessTable? source, DataSession session)
    {
        var columns = table.Fields.Select(field => ColumnOf(field, field.Source as AccessColumn)).ToList();
        var indexes = table.Indexes.Where(index => !index.IsForeignKey && index.Columns.Count > 0)
            .Select(index => new AccessIndexDefinition(index.Name, index.Columns.Select(c => (c.Field, c.Descending)).ToList(), index.IsPrimary, index.IsUnique || index.IsPrimary, index.IgnoreNulls))
            .ToList();
        var properties = (source?.Properties ?? new AccessPropertyMap(string.Empty, 0)).Clone(string.Empty);
        properties.Set("Description", AccessType.Memo, table.Description);
        var last = session.AutoNumbers.TryGetValue(table.Name, out var next) ? (int)Math.Min(int.MaxValue, Math.Max(0, next - 1)) : (int?)null;
        return new AccessTableDefinition(table.Name, columns, indexes) { Properties = properties, LastAutoNumber = last, Source = source };
    }

    private static AccessColumnDefinition ColumnOf(FieldSchema field, AccessColumn? source)
    {
        var type = field.Type switch
        {
            FieldType.ShortText => AccessType.Text,
            FieldType.LongText => AccessType.Memo,
            FieldType.Hyperlink => AccessType.Memo,
            FieldType.Byte => AccessType.Byte,
            FieldType.Integer => AccessType.Integer,
            FieldType.Long => AccessType.Long,
            FieldType.BigInt => source?.Type == AccessType.BigInt || source is null ? AccessType.BigInt : AccessType.Double,
            FieldType.Single => AccessType.Single,
            FieldType.Double => AccessType.Double,
            FieldType.Decimal => AccessType.Numeric,
            FieldType.ReplicationId => AccessType.Guid,
            FieldType.Currency => AccessType.Money,
            FieldType.DateTime => AccessType.DateTime,
            FieldType.YesNo => AccessType.Boolean,
            FieldType.OleObject => AccessType.Ole,
            FieldType.Attachment => AccessType.Complex,
            _ => source?.Type ?? AccessType.Ole,
        };
        var properties = (source?.Properties ?? new AccessPropertyMap(field.Name, 1)).Clone(field.Name);
        properties.Set("Description", AccessType.Memo, field.Description);
        properties.Set("Caption", AccessType.Memo, field.Caption);
        properties.Set("Format", AccessType.Text, field.Format);
        properties.Set("InputMask", AccessType.Text, field.InputMask);
        properties.Set("DefaultValue", AccessType.Memo, field.DefaultValue);
        properties.Set("ValidationRule", AccessType.Memo, field.ValidationRule);
        properties.Set("ValidationText", AccessType.Memo, field.ValidationText);
        properties.Set("DecimalPlaces", AccessType.Byte, field.DecimalPlaces is { } places ? (byte)places : null);
        if (field.Required || properties.Find("Required") is not null)
        {
            properties.Set("Required", AccessType.Boolean, field.Required);
        }

        if (FieldTypes.IsText(field.Type) && (!field.AllowZeroLength || properties.Find("AllowZeroLength") is not null))
        {
            properties.Set("AllowZeroLength", AccessType.Boolean, field.AllowZeroLength);
        }

        return new AccessColumnDefinition(field.Name, type)
        {
            Length = field.Type == FieldType.ShortText ? field.Size : source?.Length ?? 255,
            Precision = field.Precision,
            Scale = field.Scale,
            IsAutoNumber = field.IsAutoNumber,
            IsHyperlink = field.Type == FieldType.Hyperlink,
            Properties = properties,
            Source = source,
        };
    }

    /// <summary>The rows of a table in the order they were added (Access's natural order), as values the Access writer takes.</summary>
    private static List<object?[]> RowsOf(DataSession session, TableSchema table)
    {
        var rows = new List<object?[]>();
        using var command = session.Store.Command($"SELECT {DataSession.ColumnList(table)} FROM main.{SqliteSchema.Quote(table.Name)} ORDER BY rowid");
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var row = new object?[table.Fields.Count];
            for (var index = 0; index < row.Length; index++)
            {
                var field = table.Fields[index];
                var value = reader.IsDBNull(index) ? null : FieldValues.FromStorage(field, reader.GetValue(index));
                row[index] = value switch
                {
                    long whole when field.Type is FieldType.Byte => (byte)whole,
                    long whole when field.Type is FieldType.Integer => (short)whole,
                    long whole when field.Type is FieldType.Long or FieldType.Attachment => (int)whole,
                    string text when field.Type == FieldType.DateTime && FieldValues.TryParseStorageDate(text, out var date) => date,
                    _ => value,
                };
            }

            rows.Add(row);
        }

        return rows;
    }
}
