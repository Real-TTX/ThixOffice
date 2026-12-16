using MatDesktop;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;
using static ThixOffice.Desktop.Shell.OfficeRibbonItems;

namespace ThixOffice.Pim.Desktop.People;

/// <summary>
/// The ribbon of Outlook's "Personen": Start (Neu, Löschen, Kommunizieren, Kategorien, Suchen, Synchronisieren) | Ordner (Kontaktgruppen, Mitglieder,
/// Aufräumen, Importieren/Exportieren) | Ansicht (Anzeigen, Sortieren, Layout). ThixContacts' whole ribbon (<see cref="Create"/>), and the tabs of
/// ThixMail's module "Personen" (<see cref="Tabs"/> with a prefix: the window shows them instead of the mail tabs while Personen is active, like Outlook).
/// Every item's id is a command id (<see cref="ContactsCommandIds"/>); labels, icons, shortcuts and tooltips come from the commands; items whose command
/// the window lacks (Drucken, Besprechung) are left out by the binding.
/// </summary>
public static class PeopleRibbon
{
    /// <summary>"Besprechung" with the selected people: a command only a host with a calendar registers (ThixMail).</summary>
    public const string MeetingCommandId = "contacts.meeting";

    public static MatRibbonDefinition Create(OfficeWindow window)
    {
        var definition = new MatRibbonDefinition { FileLabel = T("Datei", "File") };
        definition.Add([.. Tabs()]);
        return definition;
    }

    /// <summary>
    /// The three tabs Start | Ordner | Ansicht. <paramref name="prefix"/>: hosted in another app's window (ThixMail) – tab and group ids prefixed with it,
    /// without what the host has elsewhere (Rückgängig/Wiederholen in the quick access, Synchronisieren automatic and on F9, Menüband in the host's own
    /// group).
    /// </summary>
    public static IReadOnlyList<MatRibbonTab> Tabs(string? prefix = null)
    {
        var hosted = prefix is not null;
        var home = new MatRibbonTab(Id("home"), T("Start", "Home")).Add(
            new MatRibbonGroup(Id("new"), T("Neu", "New")) { Icon = "plus", ShrinkOrder = 9 }.Add(
                Button(ContactsCommandIds.New, MatRibbonSize.Large),
                Button(ContactsCommandIds.NewGroup, MatRibbonSize.Large)),
            hosted
                ? new MatRibbonGroup(Id("delete"), T("Löschen", "Delete")) { Icon = "trash", ShrinkOrder = 3 }.Add(Button(ContactsCommandIds.Delete, MatRibbonSize.Large))
                : new MatRibbonGroup(Id("delete"), T("Löschen", "Delete")) { Icon = "trash", ShrinkOrder = 3 }.Add(
                    Button(ContactsCommandIds.Delete, MatRibbonSize.Large),
                    Button(CommonCommandIds.Undo, MatRibbonSize.Small),
                    Button(CommonCommandIds.Redo, MatRibbonSize.Small)),
            new MatRibbonGroup(Id("communicate"), T("Kommunizieren", "Communicate")) { Icon = "mail", ShrinkOrder = 2 }.Add(
                Button(ContactsCommandIds.Email, MatRibbonSize.Large),
                Button(MeetingCommandId, MatRibbonSize.Large),
                Button(ContactsCommandIds.Edit),
                Button(ContactsCommandIds.Merge)),
            new MatRibbonGroup(Id("tags"), T("Kategorien", "Tags")) { Icon = "tag", ShrinkOrder = 1 }.Add(
                new MatRibbonMenuButton(hosted ? $"{prefix}.categorizeMenu" : "contacts.categorizeMenu", T("Kategorisieren", "Categorize"), "tag",
                    Button(ContactsCommandIds.Categorize), Button(ContactsCommandIds.Uncategorize), Button(ContactsCommandIds.ClearCategories)) { Size = MatRibbonSize.Large },
                Toggle(ContactsCommandIds.Favorite, size: MatRibbonSize.Large)),
            new MatRibbonGroup(Id("find"), T("Suchen", "Find")) { Icon = "search", ShrinkOrder = 4 }.Add(
                Button(ContactsCommandIds.Search, MatRibbonSize.Large)));
        if (!hosted)
        {
            home.Add(new MatRibbonGroup("sync", "MatCloud") { Icon = "refresh", ShrinkOrder = 5 }.Add(Button(ContactsCommandIds.Sync, MatRibbonSize.Large)));
        }

        var folder = new MatRibbonTab(Id("folder"), T("Ordner", "Folder")).Add(
            new MatRibbonGroup(Id("groups"), T("Kontaktgruppen", "Contact Groups")) { Icon = "users" }.Add(
                Button(ContactsCommandIds.RenameGroup, MatRibbonSize.Large),
                Button(ContactsCommandIds.DeleteGroup)),
            new MatRibbonGroup(Id("members"), T("Mitglieder", "Members")) { Icon = "user-circle" }.Add(
                Button(ContactsCommandIds.AddMembers, MatRibbonSize.Large),
                Button(ContactsCommandIds.RemoveMembers),
                Button(ContactsCommandIds.EmailGroup)),
            new MatRibbonGroup(Id("tidy"), T("Aufräumen", "Clean Up")) { Icon = "copy" }.Add(
                Button(ContactsCommandIds.Duplicates, MatRibbonSize.Large)),
            new MatRibbonGroup(Id("transfer"), T("Importieren/Exportieren", "Import/Export")) { Icon = "upload" }.Add(
                Button(ContactsCommandIds.Import, MatRibbonSize.Large),
                Button(ContactsCommandIds.Export, MatRibbonSize.Large),
                Button(ContactsCommandIds.Print)));

        var layout = new MatRibbonGroup(Id("layout"), T("Layout", "Layout")) { Icon = "sidebar" }.Add(
            Toggle(ContactsCommandIds.ShowFolders, size: MatRibbonSize.Large),
            Toggle(ContactsCommandIds.ShowCard, size: MatRibbonSize.Large),
            Toggle(ContactsCommandIds.ShowIndex, size: MatRibbonSize.Large));
        var view = new MatRibbonTab(Id("view"), T("Ansicht", "View")).Add(
            new MatRibbonGroup(Id("show"), T("Anzeigen", "Show")) { Icon = "users" }.Add(
                Toggle(ContactsCommandIds.ShowAll, "show", MatRibbonSize.Large),
                Toggle(ContactsCommandIds.ShowFavorites, "show", MatRibbonSize.Large)),
            new MatRibbonGroup(Id("sort"), T("Sortieren nach", "Sort By")) { Icon = "sort" }.Add(
                Toggle(ContactsCommandIds.SortGiven, "sort"),
                Toggle(ContactsCommandIds.SortFamily, "sort"),
                Toggle(ContactsCommandIds.SortCompany, "sort")),
            layout);
        if (!hosted)
        {
            view.Add(new MatRibbonGroup("ribbon", T("Menüband", "Ribbon")) { Icon = "chevron-up" }.Add(Toggle(CommonCommandIds.ToggleRibbon)));
        }

        return [home, folder, view];

        string Id(string id) => prefix is null ? id : $"{prefix}.{id}";
    }
}
