using System.Globalization;
using ThixData.Core.Editing;
using ThixData.Core.Model;
using ThixOffice.Core.Commands;
using ThixOffice.Core.Models;
using ThixOffice.Desktop.Controls;
using ThixOffice.Desktop.Dialogs;
using ThixOffice.Desktop.Shell;

namespace ThixData.Editor;

/// <summary>
/// The commands of the contextual tabs: Tabellenfelder (fields of the datasheet's table: add, delete, rename, Eingabe erforderlich, Eindeutig),
/// Entwurf (Primärschlüssel, Zeilen einfügen/löschen), Abfrageentwurf (Ausführen) and Beziehungen (Neue Beziehung, Bearbeiten, Löschen).
/// </summary>
public static class DataFieldCommands
{
    public static void Add(OfficeWindow window)
    {
        DataEditor? Editor() => window.Editor as DataEditor;
        DatasheetView? TableSheet() => Editor()?.Current is DatasheetView { Kind: DataObjectKind.Table, Source: TableDatasheetSource { Schema.IsReadOnly: false } } sheet ? sheet : null;
        TableDesignView? Design() => Editor()?.Current as TableDesignView;
        FieldSchema? CurrentField() => TableSheet() is { Source.Fields.Count: > 0 } sheet ? sheet.Source.Fields[sheet.Grid.CurrentColumn] : null;
        var commands = window.Commands;

        void AddField(string id, string label, string icon, FieldSchema template) => commands.Add(new OfficeCommand(id, label, () => AddFieldTo(window, TableSheet(), template))
        {
            Icon = icon,
            Description = $"Fügt rechts vom aktuellen Feld ein Feld vom Typ {FieldTypes.DataTypeName(template)} ein.",
            CanExecute = () => TableSheet() is not null,
            Keywords = ["Feld hinzufügen", "Spalte"],
        });

        AddField(DataCommandIds.AddTextField, "Kurzer Text", "type", new FieldSchema("Feld", FieldType.ShortText));
        AddField(DataCommandIds.AddNumberField, "Zahl", "decimals-more", new FieldSchema("Feld", FieldType.Long));
        AddField(DataCommandIds.AddCurrencyField, "Währung", "currency", new FieldSchema("Feld", FieldType.Currency));
        AddField(DataCommandIds.AddDateField, "Datum und Uhrzeit", "calendar", new FieldSchema("Feld", FieldType.DateTime) { Format = "Short Date" });
        AddField(DataCommandIds.AddYesNoField, "Ja/Nein", "check-square", new FieldSchema("Feld", FieldType.YesNo));
        AddField(DataCommandIds.AddLongTextField, "Langer Text", "file-text", new FieldSchema("Feld", FieldType.LongText));

        commands.Add(new OfficeCommand(DataCommandIds.DeleteField, "Löschen", async () => await DeleteFieldAsync(window, TableSheet()))
        {
            Icon = "trash",
            Description = "Löscht das aktuelle Feld mit seinen Werten.",
            CanExecute = () => TableSheet() is { Source.Fields.Count: > 1 },
            Keywords = ["Feld löschen", "Spalte löschen"],
        });
        commands.Add(new OfficeCommand(DataCommandIds.RenameField, "Name und Beschriftung", async () => await RenameFieldAsync(window, TableSheet()))
        {
            Icon = "edit",
            Description = "Benennt das aktuelle Feld um.",
            CanExecute = () => TableSheet() is { Source.Fields.Count: > 0 },
            Keywords = ["Feld umbenennen"],
        });
        commands.Add(new OfficeCommand(DataCommandIds.FieldRequired, "Erforderlich", () => SetRequired(window, TableSheet()))
        {
            Icon = "alert",
            Description = "Eingabe erforderlich: Das Feld darf nicht leer bleiben.",
            CanExecute = () => CurrentField() is { IsReadOnly: false },
            IsChecked = () => CurrentField() is { Required: true },
        });
        commands.Add(new OfficeCommand(DataCommandIds.FieldUnique, "Eindeutig", () => SetUnique(window, TableSheet()))
        {
            Icon = "key",
            Description = "Ein Wert darf in diesem Feld nur einmal vorkommen (Index ohne Duplikate).",
            CanExecute = () => CurrentField() is { Type: not (FieldType.LongText or FieldType.OleObject or FieldType.Attachment or FieldType.Binary) },
            IsChecked = () => TableSheet() is { Source: TableDatasheetSource source } && CurrentField() is { } field && source.Schema.IndexingOf(field.Name) == FieldIndexing.Unique,
        });

        commands.Add(new OfficeCommand(DataCommandIds.PrimaryKey, "Primärschlüssel", () => Design()?.TogglePrimaryKey())
        {
            Icon = "key",
            Description = "Macht das gewählte Feld zum Primärschlüssel der Tabelle.",
            CanExecute = () => Design() is { HasCurrentField: true },
            IsChecked = () => Design() is { CurrentIsKey: true },
        });
        commands.Add(new OfficeCommand(DataCommandIds.InsertRows, "Zeilen einfügen", () => Design()?.InsertRow())
        {
            Icon = "row-insert",
            CanExecute = () => Design() is not null,
        });
        commands.Add(new OfficeCommand(DataCommandIds.DeleteRows, "Zeilen löschen", () => Design()?.DeleteRow())
        {
            Icon = "trash",
            CanExecute = () => Design() is { HasCurrentField: true },
        });

        commands.Add(new OfficeCommand(DataCommandIds.RunQuery, "Ausführen", async () =>
        {
            if (Editor()?.Current is QueryView query)
            {
                await query.RunAsync();
            }
        })
        {
            Icon = "play",
            Shortcut = "F5",
            Description = "Führt die Abfrage aus: eine Auswahlabfrage zeigt ihre Datensätze, eine Aktionsabfrage ändert die Daten.",
            CanExecute = () => Editor()?.Current is QueryView,
        });

        commands.Add(new OfficeCommand(DataCommandIds.AddRelationship, "Neue Beziehung", async () =>
        {
            if (Editor()?.Current is RelationshipsView view)
            {
                await view.AddAsync();
            }
        })
        {
            Icon = "plus",
            CanExecute = () => Editor()?.Current is RelationshipsView && Editor()!.Session.Schema.Tables.Count > 0,
        });
        commands.Add(new OfficeCommand(DataCommandIds.EditRelationship, "Beziehung bearbeiten", async () =>
        {
            if (Editor()?.Current is RelationshipsView view)
            {
                await view.EditAsync();
            }
        })
        {
            Icon = "edit",
            CanExecute = () => Editor()?.Current is RelationshipsView { Selected: not null },
        });
        commands.Add(new OfficeCommand(DataCommandIds.DeleteRelationship, "Beziehung löschen", async () =>
        {
            if (Editor()?.Current is RelationshipsView view)
            {
                await view.DeleteAsync();
            }
        })
        {
            Icon = "trash",
            CanExecute = () => Editor()?.Current is RelationshipsView { Selected: not null },
        });
    }

    private static void Change(OfficeWindow window, DatasheetView sheet, Func<TableSchema, (TableSchema Table, Dictionary<string, string> Sources)> change)
    {
        if (!sheet.Leave() || sheet.Source is not TableDatasheetSource source)
        {
            return;
        }

        var editor = (DataEditor)window.Editor;
        try
        {
            var (table, sources) = change(source.Schema);
            editor.Session.ChangeTable(source.Table, table, sources);
        }
        catch (BusinessException exception)
        {
            window.ShowMessage(exception.Message, InfoSeverity.Warning, isClosable: true);
        }
    }

    private static Dictionary<string, string> Same(TableSchema table) => table.Fields.ToDictionary(f => f.Name, f => f.Name, StringComparer.OrdinalIgnoreCase);

    private static void AddFieldTo(OfficeWindow window, DatasheetView? sheet, FieldSchema template)
    {
        if (sheet is null)
        {
            return;
        }

        var column = sheet.Grid.CurrentColumn;
        Change(window, sheet, table =>
        {
            var name = template.Name + "1";
            for (var number = 1; table.Field(name) is not null; number++)
            {
                name = template.Name + number.ToString(CultureInfo.InvariantCulture);
            }

            var fields = table.Fields.ToList();
            fields.Insert(Math.Min(column + 1, fields.Count), template with { Name = name });
            return (table with { Fields = fields }, Same(table));
        });
        sheet.Grid.SelectCell(sheet.Grid.CurrentRow, Math.Min(column + 1, sheet.Source.Fields.Count - 1));
    }

    private static async Task DeleteFieldAsync(OfficeWindow window, DatasheetView? sheet)
    {
        if (sheet is null || sheet.Source.Fields.Count < 2)
        {
            return;
        }

        var field = sheet.Source.Fields[sheet.Grid.CurrentColumn];
        if (!await QuestionDialog.ConfirmAsync(window, "Feld löschen", $"Möchten Sie das Feld „{field.Name}“ mit all seinen Werten löschen? Rückgängig (Strg+Z) holt es zurück.", "Löschen", isDestructive: true))
        {
            return;
        }

        Change(window, sheet, table =>
        {
            var sources = Same(table);
            sources.Remove(field.Name);
            return (table with
            {
                Fields = table.Fields.Where(f => !ReferenceEquals(f, field) && f.Name != field.Name).ToList(),
                Indexes = table.Indexes.Where(i => i.Columns.All(c => !string.Equals(c.Field, field.Name, StringComparison.OrdinalIgnoreCase))).ToList(),
            }, sources);
        });
    }

    private static async Task RenameFieldAsync(OfficeWindow window, DatasheetView? sheet)
    {
        if (sheet is null || sheet.Source.Fields.Count == 0)
        {
            return;
        }

        var field = sheet.Source.Fields[sheet.Grid.CurrentColumn];
        string? error = null;
        var text = field.Name;
        while (true)
        {
            var answer = await TextInputDialog.AskAsync(window, "Feld umbenennen", "Feldname", text, "Umbenennen", error);
            if (answer is null || answer == field.Name)
            {
                return;
            }

            try
            {
                DataSession.CheckName(answer, "das Feld");
            }
            catch (BusinessException exception)
            {
                error = exception.Message;
                text = answer;
                continue;
            }

            Change(window, sheet, table =>
            {
                var sources = Same(table);
                sources.Remove(field.Name);
                sources[answer] = field.Name;
                return (table with
                {
                    Fields = table.Fields.Select(f => f.Name == field.Name ? f with { Name = answer } : f).ToList(),
                    Indexes = table.Indexes.Select(i => i with { Columns = i.Columns.Select(c => string.Equals(c.Field, field.Name, StringComparison.OrdinalIgnoreCase) ? c with { Field = answer } : c).ToList() }).ToList(),
                }, sources);
            });
            return;
        }
    }

    private static void SetRequired(OfficeWindow window, DatasheetView? sheet)
    {
        if (sheet?.Source is not TableDatasheetSource source || source.Fields.Count == 0)
        {
            return;
        }

        var field = source.Fields[sheet.Grid.CurrentColumn];
        var editor = (DataEditor)window.Editor;
        if (!field.Required && editor.Session.CountRows(source.Table, new RowQuery { Filters = [new RowFilter(field.Name, FilterOperator.IsNull)] }) > 0)
        {
            window.ShowMessage($"Im Feld „{field.Name}“ sind noch leere Werte. Füllen Sie sie aus, bevor Sie „Erforderlich“ einschalten.", InfoSeverity.Warning, isClosable: true);
            return;
        }

        Change(window, sheet, table => (table with { Fields = table.Fields.Select(f => f.Name == field.Name ? f with { Required = !f.Required } : f).ToList() }, Same(table)));
    }

    private static void SetUnique(OfficeWindow window, DatasheetView? sheet)
    {
        if (sheet?.Source is not TableDatasheetSource source || source.Fields.Count == 0)
        {
            return;
        }

        var field = source.Fields[sheet.Grid.CurrentColumn];
        Change(window, sheet, table =>
        {
            var unique = table.IndexingOf(field.Name) == FieldIndexing.Unique;
            var indexes = table.Indexes.Where(i => i.IsPrimary || i.Columns.Count != 1 || !string.Equals(i.Columns[0].Field, field.Name, StringComparison.OrdinalIgnoreCase) || i.IsForeignKey).ToList();
            if (!unique)
            {
                indexes.Add(new IndexSchema(field.Name, [new IndexColumn(field.Name)], IsUnique: true));
            }

            return (table with { Indexes = indexes }, Same(table));
        });
    }
}
