using MatDesktop;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;
using static ThixOffice.Desktop.Shell.OfficeRibbonItems;

namespace ThixData.Editor;

/// <summary>
/// ThixData's ribbon like the German Access: Datei | Start | Erstellen | Externe Daten | Datenbanktools, and the contextual tabs Tabellenfelder
/// (a table's datasheet), Entwurf (the Entwurfsansicht), Abfrageentwurf (a query) and Beziehungsentwurf. Every item's id is a command id
/// (<see cref="DataCommandIds"/>); what has no command is left out.
/// </summary>
public static class DataRibbon
{
    public const string TableContext = "table";
    public const string DesignContext = "design";
    public const string QueryContext = "query";
    public const string RelationshipsContext = "relationships";

    public static MatRibbonDefinition Create(OfficeWindow window)
    {
        var definition = new MatRibbonDefinition { FileLabel = "Datei" };
        definition.Add(HomeTab(), CreateTab(), ExternalTab(), ToolsTab(), FieldsTab(), DesignTab(), QueryTab(), RelationshipsTab());
        _ = window;
        return definition;
    }

    private static MatRibbonTab HomeTab() =>
        new MatRibbonTab("home", "Start").Add(
            new MatRibbonGroup("views", "Ansichten") { Icon = "eye" }.Add(
                new MatRibbonSplitButton(DataCommandIds.View, "", menu:
                [
                    Button(DataCommandIds.ViewDatasheet), Button(DataCommandIds.ViewDesign), Button(DataCommandIds.ViewSql),
                ]) { Size = MatRibbonSize.Large, MinSize = MatRibbonSize.Large }),
            new MatRibbonGroup("clipboard", "Zwischenablage") { Icon = "paste", ShrinkOrder = 1 }.Add(
                Button(DataCommandIds.Paste, MatRibbonSize.Large),
                Button(DataCommandIds.Cut),
                Button(DataCommandIds.Copy)),
            new MatRibbonGroup("sortFilter", "Sortieren und Filtern") { Icon = "filter", ShrinkOrder = 3 }.Add(
                Button(DataCommandIds.FilterColumn, MatRibbonSize.Large),
                new MatRibbonStack("sort-rows",
                    Button(DataCommandIds.SortAscending),
                    Button(DataCommandIds.SortDescending),
                    Button(DataCommandIds.SortClear)),
                new MatRibbonStack("filter-rows",
                    new MatRibbonSplitButton(DataCommandIds.FilterSelection, "", menu: [Button(DataCommandIds.FilterSelectionNot)]),
                    Toggle(DataCommandIds.FilterToggle),
                    Button(DataCommandIds.FilterClear))),
            new MatRibbonGroup("records", "Datensätze") { Icon = "list", ShrinkOrder = 2 }.Add(
                Button(DataCommandIds.Refresh, MatRibbonSize.Large),
                new MatRibbonStack("record-rows",
                    Button(DataCommandIds.NewRecord),
                    Button(DataCommandIds.SaveRecord),
                    Button(DataCommandIds.DeleteRecord))),
            new MatRibbonGroup("find", "Suchen") { Icon = "search", ShrinkOrder = 4 }.Add(
                Button(DataCommandIds.Find, MatRibbonSize.Large),
                new MatRibbonStack("find-rows",
                    Button(DataCommandIds.Replace),
                    Button(DataCommandIds.SelectAll))));

    private static MatRibbonTab CreateTab() =>
        new MatRibbonTab("create", "Erstellen").Add(
            new MatRibbonGroup("tables", "Tabellen") { Icon = "table" }.Add(
                Button(DataCommandIds.CreateTable, MatRibbonSize.Large),
                Button(DataCommandIds.CreateTableDesign, MatRibbonSize.Large)),
            new MatRibbonGroup("queries", "Abfragen") { Icon = "search" }.Add(
                Button(DataCommandIds.CreateQuery, MatRibbonSize.Large)));

    private static MatRibbonTab ExternalTab() =>
        new MatRibbonTab("external", "Externe Daten").Add(
            new MatRibbonGroup("import", "Importieren und Verknüpfen") { Icon = "download" }.Add(
                Button(DataCommandIds.ImportCsv, MatRibbonSize.Large)),
            new MatRibbonGroup("export", "Exportieren") { Icon = "upload" }.Add(
                Button(DataCommandIds.ExportCsv, MatRibbonSize.Large)));

    private static MatRibbonTab ToolsTab() =>
        new MatRibbonTab("tools", "Datenbanktools").Add(
            new MatRibbonGroup("relationships", "Beziehungen") { Icon = "network" }.Add(
                Button(DataCommandIds.Relationships, MatRibbonSize.Large)),
            new MatRibbonGroup("show", "Einblenden/Ausblenden") { Icon = "sidebar" }.Add(
                Toggle(DataCommandIds.NavigationPane, size: MatRibbonSize.Large)));

    private static MatRibbonTab FieldsTab() =>
        new MatRibbonTab("fields", "Tabellenfelder") { Context = TableContext }.Add(
            new MatRibbonGroup("add", "Hinzufügen und Löschen") { Icon = "column-insert" }.Add(
                Button(DataCommandIds.AddTextField, MatRibbonSize.Large),
                Button(DataCommandIds.AddNumberField, MatRibbonSize.Large),
                Button(DataCommandIds.AddCurrencyField, MatRibbonSize.Large),
                new MatRibbonStack("add-rows",
                    Button(DataCommandIds.AddDateField),
                    Button(DataCommandIds.AddYesNoField),
                    Button(DataCommandIds.AddLongTextField)),
                Button(DataCommandIds.DeleteField, MatRibbonSize.Large)),
            new MatRibbonGroup("properties", "Eigenschaften") { Icon = "sliders" }.Add(
                Button(DataCommandIds.RenameField, MatRibbonSize.Large)),
            new MatRibbonGroup("validation", "Feldüberprüfung") { Icon = "check-circle" }.Add(
                new MatRibbonStack("validation-rows",
                    Toggle(DataCommandIds.FieldRequired),
                    Toggle(DataCommandIds.FieldUnique))));

    private static MatRibbonTab DesignTab() =>
        new MatRibbonTab("tableDesign", "Entwurf") { Context = DesignContext }.Add(
            new MatRibbonGroup("tools", "Tools") { Icon = "wrench" }.Add(
                Toggle(DataCommandIds.PrimaryKey, size: MatRibbonSize.Large),
                new MatRibbonStack("row-tools",
                    Button(DataCommandIds.InsertRows),
                    Button(DataCommandIds.DeleteRows))));

    private static MatRibbonTab QueryTab() =>
        new MatRibbonTab("queryDesign", "Abfrageentwurf") { Context = QueryContext }.Add(
            new MatRibbonGroup("results", "Ergebnisse") { Icon = "play" }.Add(
                Button(DataCommandIds.RunQuery, MatRibbonSize.Large)));

    private static MatRibbonTab RelationshipsTab() =>
        new MatRibbonTab("relationshipsDesign", "Beziehungsentwurf") { Context = RelationshipsContext }.Add(
            new MatRibbonGroup("relationship-tools", "Tools") { Icon = "network" }.Add(
                Button(DataCommandIds.AddRelationship, MatRibbonSize.Large),
                Button(DataCommandIds.EditRelationship, MatRibbonSize.Large),
                Button(DataCommandIds.DeleteRelationship, MatRibbonSize.Large)));
}
