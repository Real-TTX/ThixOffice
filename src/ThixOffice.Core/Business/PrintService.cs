using System.Globalization;
using ThixOffice.Core.Infrastructure;
using ThixOffice.Core.Models;
using ThixOffice.Core.Platform;
using ThixOffice.Core.Platform.MacOS;
using ThixOffice.Core.Platform.Windows;

namespace ThixOffice.Core.Business;

/// <summary>
/// "Drucken": the printers of the system, which pages a choice means, and the job itself – after the policy check
/// (<see cref="AccessPolicy.DisablePrinting"/>) and the validation of the input. The system's part is an
/// <see cref="IPrinterSystem"/> (GDI on Windows, CUPS on macOS and Linux). Fields of the errors: <see cref="PrinterField"/>,
/// <see cref="CopiesField"/>, <see cref="PagesField"/>.
/// </summary>
public static class PrintService
{
    public const string PrinterField = "printer";
    public const string CopiesField = "copies";
    public const string PagesField = "pages";
    public const int MaxCopies = 999;

    private static IPrinterSystem? _system;

    /// <summary>The system's printing (tests put a fake here; null: the platform's again).</summary>
    internal static IPrinterSystem System
    {
        get => _system ??= CreatePlatformSystem();
        set => _system = value!;
    }

    /// <summary>True when an administrator turned printing off.</summary>
    public static bool IsDisabled => AccessPolicy.IsPrintingDisabled;

    /// <summary>The printers, the default one first; empty when printing is off or the system has none.</summary>
    public static IReadOnlyList<PrinterInfo> GetPrinters()
    {
        if (IsDisabled)
        {
            return [];
        }

        try
        {
            return [.. System.GetPrinters().OrderByDescending(printer => printer.IsDefault).ThenBy(printer => printer.Name, StringComparer.CurrentCultureIgnoreCase)];
        }
        catch (Exception exception) when (exception is PrintFailedException or DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Warning($"The printers could not be read: {exception.Message}");
            return [];
        }
    }

    /// <summary>
    /// The pages (0-based, in the order given) of a choice: all, the current one, or the text of "Seiten" – numbers and ranges
    /// separated by commas or semicolons ("1-3, 5, 8–10"; a range may run backwards; pages beyond the end are an error).
    /// </summary>
    public static IReadOnlyList<int> PagesOf(PrintRange range, string? custom, int currentPage, int pageCount)
    {
        if (pageCount <= 0)
        {
            throw new BusinessException(T("Das Dokument hat keine Seiten.", "The document has no pages."), PagesField);
        }

        return range switch
        {
            PrintRange.All => [.. Enumerable.Range(0, pageCount)],
            PrintRange.Current => [Math.Clamp(currentPage, 0, pageCount - 1)],
            _ => ParsePages(custom, pageCount),
        };
    }

    /// <summary>Checks the job and hands it to the system; a refusal of the system becomes a <see cref="BusinessException"/>.</summary>
    public static void Print(PrintJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        AccessPolicy.EnsurePrintingAllowed();
        if (string.IsNullOrWhiteSpace(job.PrinterName))
        {
            throw new BusinessException(T("Bitte wählen Sie einen Drucker.", "Please choose a printer."), PrinterField);
        }

        if (job.Copies is < 1 or > MaxCopies)
        {
            throw new BusinessException(F("Die Anzahl der Exemplare muss zwischen 1 und {0} liegen.", "The number of copies must be between 1 and {0}.", MaxCopies), CopiesField);
        }

        if (job.Pages.Count == 0 || job.Pages.Any(page => page < 0 || page >= job.Source.Count))
        {
            throw new BusinessException(T("Diese Seiten gibt es im Dokument nicht.", "The document doesn’t have these pages."), PagesField);
        }

        try
        {
            System.Print(job);
            Log.Info($"Printed {job.Pages.Count} page(s) × {job.Copies}");
        }
        catch (Exception exception) when (exception is PrintFailedException or DllNotFoundException or EntryPointNotFoundException or IOException or UnauthorizedAccessException)
        {
            Log.Warning($"Printing failed: {exception.Message}");
            throw new BusinessException(exception is PrintFailedException ? exception.Message : F("Der Druck ist fehlgeschlagen: {0}", "Printing failed: {0}", exception.Message), PrinterField);
        }
    }

    private static List<int> ParsePages(string? text, int pageCount)
    {
        var pages = new List<int>();
        var parts = (text ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            throw new BusinessException(T("Bitte geben Sie die Seiten an, z. B. 1-3, 5.", "Please enter the pages, e.g. 1-3, 5."), PagesField);
        }

        foreach (var part in parts)
        {
            var bounds = part.Split(['-', '–'], StringSplitOptions.TrimEntries);
            if (bounds.Length > 2 || !TryPage(bounds[0], out var first) || !TryPage(bounds[^1], out var last))
            {
                throw new BusinessException(F("„{0}“ ist keine Seitenangabe. Beispiel: 1-3, 5.", "“{0}” is not a page range. Example: 1-3, 5.", part), PagesField);
            }

            if (Math.Max(first, last) > pageCount)
            {
                throw new BusinessException(pageCount == 1 ? T("Das Dokument hat nur 1 Seite.", "The document has only 1 page.") : F("Das Dokument hat nur {0} Seiten.", "The document has only {0} pages.", pageCount), PagesField);
            }

            var step = last >= first ? 1 : -1;
            for (var page = first; page != last + step; page += step)
            {
                pages.Add(page - 1);
            }
        }

        return pages;
    }

    private static bool TryPage(string text, out int page) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out page) && page >= 1;

    private static IPrinterSystem CreatePlatformSystem()
    {
        if (OperatingSystem.IsWindows())
        {
            return new GdiPrinterSystem();
        }

        return OperatingSystem.IsMacOS() || OperatingSystem.IsLinux() ? new CupsPrinterSystem() : new NoPrinterSystem();
    }
}
