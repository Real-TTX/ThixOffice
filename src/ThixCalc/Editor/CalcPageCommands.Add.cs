using ThixCalc.Core.Editing;
using ThixCalc.Core.Model;
using ThixCalc.Dialogs;
using ThixCalc.Pages;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;

namespace ThixCalc.Editor;

/// <summary>
/// Seitenlayout's commands (Seitenränder, Ausrichtung, Format, Druckbereich, Drucktitel, Blattoptionen, An Format anpassen,
/// Seite einrichten) and Datei › Drucken (Strg+P) / Exportieren. They act on the active sheet's page setup, one undo step each.
/// </summary>
public static partial class CalcPageCommands
{
    private const double CentimetresPerInch = 2.54;

    public static void Add(OfficeWindow window)
    {
        CalcEditor? Editor() => window.Editor as CalcEditor;
        PageSetup? Setup() => Editor()?.Session.ActiveSheet.PageSetup;
        bool Ready() => Editor() is { Editing.IsEditing: false };
        void Change(Func<PageSetup, PageSetup> change, string? label = null)
        {
            if (Editor() is { } editor && editor.Editing.Commit())
            {
                editor.Session.SetPageSetup(change, label ?? T("Seite einrichten", "Page Setup"));
            }
        }

        var commands = window.Commands;
        commands.Add(new OfficeCommand(CalcCommandIds.Margins, T("Seitenränder", "Margins"), () => { }) { Icon = "margins", CanExecute = Ready, IsSearchable = false });
        foreach (var preset in MarginPresets)
        {
            var (top, bottom, left, right, header, footer) = (preset.Top / CentimetresPerInch, preset.Bottom / CentimetresPerInch, preset.Left / CentimetresPerInch,
                preset.Right / CentimetresPerInch, preset.Header / CentimetresPerInch, preset.Footer / CentimetresPerInch);
            commands.Add(new OfficeCommand($"{CalcCommandIds.Margins}.{preset.Id}", preset.Label, () => Change(setup => setup with
            {
                TopMargin = top, BottomMargin = bottom, LeftMargin = left, RightMargin = right, HeaderMargin = header, FooterMargin = footer,
            }, T("Seitenränder", "Margins")))
            {
                Icon = "margins", CanExecute = Ready, IsChecked = () => Setup() is { } setup && Math.Abs(setup.TopMargin - top) < 0.01 && Math.Abs(setup.LeftMargin - left) < 0.01,
                Keywords = IsGerman ? ["seitenränder", "rand"] : ["margins", "edge"],
            });
        }

        commands.Add(new OfficeCommand(CalcCommandIds.Orientation, T("Ausrichtung", "Orientation"), () => { }) { Icon = "orientation", CanExecute = Ready, IsSearchable = false });
        commands.Add(new OfficeCommand(CalcCommandIds.Portrait, T("Hochformat", "Portrait"), () => Change(setup => setup with { Landscape = false }, T("Ausrichtung", "Orientation")))
        {
            Icon = "file", CanExecute = Ready, IsChecked = () => Setup()?.Landscape == false, Keywords = IsGerman ? ["hochformat", "ausrichtung"] : ["portrait", "orientation"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Landscape, T("Querformat", "Landscape"), () => Change(setup => setup with { Landscape = true }, T("Ausrichtung", "Orientation")))
        {
            Icon = "orientation", CanExecute = Ready, IsChecked = () => Setup()?.Landscape == true, Keywords = IsGerman ? ["querformat", "ausrichtung", "quer drucken"] : ["landscape", "orientation", "print sideways"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PaperSize, T("Format", "Size"), () => { }) { Icon = "file-text", CanExecute = Ready, IsSearchable = false });
        foreach (var size in PaperSizes)
        {
            var code = SheetPaper.All.First(paper => string.Equals(paper.Label, size.Id, StringComparison.OrdinalIgnoreCase)).Code;
            commands.Add(new OfficeCommand($"{CalcCommandIds.PaperSize}.{size.Id}", size.Label, () => Change(setup => setup with { PaperSize = code }, T("Format", "Size")))
            {
                Icon = "file-text", CanExecute = Ready, IsChecked = () => Setup()?.PaperSize == code, Keywords = IsGerman ? ["papier", "format", size.Id] : ["paper", "size", size.Id],
            });
        }

        commands.Add(new OfficeCommand(CalcCommandIds.PrintArea, T("Druckbereich", "Print Area"), () => { }) { Icon = "print", CanExecute = Ready, IsSearchable = false });
        commands.Add(new OfficeCommand(CalcCommandIds.SetPrintArea, T("Druckbereich festlegen", "Set Print Area"), () =>
        {
            if (Editor() is { } editor && editor.Editing.Commit())
            {
                editor.Session.SetPrintArea(editor.Session.Selection);
            }
        })
        {
            Icon = "print", CanExecute = Ready, Keywords = IsGerman ? ["druckbereich", "nur auswahl drucken"] : ["print area", "print selection only"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ClearPrintArea, T("Druckbereich aufheben", "Clear Print Area"), () =>
        {
            if (Editor() is { } editor && editor.Editing.Commit())
            {
                editor.Session.SetPrintArea(null);
            }
        })
        {
            Icon = "x", CanExecute = () => Ready() && EditingSession.PrintAreaOf(Editor()!.Session.ActiveSheet) is not null,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PrintTitles, T("Drucktitel", "Print Titles"), () => Editor() is { } editor && editor.Editing.Commit() ? PageSetupDialog.ShowAsync(window, editor, PageSetupDialog.SheetTab) : Task.CompletedTask)
        {
            Icon = "header", CanExecute = Ready, Keywords = IsGerman ? ["wiederholungszeilen", "überschrift auf jeder seite", "titel"] : ["rows to repeat", "heading on every page", "titles"],
            Description = T("Legt Zeilen fest, die auf jeder gedruckten Seite oben wiederholt werden.", "Sets rows that repeat at the top of every printed page."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PrintGridLines, T("Gitternetzlinien drucken", "Print Gridlines"), () => Change(setup => setup with { PrintGridLines = !setup.PrintGridLines }, T("Gitternetzlinien drucken", "Print Gridlines")))
        {
            Icon = "grid", CanExecute = Ready, IsChecked = () => Setup()?.PrintGridLines == true,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PrintHeadings, T("Überschriften drucken", "Print Headings"), () => Change(setup => setup with { PrintHeadings = !setup.PrintHeadings }, T("Überschriften drucken", "Print Headings")))
        {
            Icon = "header", CanExecute = Ready, IsChecked = () => Setup()?.PrintHeadings == true,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.FitToPage, T("Skalierung", "Scaling"), () => { }) { Icon = "zoom-out", CanExecute = Ready, IsSearchable = false });
        foreach (var fit in FitChoices)
        {
            var (wide, tall) = (fit.Wide, fit.Tall);
            var none = fit.Id == "none";
            commands.Add(new OfficeCommand($"{CalcCommandIds.FitToPage}.{fit.Id}", fit.Label, () => Change(setup => none
                ? setup with { FitToPage = false, Scale = 100 }
                : setup with { FitToPage = true, FitToWidth = wide, FitToHeight = tall }, T("Skalierung", "Scaling")))
            {
                Icon = "zoom-out", CanExecute = Ready, Keywords = IsGerman ? ["auf eine seite", "anpassen", "skalierung"] : ["on one page", "fit", "scaling"],
                IsChecked = () => Setup() is { } setup && (none ? !setup.FitToPage : setup.FitToPage && setup.FitToWidth == wide && setup.FitToHeight == tall),
            });
        }

        commands.Add(new OfficeCommand(CalcCommandIds.PageSetup, T("Seite einrichten …", "Page Setup …"), () => Editor() is { } editor && editor.Editing.Commit() ? PageSetupDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "settings", CanExecute = Ready, Keywords = IsGerman ? ["kopfzeile", "fußzeile", "ränder", "papier", "seitenlayout"] : ["header", "footer", "margins", "paper", "page layout"],
            Description = T("Papier, Ausrichtung, Ränder, Skalierung, Kopf- und Fußzeile und Druckoptionen des Blatts.", "Paper, orientation, margins, scaling, header and footer and print options of the sheet."),
        });

        commands.Add(new OfficeCommand(CalcCommandIds.Print, T("Drucken", "Print"), () =>
        {
            if (Editor()?.Editing.Commit() != false)
            {
                window.ShowBackstage(CalcPrintPage.PageId);
            }
        })
        {
            Icon = "print", Shortcut = "Ctrl+P",
            Description = T("Druckt das Blatt oder die Mappe – mit Vorschau, Druckerwahl und Seitenauswahl.", "Prints the sheet or the workbook – with preview, printer choice and page selection."), Keywords = IsGerman ? ["drucken", "ausdrucken", "drucker", "vorschau"] : ["print", "printout", "printer", "preview"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ExportPdf, T("Als PDF exportieren", "Export as PDF"), () => window.ShowBackstage(CalcExportPage.PageId))
        {
            Icon = "export", Description = T("Speichert die Seiten des Blatts als PDF-Datei.", "Saves the pages of the sheet as a PDF file."), Keywords = IsGerman ? ["pdf", "exportieren", "weitergeben"] : ["pdf", "export", "share"],
        });
    }
}
