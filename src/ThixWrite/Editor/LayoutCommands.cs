using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;
using ThixWrite.Core.Editing;
using ThixWrite.Core.Model;

namespace ThixWrite.Editor;

/// <summary>
/// Layout › Spalten and Umbrüche, Entwurf › Seitenfarbe, Start › Groß-/Kleinschreibung (Umschalt+F3), Überprüfen › Änderungen annehmen /
/// ablehnen, and the keys German Word users know for paragraphs: Strg+1 / Strg+2 / Strg+5 (Zeilenabstand), Strg+Umschalt+N (Standard),
/// Alt+1 / Alt+2 / Alt+3 (Überschrift 1–3), Strg+M / Strg+Umschalt+M (Einzug), Strg+Umschalt+Eingabe (Spaltenumbruch).
/// </summary>
public static class LayoutCommands
{
    public static IReadOnlyList<(string Id, string Label, int Count, bool? NarrowLeft)> ColumnChoices =>
    [
        ("one", T("Eins", "One"), 1, null), ("two", T("Zwei", "Two"), 2, null), ("three", T("Drei", "Three"), 3, null), ("left", T("Links", "Left"), 2, true), ("right", T("Rechts", "Right"), 2, false),
    ];

    public static IReadOnlyList<(string Id, string Label, SectionStart Start)> SectionBreaks =>
    [
        ("next", T("Nächste Seite", "Next Page"), SectionStart.NextPage), ("continuous", T("Fortlaufend", "Continuous"), SectionStart.Continuous),
        ("even", T("Gerade Seite", "Even Page"), SectionStart.EvenPage), ("odd", T("Ungerade Seite", "Odd Page"), SectionStart.OddPage),
    ];

    public static IReadOnlyList<(string Id, string Label, CaseChange Change)> CaseChoices =>
    [
        ("sentence", T("Satzanfang groß.", "Sentence case."), CaseChange.Sentence), ("lower", T("kleinbuchstaben", "lowercase"), CaseChange.Lower), ("upper", T("GROSSBUCHSTABEN", "UPPERCASE"), CaseChange.Upper),
        ("title", T("Ersten Buchstaben Im Wort Groß", "Capitalize Each Word"), CaseChange.Title), ("toggle", T("gROSS-/kLEINSCHREIBUNG UMKEHREN", "tOGGLE cASE"), CaseChange.Toggle),
    ];

    public static void Add(OfficeWindow window)
    {
        WriteEditor? Editor() => window.Editor as WriteEditor;
        EditingSession? Session() => Editor()?.Session;
        bool HasEditor() => Editor() is not null;
        bool InBody() => Editor() is { IsEditingHeaderFooter: false, IsEditingNote: false };
        void With(Action<EditingSession> action)
        {
            if (Session() is { } session)
            {
                action(session);
            }
        }

        var commands = window.Commands;

        // Layout › Spalten
        commands.Add(new OfficeCommand(WriteCommandIds.Columns, T("Spalten", "Columns"), () => { })
        {
            Icon = "columns", CanExecute = InBody,
            Description = T("Teilt den Text des Abschnitts in Spalten – wie in einer Zeitung.", "Splits the text of the section into columns – like in a newspaper."), Keywords = IsGerman ? ["spalten", "zweispaltig", "dreispaltig", "zeitung", "kolumnen"] : ["columns", "two columns", "three columns", "newspaper"],
        });
        foreach (var (id, label, count, narrowLeft) in ColumnChoices)
        {
            commands.Add(new OfficeCommand($"{WriteCommandIds.Columns}.{id}", label, () => With(session =>
            {
                if (narrowLeft is { } left)
                {
                    session.SetUnequalColumns(left);
                }
                else
                {
                    session.SetColumns(count);
                }
            }))
            {
                Icon = "columns", CanExecute = InBody, IsSearchable = false,
                IsChecked = () => Session() is { } session && session.Document.SectionOf(session.Selection.Start.Block).Properties is var section
                                  && (narrowLeft is null ? section.ColumnCount == count && section.Columns.Count == 0 : section.Columns.Count == 2 && (section.Columns[0].Width < section.Columns[1].Width) == narrowLeft),
            });
        }

        // Layout › Umbrüche
        commands.Add(new OfficeCommand(WriteCommandIds.Breaks, T("Umbrüche", "Breaks"), () => { })
        {
            Icon = "page-break", CanExecute = InBody,
            Description = T("Fügt einen Seiten-, Spalten- oder Abschnittsumbruch ein.", "Inserts a page, column or section break."), Keywords = IsGerman ? ["umbruch", "abschnitt", "abschnittsumbruch", "spaltenumbruch", "seitenumbruch"] : ["break", "section", "section break", "column break", "page break"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.ColumnBreak, T("Spaltenumbruch", "Column Break"), () => With(session => session.InsertColumnBreak()))
        {
            Icon = "page-break", Shortcut = "Ctrl+Shift+Enter", CanExecute = InBody,
            Description = T("Der Text nach der Einfügemarke beginnt in der nächsten Spalte.", "The text after the insertion point starts in the next column."), Keywords = IsGerman ? ["spalte", "umbruch", "spaltenumbruch"] : ["column", "break", "column break"],
        });
        foreach (var (id, label, start) in SectionBreaks)
        {
            commands.Add(new OfficeCommand($"{WriteCommandIds.SectionBreak}.{id}", F("Abschnittsumbruch: {0}", "Section Break: {0}", label), () => With(session => session.InsertSectionBreak(start)))
            {
                Icon = "page-break", CanExecute = InBody,
                Description = F("Beginnt einen neuen Abschnitt ({0}) – mit eigener Seiteneinrichtung, eigenen Spalten, Kopf- und Fußzeilen.", "Starts a new section ({0}) – with its own page setup, columns, headers and footers.", label),
                Keywords = IsGerman ? ["abschnitt", "abschnittsumbruch", label.ToLowerInvariant()] : ["section", "section break", label.ToLowerInvariant()],
            });
        }

        // Entwurf › Seitenfarbe
        commands.Add(new OfficeValueCommand(WriteCommandIds.PageColor, T("Seitenfarbe", "Page Color"), OfficeValueKind.Color,
            () => Session()?.Document.PageColor is { } color ? "#" + color : null,
            value => With(session => session.SetPageColor(string.IsNullOrEmpty(value) ? null : value.TrimStart('#'))))
        {
            Icon = "palette", CanExecute = HasEditor,
            Description = T("Färbt den Hintergrund der Seiten.", "Colors the background of the pages."), Keywords = IsGerman ? ["seitenfarbe", "hintergrund", "farbe", "seite"] : ["page color", "background", "color", "page"],
        });

        // Start › Groß-/Kleinschreibung
        commands.Add(new OfficeCommand(WriteCommandIds.ChangeCase, T("Groß-/Kleinschreibung", "Change Case"), () => With(session => session.CycleCase()))
        {
            Icon = "change-case", Shortcut = "Shift+F3", CanExecute = HasEditor,
            Description = T("Schreibt die Markierung groß, klein oder mit großen Anfangsbuchstaben (Umschalt+F3 wechselt).", "Writes the selection in uppercase, lowercase or with capital initials (Shift+F3 switches)."),
            Keywords = IsGerman ? ["großschreibung", "kleinschreibung", "großbuchstaben", T("kleinbuchstaben", "lowercase"), "groß klein"] : ["uppercase", "lowercase", "capitals", "capitalize", "case"],
        });
        foreach (var (id, label, change) in CaseChoices)
        {
            commands.Add(new OfficeCommand($"{WriteCommandIds.ChangeCase}.{id}", label, () => With(session => session.ChangeCase(change)))
            {
                CanExecute = HasEditor, IsSearchable = false,
            });
        }

        // Überprüfen › Änderungen
        commands.Add(new OfficeCommand(WriteCommandIds.AcceptAllRevisions, T("Alle Änderungen annehmen", "Accept All Changes"), () => With(session => session.AcceptAllRevisions()))
        {
            Icon = "check-circle", CanExecute = () => InBody() && Session()?.HasRevisions == true,
            Description = T("Übernimmt alle nachverfolgten Änderungen in den Text: Eingefügtes bleibt, Gelöschtes verschwindet.", "Takes every tracked change into the text: insertions stay, deletions go."),
            Keywords = IsGerman ? ["änderungen", "annehmen", "überarbeitung", "nachverfolgen", "akzeptieren"] : ["changes", "accept", "revision", "track changes"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.RejectAllRevisions, T("Alle Änderungen ablehnen", "Reject All Changes"), () => With(session => session.RejectAllRevisions()))
        {
            Icon = "x-circle", CanExecute = () => InBody() && Session()?.HasRevisions == true,
            Description = T("Verwirft alle nachverfolgten Änderungen: Eingefügtes verschwindet, Gelöschtes kommt zurück.", "Discards every tracked change: insertions go, deletions come back."),
            Keywords = IsGerman ? ["änderungen", "ablehnen", "überarbeitung", "nachverfolgen", "verwerfen"] : ["changes", "reject", "revision", "track changes", "discard"],
        });

        // The keys of German Word (not offered by the search: the commands they run are).
        void Key(string id, string label, string shortcut, string? macShortcut, Action<EditingSession> action) =>
            commands.Add(new OfficeCommand(id, label, () => With(action)) { Shortcut = shortcut, MacShortcut = macShortcut, CanExecute = HasEditor, IsSearchable = false });

        Key(WriteCommandIds.KeyLineSpacing1, T("Einfacher Zeilenabstand", "Single Line Spacing"), "Ctrl+D1", null, session => session.SetLineSpacing(LineSpacing.Single));
        Key(WriteCommandIds.KeyLineSpacing2, T("Doppelter Zeilenabstand", "Double Line Spacing"), "Ctrl+D2", null, session => session.SetLineSpacing(new LineSpacing(LineSpacingRule.Multiple, 2)));
        Key(WriteCommandIds.KeyLineSpacing15, T("Zeilenabstand 1,5", "Line Spacing 1.5"), "Ctrl+D5", null, session => session.SetLineSpacing(new LineSpacing(LineSpacingRule.Multiple, 1.5)));
        Key(WriteCommandIds.KeyNormal, T("Standard", "Normal"), "Ctrl+Shift+N", null, session => session.ApplyStyle(StyleId(session, "Normal", BuiltInStyles.Normal)));
        Key(WriteCommandIds.KeyHeading1, T("Überschrift 1", "Heading 1"), "Alt+D1", "Ctrl+Alt+D1", session => session.ApplyStyle(StyleId(session, "heading 1", BuiltInStyles.Heading1)));
        Key(WriteCommandIds.KeyHeading2, T("Überschrift 2", "Heading 2"), "Alt+D2", "Ctrl+Alt+D2", session => session.ApplyStyle(StyleId(session, "heading 2", "Heading2")));
        Key(WriteCommandIds.KeyHeading3, T("Überschrift 3", "Heading 3"), "Alt+D3", "Ctrl+Alt+D3", session => session.ApplyStyle(StyleId(session, "heading 3", "Heading3")));
        Key(WriteCommandIds.KeyIndent, T("Einzug vergrößern", "Increase Indent"), "Ctrl+M", "Ctrl+Alt+M", session => session.IncreaseIndent());
        Key(WriteCommandIds.KeyOutdent, T("Einzug verkleinern", "Decrease Indent"), "Ctrl+Shift+M", "Ctrl+Alt+Shift+M", session => session.DecreaseIndent());
    }

    /// <summary>The id of a built-in style in the document (German Word names "heading 1" "berschrift1"), else ThixWrite's id.</summary>
    private static string StyleId(EditingSession session, string name, string fallback) =>
        session.Document.Styles.Styles.FirstOrDefault(style => style.Type == StyleType.Paragraph && string.Equals(style.Name, name, StringComparison.OrdinalIgnoreCase))?.Id ?? fallback;
}
