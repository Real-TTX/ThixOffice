using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MatDesktop;
using ThixOffice.Desktop.Controls;

namespace ThixOffice.Desktop.Dialogs;

/// <summary>The answers when a MatDrive file was saved by somebody else in between.</summary>
public enum DriveConflictChoice
{
    /// <summary>The document becomes a new file next to the original ("Bericht (2).docx"); nothing is replaced.</summary>
    SaveCopy,

    /// <summary>Decide later: the document stays saved on this computer, marked "Konflikt".</summary>
    Later,

    /// <summary>The document becomes the current version; the one saved in between stays an older version of the file.</summary>
    Overwrite,
}

/// <summary>The answers when a window with a document that is not in MatDrive yet closes.</summary>
public enum PendingUploadChoice
{
    Retry,
    Cancel,
    CloseAnyway,
}

/// <summary>
/// The questions of MatDrive, by the house rule for buttons (one row, positive → negative, the destructive one set apart):
///  - "Datei wurde inzwischen geändert": Als Kopie speichern (the safe default: both versions stay, nobody's work is replaced) ·
///    Später · gap · Überschreiben (danger: the other version stops being the current one – it stays in the file's versions);
///  - "Name schon vergeben": Anderen Namen wählen · gap · Ersetzen (danger);
///  - "Noch nicht hochgeladen" when closing: Erneut versuchen · Abbrechen · gap · Trotzdem schließen (the changes stay on this computer
///    and are uploaded when the document is opened again).
/// </summary>
public static class DriveDialogs
{
    public static string ConflictTitle => T("Datei wurde inzwischen geändert", "File has changed in the meantime");

    public static async Task<DriveConflictChoice> AskConflictAsync(Window owner, string fileName, string message) =>
        await QuestionDialog.AskAsync(owner, ConflictTitle,
            F("{0} Ihre Fassung ist auf diesem Computer gespeichert. Wie möchten Sie „{1}“ in MatDrive speichern?", "{0} Your version is saved on this computer. How do you want to save “{1}” in MatDrive?", message, fileName),
            new DialogChoice(T("Als Kopie speichern", "Save as Copy"), "copy", "MatButton.Primary", IsDefault: true),
            new DialogChoice(T("Später", "Later"), "clock", IsCancel: true),
            new DialogChoice(T("Überschreiben", "Overwrite"), "upload", "MatButton.Danger", IsSeparated: true)) switch
        {
            0 => DriveConflictChoice.SaveCopy,
            2 => DriveConflictChoice.Overwrite,
            _ => DriveConflictChoice.Later,
        };

    /// <summary>"Speichern unter" met a file of the same name: true = replace it.</summary>
    public static async Task<bool> AskReplaceAsync(Window owner, string fileName) =>
        await QuestionDialog.AskAsync(owner, T("Name schon vergeben", "Name already taken"),
            F("In diesem Ordner von MatDrive gibt es schon „{0}“. Möchten Sie die Datei ersetzen? Die bisherige Fassung bleibt als ältere Version erhalten.", "This MatDrive folder already has “{0}”. Do you want to replace the file? The previous version is kept as an older version.", fileName),
            new DialogChoice(T("Anderen Namen wählen", "Choose another name"), "edit", "MatButton.Primary", IsDefault: true, IsCancel: true),
            new DialogChoice(T("Ersetzen", "Replace"), "upload", "MatButton.Danger", IsSeparated: true)) == 1;

    public static async Task<PendingUploadChoice> AskPendingUploadAsync(Window owner, string fileName, string message) =>
        await QuestionDialog.AskAsync(owner, T("Noch nicht in MatDrive", "Not in MatDrive yet"),
            F("„{0}“ ist auf diesem Computer gespeichert, aber noch nicht in MatDrive hochgeladen. {1}", "“{0}” is saved on this computer but not uploaded to MatDrive yet. {1}", fileName, message).TrimEnd() +
            T(" Wenn Sie trotzdem schließen, wird es hochgeladen, sobald Sie es wieder öffnen.", " If you close it anyway, it will be uploaded as soon as you open it again."),
            new DialogChoice(T("Erneut versuchen", "Try again"), "upload", "MatButton.Primary", IsDefault: true),
            new DialogChoice(T("Abbrechen", "Cancel"), "back", IsCancel: true),
            new DialogChoice(T("Trotzdem schließen", "Close anyway"), "x", "MatButton.Danger", IsSeparated: true)) switch
        {
            0 => PendingUploadChoice.Retry,
            2 => PendingUploadChoice.CloseAnyway,
            _ => PendingUploadChoice.Cancel,
        };
}

/// <summary>
/// One line of text to enter (Neuer Ordner, Umbenennen): a field with its label, then OK and Abbrechen in one row below. Returns the
/// text, or null when cancelled. The caller checks it in the business layer and asks again with the error at the field.
/// </summary>
public sealed class TextInputDialog : MatWindow
{
    private readonly TextBox _box = new();
    private readonly MatFormField _field;
    private string? _answer;

    private TextInputDialog(string title, string label, string text, string confirmText, string? error)
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.Use(BackgroundProperty, "Mat.Surface");

        _box.Text = text;
        Avalonia.Automation.AutomationProperties.SetName(_box, label);
        _field = new MatFormField { Label = label, Content = _box, Error = error };
        var ok = new Button { Content = new IconLabel { Icon = "check", Text = confirmText }, IsDefault = true }.Themed("MatButton.Primary");
        var cancel = new Button { Content = new IconLabel { Icon = "x", Text = T("Abbrechen", "Cancel") }, IsCancel = true };
        ok.Click += (_, _) =>
        {
            _answer = _box.Text ?? "";
            Close();
        };
        cancel.Click += (_, _) => Close();
        var heading = new TextBlock { Text = title, FontSize = MatTokens.Type.FsLg, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
        Content = new StackPanel { Margin = new Thickness(24, 22), Children = { heading, _field, new ActionBar { Margin = new Thickness(0, 10, 0, 0), Children = { ok, cancel } } } };
        Opened += (_, _) =>
        {
            _box.Focus();
            var stem = Path.GetFileNameWithoutExtension(text);
            _box.SelectionStart = 0;
            _box.SelectionEnd = stem.Length > 0 ? stem.Length : text.Length;
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        };
    }

    /// <summary>The field (tests type into it).</summary>
    public TextBox Box => _box;

    /// <summary>Asks for a line of text; null when cancelled.</summary>
    public static async Task<string?> AskAsync(Window owner, string title, string label, string text, string confirmText = "OK", string? error = null)
    {
        var dialog = new TextInputDialog(title, label, text, confirmText, error);
        await dialog.ShowDialog(owner);
        return dialog._answer;
    }
}
