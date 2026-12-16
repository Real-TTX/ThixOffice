using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using MatDesktop;
using ThixData.Core;
using ThixData.Core.Documents;
using ThixData.Core.Store;
using ThixData.Editor;
using ThixOffice.Core.Documents;
using ThixOffice.Core.Models;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Shell;

namespace ThixData;

/// <summary>
/// ThixData on ThixOffice.Desktop: the definition (ThixDataApp), the document (<see cref="DataDocument"/>: .accdb, .mdb, SQLite), the editor
/// (<see cref="DataEditor"/>: Navigationsbereich, tabs, Datenblatt, Entwurf, SQL, Beziehungen), ThixData's commands and ribbon, self test and
/// snapshot scenes. Start-up, single instance, setup, updates, the window, the backstage and the settings are OfficeApplication's.
/// </summary>
public partial class App : OfficeApplication
{
    public const string DesignScene = "main-design";
    public const string QueryScene = "main-query";
    public const string SqlScene = "main-sql";
    public const string RelationshipsScene = "main-relationships";
    public const string FilterScene = "main-filter";

    public override OfficeAppDefinition Definition => ThixDataApp.Definition;

    public override IReadOnlyList<string> SnapshotScenes => [DesignScene, QueryScene, SqlScene, RelationshipsScene, FilterScene];

    public override string SampleDocumentName => "Kundenverwaltung";

    public override MatRibbonDefinition CreateRibbon(OfficeWindow window) => DataRibbon.Create(window);

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        base.Initialize();
        DataStore.CleanUp();
    }

    public override OfficeDocument CreateDocument(string untitledName) => new DataDocument(untitledName);

    public override OfficeEditor CreateEditor(OfficeWindow window, OfficeDocument document)
    {
        var editor = new DataEditor(window, (DataDocument)document);
        window.Closed += (_, _) => ((DataDocument)document).Dispose();
        return editor;
    }

    public override void AddCommands(OfficeWindow window) => DataCommands.Add(window);

    public override IEnumerable<(string Name, Func<Task<string>> Check)> SelfTestChecks() => [("ThixData: tables, queries, SQLite, Access", () => DataSelfTest.RunAsync(this))];

    /// <summary>The sample database (Kundenverwaltung), its table Kunden open.</summary>
    protected override void FillSampleDocument(OfficeDocument document) => SampleDatabase.Fill((DataDocument)document);

    public override TopLevel ShowSnapshotScene(OfficeWindow window, string name)
    {
        var editor = (DataEditor)window.Editor;
        switch (name)
        {
            case DesignScene:
                editor.Open(DataObjectKind.Table, SampleDatabase.Customers, DataView.Design);
                break;
            case QueryScene:
                editor.Open(DataObjectKind.Query, "Umsatz je Kunde", DataView.Datasheet);
                break;
            case SqlScene:
                editor.Open(DataObjectKind.Query, "Umsatz je Kunde", DataView.Sql);
                break;
            case RelationshipsScene:
                editor.Open(DataObjectKind.Relationships, T("Beziehungen", "Relationships"), DataView.Relationships);
                break;
            case FilterScene:
                if (editor.Open(DataObjectKind.Table, SampleDatabase.Orders, DataView.Datasheet) is DatasheetView orders)
                {
                    orders.AddFilter(new ThixData.Core.Editing.RowFilter("Bezahlt", ThixData.Core.Editing.FilterOperator.Equals, false));
                }

                break;
        }

        Dispatcher.UIThread.RunJobs();
        return window;
    }

    public override void EndSnapshotScene(OfficeWindow window, string name, TopLevel shown)
    {
        var editor = (DataEditor)window.Editor;
        foreach (var view in editor.OpenObjects.ToList())
        {
            if (!(view.Kind == DataObjectKind.Table && view.ObjectName == SampleDatabase.Customers && view.View == DataView.Datasheet))
            {
                editor.Close(view);
            }
        }

        if (editor.OpenObjects.FirstOrDefault() is { } first)
        {
            editor.Activate(first);
        }
    }
}
