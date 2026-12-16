using ThixContacts.Core;
using ThixOffice.Core.Business;
using ThixOffice.Core.Commands;
using ThixOffice.Core.Models;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Controls;
using ThixOffice.Desktop.Dialogs;
using ThixOffice.Desktop.Shell;
using ThixContacts.Domain;

namespace ThixOffice.Pim.Desktop.People;

/// <summary>What differs between the hosts of the people commands (ThixContacts' window, ThixMail's view "Personen").</summary>
public sealed record PeopleCommandOptions
{
    /// <summary>E-mail to these addresses (null: the system's mail program through mailto:).</summary>
    public Func<IReadOnlyList<string>, Task>? Email { get; init; }

    /// <summary>"Jetzt synchronisieren" (null: no such command) and whether it can run now.</summary>
    public Func<Task>? Sync { get; init; }

    public Func<bool>? CanSync { get; init; }

    /// <summary>The backstage page of "Drucken" (null: no such command).</summary>
    public string? PrintPageId { get; init; }

    /// <summary>The keys of the commands (off where the host routes its own keys: ThixMail's Strg+N is the view's "Neu").</summary>
    public bool WithShortcuts { get; init; } = true;
}

/// <summary>
/// The commands of Outlook's people – what the ribbon, the search "Was möchten Sie tun?", the keys and the context menu run, in ThixContacts' window and in
/// ThixMail's view "Personen" alike. Keys like Outlook's people: Strg+N new contact, Strg+Umschalt+L new group, F2 or Enter edit, Entf delete (with
/// "Rückgängig" in the message bar), Strg+E / Strg+F search, Strg+A all, F9 sync now, Strg+P print. Every change goes through the session (one undoable
/// step each); the dialogs only collect what to do. <paramref name="view"/> answers the view while it is the active one (null: the commands do nothing).
/// </summary>
public static class PeopleCommands
{
    public static void Add(OfficeWindow window, Func<PeopleView?> view, PeopleCommandOptions? options = null)
    {
        options ??= new PeopleCommandOptions();
        PeopleView Editor() => view() ?? throw new BusinessException(T("Die Ansicht „Personen“ ist nicht geöffnet.", "The People view is not open."));
        bool HasOne() => view() is { Current: not null };
        bool HasSome() => view() is { } editor && editor.Selected.Count > 0;
        bool Active() => view() is not null;
        var commands = new OfficeCommandRegistry(); // gathered here, then registered on the window (see the end)

        commands.Add(new OfficeCommand(ContactsCommandIds.New, T("Neuer Kontakt", "New Contact"), () => NewAsync(window, Editor()))
        {
            Icon = "plus",
            Shortcut = "Ctrl+N",
            Description = T("Legt einen neuen Kontakt an.", "Creates a new contact."),
            Keywords = IsGerman ? ["neu", "kontakt", "person", "anlegen", "erstellen", "visitenkarte"] : ["new", "contact", "person", "create", "add", "business card"],
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.NewGroup, T("Neue Kontaktgruppe", "New Contact Group"), () => NewGroupAsync(window, Editor()))
        {
            Icon = "users",
            Shortcut = "Ctrl+Shift+L",
            Description = T("Legt eine Gruppe von Kontakten an, etwa „Team“ oder „Familie“.", "Creates a group of contacts, such as “Team” or “Family”."),
            Keywords = IsGerman ? ["gruppe", "verteiler", "liste", "team"] : ["group", "distribution list", "list", "team"],
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.Edit, T("Bearbeiten", "Edit"), () => EditAsync(window, Editor()))
        {
            Icon = "edit",
            Shortcut = "F2",
            Description = T("Öffnet den gewählten Kontakt zum Bearbeiten.", "Opens the selected contact for editing."),
            Keywords = IsGerman ? ["ändern", "öffnen", "kontakt"] : ["change", "open", "contact"],
            CanExecute = HasOne,
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.Delete, T("Löschen", "Delete"), () => DeleteAsync(window, Editor()))
        {
            Icon = "trash",
            Shortcut = "Delete",
            Description = T("Löscht die ausgewählten Kontakte – „Rückgängig“ holt sie zurück.", "Deletes the selected contacts – “Undo” brings them back."),
            Keywords = IsGerman ? ["entfernen", "kontakt"] : ["remove", "contact"],
            CanExecute = HasSome,
            YieldsToTextField = true,
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.Favorite, T("Favorit", "Favorite"), () =>
        {
            var editor = Editor();
            var on = !(editor.Current?.Data.IsFavorite ?? false);
            editor.Session.SetFavorite(editor.Selected.Select(p => p.Id), on);
        })
        {
            Icon = "star",
            Description = T("Nimmt die ausgewählten Kontakte in die Favoriten auf – oder heraus.", "Adds the selected contacts to the favorites – or removes them."),
            Keywords = IsGerman ? ["favoriten", "stern", "wichtig", "anheften"] : ["favorites", "star", "important", "pin"],
            CanExecute = HasSome,
            IsChecked = () => view() is { Current.Data.IsFavorite: true },
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.Categorize, T("Kategorie zuweisen …", "Assign Category …"), () => CategorizeAsync(window, Editor(), remove: false))
        {
            Icon = "tag",
            Description = T("Gibt den ausgewählten Kontakten eine Kategorie (vorhanden oder neu).", "Gives the selected contacts a category (existing or new)."),
            Keywords = IsGerman ? ["kategorisieren", "kategorie", "farbe", "markieren"] : ["categorize", "category", "color", "mark"],
            CanExecute = HasSome,
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.Uncategorize, T("Kategorie entfernen …", "Remove Category …"), () => CategorizeAsync(window, Editor(), remove: true))
        {
            Icon = "x",
            Description = T("Nimmt den ausgewählten Kontakten eine Kategorie.", "Removes a category from the selected contacts."),
            Keywords = IsGerman ? ["kategorie", "entfernen"] : ["category", "remove"],
            CanExecute = HasSome,
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.ClearCategories, T("Alle Kategorien löschen", "Clear All Categories"), () =>
        {
            var editor = Editor();
            foreach (var category in editor.Selected.SelectMany(p => p.Data.Categories).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                editor.Session.Categorize(editor.Selected.Select(p => p.Id), category, add: false);
            }
        })
        {
            Icon = "clear-format",
            Description = T("Nimmt den ausgewählten Kontakten alle Kategorien.", "Removes all categories from the selected contacts."),
            Keywords = IsGerman ? ["kategorien", "entfernen", "leeren"] : ["categories", "remove", "clear"],
            CanExecute = () => view() is { } editor && editor.Selected.Any(p => p.Data.Categories.Count > 0),
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.Email, T("E-Mail senden", "Send Email"), () =>
        {
            var addresses = Editor().Selected.Select(p => p.Email).Where(e => e.Length > 0).Distinct().ToList();
            return addresses.Count == 0 ? Task.CompletedTask : SendAsync(options, addresses);
        })
        {
            Icon = "mail",
            Description = T("Schreibt den ausgewählten Kontakten eine E-Mail (mit dem E-Mail-Programm des Systems).", "Writes an email to the selected contacts (with the system’s email program)."),
            Keywords = IsGerman ? ["mail", "schreiben", "nachricht", "senden"] : ["mail", "email", "write", "message", "send"],
            CanExecute = () => view() is { } editor && editor.Selected.Any(p => p.Email.Length > 0),
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.Search, T("Personen suchen", "Search People"), () => Editor().FocusSearch())
        {
            Icon = "search",
            Shortcut = "Ctrl+E",
            Description = T("Sucht in Namen, E-Mail-Adressen, Telefonnummern, Firmen und Kategorien.", "Searches names, email addresses, phone numbers, companies and categories."),
            Keywords = IsGerman ? ["suchen", "finden", "filter"] : ["search", "find", "filter"],
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.Find, T("Suchen", "Search"), () => Editor().FocusSearch())
        {
            Icon = "search",
            Shortcut = "Ctrl+F",
            IsSearchable = false,
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.SelectAll, T("Alle auswählen", "Select All"), () => Editor().SelectAll())
        {
            Icon = "check",
            Shortcut = "Ctrl+A",
            Keywords = IsGerman ? ["markieren", "alles"] : ["select", "all"],
            YieldsToTextField = true,
        });
        foreach (var (id, label, sort) in new[]
                 {
                     (ContactsCommandIds.SortGiven, T("Vorname", "First Name"), ContactSort.GivenName),
                     (ContactsCommandIds.SortFamily, T("Nachname", "Last Name"), ContactSort.FamilyName),
                     (ContactsCommandIds.SortCompany, T("Firma", "Company"), ContactSort.Company),
                 })
        {
            commands.Add(new OfficeCommand(id, label, () => Editor().SetSort(sort))
            {
                Icon = "sort-asc",
                Description = F("Sortiert die Liste nach {0}.", "Sorts the list by {0}.", IsGerman ? label : label.ToLowerInvariant()),
                Keywords = IsGerman ? ["sortieren", "reihenfolge", label.ToLowerInvariant()] : ["sort", "order", label.ToLowerInvariant()],
                IsChecked = () => view() is { } editor && editor.Sort == sort,
            });
        }

        commands.Add(new OfficeCommand(ContactsCommandIds.ShowAll, T("Alle Kontakte", "All Contacts"), () => Editor().SetFilter(ContactFilter.All))
        {
            Icon = "users",
            Keywords = IsGerman ? ["alle", "ordner"] : ["all", "folder"],
            IsChecked = () => view() is { Filter.Kind: ContactFilterKind.All },
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.ShowFavorites, T("Favoriten", "Favorites"), () => Editor().SetFilter(ContactFilter.Favorites))
        {
            Icon = "star",
            Keywords = IsGerman ? ["favoriten", "stern", "ordner"] : ["favorites", "star", "folder"],
            IsChecked = () => view() is { Filter.Kind: ContactFilterKind.Favorites },
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.ShowCard, T("Lesebereich", "Reading Pane"), () => Editor().ToggleCard())
        {
            Icon = "sidebar",
            Description = T("Zeigt die Karte des gewählten Kontakts neben der Liste – oder nur die Liste.", "Shows the card of the selected contact beside the list – or only the list."),
            Keywords = IsGerman ? ["karte", "vorschau", "lesebereich", "details"] : ["card", "preview", "reading pane", "details"],
            IsChecked = () => view() is { ShowsCard: true },
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.ShowIndex, T("Alphabet", "Alphabet"), () => Editor().ToggleIndex())
        {
            Icon = "list",
            Description = T("Zeigt die Buchstaben neben der Liste: ein Klick springt zum ersten Kontakt.", "Shows the letters beside the list: a click jumps to the first contact."),
            Keywords = IsGerman ? ["buchstaben", "index", "springen"] : ["letters", "index", "jump"],
            IsChecked = () => view() is { ShowsIndex: true },
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.ShowFolders, T("Ordnerbereich", "Folder Pane"), () => Editor().ToggleFolders())
        {
            Icon = "folder",
            Description = T("Zeigt links die Ordner: alle Kontakte, Favoriten, Gruppen, Kategorien.", "Shows the folders at the left: all contacts, favorites, groups, categories."),
            Keywords = IsGerman ? ["ordner", "gruppen", "navigation"] : ["folders", "groups", "navigation"],
            IsChecked = () => view() is { ShowsFolders: true },
        });

        // groups
        bool InGroup() => view() is { CurrentGroup: not null };
        commands.Add(new OfficeCommand(ContactsCommandIds.RenameGroup, T("Gruppe umbenennen …", "Rename Group …"), () => RenameGroupAsync(window, Editor()))
        {
            Icon = "edit",
            Description = T("Gibt der gewählten Kontaktgruppe einen neuen Namen.", "Gives the selected contact group a new name."),
            Keywords = IsGerman ? ["gruppe", "umbenennen", "name"] : ["group", "rename", "name"],
            CanExecute = InGroup,
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.DeleteGroup, T("Gruppe löschen", "Delete Group"), () => DeleteGroupAsync(window, Editor()))
        {
            Icon = "trash",
            Description = T("Löscht die gewählte Kontaktgruppe – ihre Kontakte bleiben.", "Deletes the selected contact group – its contacts stay."),
            Keywords = IsGerman ? ["gruppe", "löschen", "entfernen"] : ["group", "delete", "remove"],
            CanExecute = InGroup,
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.AddMembers, T("Mitglieder hinzufügen …", "Add Members …"), () => AddMembersAsync(window, Editor()))
        {
            Icon = "plus",
            Description = T("Nimmt Kontakte in eine Gruppe auf – die ausgewählten oder welche aus einer Liste.", "Adds contacts to a group – the selected ones or some from a list."),
            Keywords = IsGerman ? ["gruppe", "mitglied", "hinzufügen", "aufnehmen"] : ["group", "member", "add", "include"],
            CanExecute = () => view() is { } editor && editor.Session.Groups.Count > 0,
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.RemoveMembers, T("Aus der Gruppe entfernen", "Remove from Group"), () =>
        {
            var editor = Editor();
            editor.Session.SetMembers(editor.CurrentGroup!.Id, editor.Selected.Select(p => p.Id), add: false);
        })
        {
            Icon = "minus",
            Description = T("Nimmt die ausgewählten Kontakte aus der gewählten Gruppe (sie bleiben in Ihren Kontakten).", "Removes the selected contacts from the selected group (they stay in your contacts)."),
            Keywords = IsGerman ? ["gruppe", "mitglied", "entfernen"] : ["group", "member", "remove"],
            CanExecute = () => InGroup() && HasSome(),
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.EmailGroup, T("E-Mail an Gruppe", "Email Group"), () =>
        {
            var editor = Editor();
            var addresses = editor.Session.GroupAddresses(editor.CurrentGroup!.Id);
            if (addresses.Count == 0)
            {
                throw new BusinessException(T("Kein Mitglied dieser Gruppe hat eine E-Mail-Adresse.", "No member of this group has an email address."));
            }

            return SendAsync(options, addresses);
        })
        {
            Icon = "mail",
            Description = T("Schreibt allen Mitgliedern der gewählten Gruppe eine E-Mail.", "Writes an email to all members of the selected group."),
            Keywords = IsGerman ? ["gruppe", "mail", "verteiler", "rundmail"] : ["group", "mail", "email", "distribution list"],
            CanExecute = InGroup,
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.Duplicates, T("Dubletten suchen …", "Find Duplicates …"), () => DuplicatesAsync(window, Editor()))
        {
            Icon = "copy",
            Description = T("Findet Kontakte mit demselben Namen, derselben E-Mail-Adresse oder Telefonnummer und führt sie zusammen.", "Finds contacts with the same name, email address or phone number and merges them."),
            Keywords = IsGerman ? ["doppelt", "dubletten", "zusammenführen", "aufräumen", "duplikate"] : ["double", "duplicates", "merge", "clean up"],
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.Merge, T("Zusammenführen …", "Merge …"), () => MergeAsync(window, Editor(), Editor().Selected))
        {
            Icon = "layers",
            Description = T("Führt die ausgewählten Kontakte zu einem zusammen, Feld für Feld.", "Merges the selected contacts into one, field by field."),
            Keywords = IsGerman ? ["zusammenführen", "vereinen", "dubletten"] : ["merge", "combine", "duplicates"],
            CanExecute = () => view() is { } editor && editor.Selected.Count > 1,
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.Import, T("Importieren …", "Import …"), () => ImportAsync(window, Editor()))
        {
            Icon = "upload",
            Description = T("Importiert Kontakte aus einer vCard-Datei (Outlook, Apple, Google) oder einer CSV-Datei.", "Imports contacts from a vCard file (Outlook, Apple, Google) or a CSV file."),
            Keywords = IsGerman ? ["importieren", "vcard", "vcf", "csv", "outlook", "übernehmen", "einlesen"] : ["import", "vcard", "vcf", "csv", "outlook", "read"],
        });
        commands.Add(new OfficeCommand(ContactsCommandIds.Export, T("Exportieren …", "Export …"), () => ExportAsync(window, Editor()))
        {
            Icon = "download",
            Description = T("Speichert Kontakte als vCard- oder CSV-Datei.", "Saves contacts as a vCard or CSV file."),
            Keywords = IsGerman ? ["exportieren", "vcard", "vcf", "csv", "sichern", "weitergeben"] : ["export", "vcard", "vcf", "csv", "back up", "share"],
            CanExecute = () => view() is { } editor && editor.Session.Count > 0,
        });
        if (options.Sync is { } sync)
        {
            commands.Add(new OfficeCommand(ContactsCommandIds.Sync, T("Jetzt synchronisieren", "Sync Now"), sync)
            {
                Icon = "refresh",
                Shortcut = "F9",
                Description = T("Gleicht die Kontakte jetzt mit der MatCloud ab.", "Syncs the contacts with MatCloud now."),
                Keywords = IsGerman ? ["synchronisieren", "sync", "cloud", "abgleichen", "aktualisieren"] : ["synchronize", "sync", "cloud", "refresh", "update"],
                CanExecute = () => Active() && (options.CanSync?.Invoke() ?? true),
            });
        }

        if (options.PrintPageId is { } printPage)
        {
            commands.Add(new OfficeCommand(ContactsCommandIds.Print, T("Drucken", "Print"), () => window.ShowBackstage(printPage))
            {
                Icon = "print",
                Shortcut = "Ctrl+P",
                Description = T("Druckt die Kontakte als Liste oder als Karten – oder speichert sie als PDF.", "Prints the contacts as a list or as cards – or saves them as a PDF."),
                Keywords = IsGerman ? ["drucken", "pdf", "liste", "karten", "papier"] : ["print", "pdf", "list", "cards", "paper"],
            });
        }

        foreach (var command in commands.All)
        {
            // nothing runs while another view of the window is active; the keys only where the host does not route its own
            window.Commands.Add(new OfficeCommand(command.Id, command.Label, () => command.ExecuteAsync())
            {
                Icon = command.Icon,
                Shortcut = options.WithShortcuts ? command.Shortcut : null,
                MacShortcut = options.WithShortcuts ? command.MacShortcut : null,
                Description = command.Description,
                Keywords = command.Keywords,
                CanExecute = () => Active() && command.IsEnabled,
                IsChecked = command.IsChecked is null ? null : () => Active() && command.Checked,
                IsSearchable = command.IsSearchable,
                SearchPenalty = command.SearchPenalty,
                YieldsToTextField = command.YieldsToTextField,
            });
        }
    }

    private static Task SendAsync(PeopleCommandOptions options, IReadOnlyList<string> addresses)
    {
        if (options.Email is { } email)
        {
            return email(addresses);
        }

        Ui.OpenExternal("mailto:" + string.Join(",", addresses));
        return Task.CompletedTask;
    }

    // ---- what the commands do ----

    public static async Task NewAsync(OfficeWindow window, PeopleView editor)
    {
        var dialog = new ContactDialog(editor.Session, null, editor.CurrentGroup?.Id);
        if (await dialog.ShowAsync(window) && dialog.SavedId is { } id)
        {
            editor.Refresh();
            editor.Select(id);
        }
    }

    public static async Task EditAsync(OfficeWindow window, PeopleView editor)
    {
        if (editor.Current is not { } person)
        {
            return;
        }

        var dialog = new ContactDialog(editor.Session, person);
        if (await dialog.ShowAsync(window))
        {
            editor.Refresh();
            editor.Select(person.Id);
        }
    }

    public static Task DeleteAsync(OfficeWindow window, PeopleView editor)
    {
        var people = editor.Selected;
        var count = editor.Session.Delete(people.Select(p => p.Id));
        if (count > 0)
        {
            var text = count == 1 ? F("„{0}“ wurde gelöscht.", "“{0}” was deleted.", people[0].Name) : F("{0} Kontakte wurden gelöscht.", "{0} contacts were deleted.", count);
            window.ShowMessage(text, InfoSeverity.Info, isClosable: true, T("Rückgängig", "Undo"), () =>
            {
                editor.Session.Undo();
                window.ShowMessage(null);
            });
        }

        return Task.CompletedTask;
    }

    public static async Task NewGroupAsync(OfficeWindow window, PeopleView editor)
    {
        string? error = null;
        var name = "";
        while (true)
        {
            var answer = await TextInputDialog.AskAsync(window, T("Neue Kontaktgruppe", "New Contact Group"), T("Name", "Name"), name, T("Anlegen", "Create"), error);
            if (answer is null)
            {
                return;
            }

            try
            {
                var id = editor.Session.CreateGroup(answer);
                if (editor.Selected.Count > 0)
                {
                    editor.Session.SetMembers(id, editor.Selected.Select(p => p.Id), add: true);
                }

                editor.SetFilter(new ContactFilter(ContactFilterKind.Group, id));
                return;
            }
            catch (BusinessException exception)
            {
                name = answer;
                error = exception.Message;
            }
        }
    }

    private static async Task RenameGroupAsync(OfficeWindow window, PeopleView editor)
    {
        var group = editor.CurrentGroup!;
        string? error = null;
        var name = group.Name;
        while (true)
        {
            var answer = await TextInputDialog.AskAsync(window, T("Gruppe umbenennen", "Rename Group"), T("Name", "Name"), name, T("Umbenennen", "Rename"), error);
            if (answer is null)
            {
                return;
            }

            try
            {
                editor.Session.RenameGroup(group.Id, answer);
                return;
            }
            catch (BusinessException exception)
            {
                name = answer;
                error = exception.Message;
            }
        }
    }

    private static async Task DeleteGroupAsync(OfficeWindow window, PeopleView editor)
    {
        var group = editor.CurrentGroup!;
        if (await QuestionDialog.ConfirmAsync(window, T("Gruppe löschen", "Delete Group"), F("Die Gruppe „{0}“ löschen? Ihre {1} Kontakte bleiben.", "Delete the group “{0}”? Its {1} contacts stay.", group.Name, group.Data.Members.Count), T("Löschen", "Delete"), isDestructive: true))
        {
            editor.Session.DeleteGroup(group.Id);
            editor.SetFilter(ContactFilter.All);
        }
    }

    private static async Task AddMembersAsync(OfficeWindow window, PeopleView editor)
    {
        var group = editor.CurrentGroup;
        if (group is null || editor.Selected.Count > 0 && editor.Filter.Kind != ContactFilterKind.Group)
        {
            // the selection of the list into a group: which one?
            var groups = editor.Session.Groups;
            if (editor.Selected.Count > 0)
            {
                var choice = await QuestionDialog.AskAsync(window, T("Zur Gruppe hinzufügen", "Add to Group"), F("{0} Kontakte in welche Gruppe?", "Add {0} contacts to which group?", editor.Selected.Count),
                    [.. groups.Take(6).Select((g, i) => new DialogChoice(g.Name, "user-circle", i == 0 ? "MatButton.Primary" : null, IsDefault: i == 0)), new DialogChoice(T("Abbrechen", "Cancel"), "x", IsCancel: true, IsSeparated: true)]);
                if (choice < 0 || choice >= Math.Min(6, groups.Count))
                {
                    return;
                }

                editor.Session.SetMembers(groups[choice].Id, editor.Selected.Select(p => p.Id), add: true);
                return;
            }

            group = groups[0];
        }

        var dialog = new MembersDialog(editor.Session, group);
        if (await dialog.ShowAsync(window))
        {
            editor.Session.SetMembers(group.Id, dialog.Chosen, add: true);
        }
    }

    private static async Task CategorizeAsync(OfficeWindow window, PeopleView editor, bool remove)
    {
        var categories = remove ? editor.Selected.SelectMany(p => p.Data.Categories).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : editor.Session.Categories;
        var dialog = new CategoryDialog(categories, remove);
        if (await dialog.ShowAsync(window))
        {
            editor.Session.Categorize(editor.Selected.Select(p => p.Id), dialog.Category, add: !remove);
        }
    }

    public static async Task DuplicatesAsync(OfficeWindow window, PeopleView editor)
    {
        var dialog = new DuplicatesDialog(editor.Session.Duplicates());
        if (await dialog.ShowAsync(window) && dialog.Chosen is { } set)
        {
            await MergeAsync(window, editor, set);
        }
    }

    public static async Task MergeAsync(OfficeWindow window, PeopleView editor, IReadOnlyList<ThixOffice.Pim.Model.Person> people)
    {
        var dialog = new MergeDialog(people);
        if (await dialog.ShowAsync(window))
        {
            var kept = editor.Session.Merge(dialog.Order, dialog.Choices);
            editor.Refresh();
            editor.Select(kept);
            window.ShowMessage(F("{0} Kontakte wurden zu einem zusammengeführt.", "{0} contacts were merged into one.", people.Count), InfoSeverity.Success, isClosable: true, T("Rückgängig", "Undo"), () =>
            {
                editor.Session.Undo();
                window.ShowMessage(null);
            });
        }
    }

    /// <summary>"Importieren": a vCard or CSV file chosen by the person.</summary>
    public static async Task ImportAsync(OfficeWindow window, PeopleView editor)
    {
        var path = await OfficeApplication.FileDialogs.PickFileAsync(window, T("Kontakte importieren", "Import Contacts"), SettingsService.SaveFolder, T("vCard oder CSV", "vCard or CSV"), [".vcf", ".vcard", ".csv", ".txt"]);
        if (path is not null)
        {
            await ImportFileAsync(window, editor, path);
        }
    }

    /// <summary>Imports one file (also a .vcf the system handed over): vCard at once, CSV after its columns were matched. The result in the message bar.</summary>
    public static async Task ImportFileAsync(OfficeWindow window, PeopleView editor, string path)
    {
        var file = ContactFiles.Read(path);
        ContactImportResult result;
        if (file.Table is { } table)
        {
            var dialog = new CsvMappingDialog(table);
            if (!await dialog.ShowAsync(window))
            {
                return;
            }

            result = editor.Session.Import(ContactCsv.Import(table, dialog.Mapping), dialog.SkipDuplicates.IsChecked == true);
        }
        else
        {
            result = editor.Session.Import(file.Contacts!, skipDuplicates: true);
        }

        editor.Refresh();
        var text = result.Imported == 1 ? T("1 Kontakt importiert", "1 contact imported") : F("{0} Kontakte importiert", "{0} contacts imported", result.Imported);
        window.ShowMessage(result.Skipped > 0 ? F("{0}, {1} übersprungen (Dubletten oder ohne Namen).", "{0}, {1} skipped (duplicates or without a name).", text, result.Skipped) : text + ".", InfoSeverity.Success, isClosable: true,
            result.Imported > 0 ? T("Rückgängig", "Undo") : null, result.Imported > 0 ? () =>
            {
                editor.Session.Undo();
                window.ShowMessage(null);
            } : null);
    }

    public static async Task ExportAsync(OfficeWindow window, PeopleView editor)
    {
        var selected = editor.Selected;
        var dialog = new ExportDialog(selected.Count, editor.Session.Count);
        if (!await dialog.ShowAsync(window))
        {
            return;
        }

        var people = editor.Session.Export(dialog.OnlySelected.IsChecked == true ? selected.Select(p => p.Id).ToList() : null);
        var extension = ContactFiles.ExtensionOf(dialog.Format);
        var name = (people.Count == 1 ? people[0].Data.NameToShow() : T("Kontakte", "Contacts")) + extension;
        var target = await OfficeApplication.FileDialogs.PickExportTargetAsync(window, name, SettingsService.SaveFolder,
            dialog.Format == ContactExportFormat.Csv ? T("CSV-Datei", "CSV file") : T("vCard-Datei", "vCard file"), extension);
        if (target is null)
        {
            return;
        }

        var written = ContactFiles.Write(target, people, dialog.Format);
        window.ShowMessage(people.Count == 1 ? F("1 Kontakt exportiert: {0}", "1 contact exported: {0}", written) : F("{0} Kontakte exportiert: {1}", "{0} contacts exported: {1}", people.Count, written), InfoSeverity.Success, isClosable: true,
            T("Ordner zeigen", "Show folder"), () => Ui.RevealFile(written));
    }
}
