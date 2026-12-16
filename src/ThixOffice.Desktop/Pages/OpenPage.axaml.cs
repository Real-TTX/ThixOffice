using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ThixOffice.Core.Business;
using ThixOffice.Core.Models;
using ThixOffice.Desktop.Controls;
using ThixOffice.Desktop.Shell;

namespace ThixOffice.Desktop.Pages;

/// <summary>A row of "Zuletzt verwendet" as the list shows it (a MatDrive document has a cloud for its icon).</summary>
public sealed record RecentRow(string Path, string FileName, string Folder, string State, bool IsPinned, bool Exists, bool IsInDrive = false)
{
    public string Icon => !Exists ? "alert" : IsInDrive ? "cloud" : "file-text";
}

/// <summary>The places of Öffnen and Speichern unter.</summary>
public enum DocumentPlace
{
    Recent,
    Drive,
    Computer,
}

/// <summary>
/// Datei › Öffnen: the places "Zuletzt verwendet" (search, sort, pin, show in the folder, remove from the list, remove the ones that
/// are gone; MatDrive documents open from the Drive), "MatDrive" (<see cref="DriveBrowser"/>) and "Dieser PC" (Durchsuchen, recent
/// folders). Every change of the list goes through <see cref="RecentDocuments"/>.
/// </summary>
public partial class OpenPage : UserControl
{
    private const int FolderCount = 6;

    private readonly OfficeWindow? _window;

    /// <summary>For the XAML previewer.</summary>
    public OpenPage()
    {
        InitializeComponent();
    }

    public OpenPage(OfficeWindow window)
        : this()
    {
        _window = window;
        SortChoice.SelectedIndex = 0;
        SearchBox.TextChanged += (_, _) => Refresh();
        SortChoice.SelectionChanged += (_, _) => Refresh();
        List.SelectionChanged += (_, _) => UpdateActions();
        List.DoubleTapped += async (_, _) => await OpenSelectedAsync();
        List.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await OpenSelectedAsync();
            }
        };
        RecentDocuments.Changed += OnRecentChanged;
        DetachedFromVisualTree += (_, _) => RecentDocuments.Changed -= OnRecentChanged;
        DrivePlaceItem.IsVisible = CloudService.IsAvailable;
        Places.SelectionChanged += (_, _) => ShowPlace(PlaceOf(Places.SelectedItem));
        var folders = RecentDocuments.RecentFolders(FolderCount);
        FoldersSection.IsVisible = folders.Count > 0;
        Folders.ItemsSource = folders.Select(folder => SaveAsPage.FolderButton(folder, F("Öffnen aus {0}", "Open from {0}", folder), () => BrowseAsync(folder))).ToList();
        Refresh();
        Places.SelectedItem = RecentPlaceItem;
    }

    /// <summary>The rows shown (tests).</summary>
    public IReadOnlyList<RecentRow> Rows { get; private set; } = [];

    /// <summary>The place shown.</summary>
    public DocumentPlace Place { get; private set; }

    /// <summary>The MatDrive place once it was shown (tests, snapshots).</summary>
    public DriveBrowser? Drive => DrivePlace.Content as DriveBrowser;

    /// <summary>Chooses the row of <paramref name="path"/> (tests, snapshots).</summary>
    public void Select(string path) => List.SelectedItem = Rows.FirstOrDefault(row => row.Path == path);

    /// <summary>Shows a place (the list of places follows).</summary>
    public void ShowPlace(DocumentPlace place)
    {
        if (place == DocumentPlace.Drive && !DrivePlaceItem.IsVisible)
        {
            place = DocumentPlace.Recent;
        }

        Place = place;
        Places.SelectedItem = place switch
        {
            DocumentPlace.Drive => DrivePlaceItem,
            DocumentPlace.Computer => ComputerPlaceItem,
            _ => RecentPlaceItem,
        };
        RecentPlace.IsVisible = place == DocumentPlace.Recent;
        ComputerPlace.IsVisible = place == DocumentPlace.Computer;
        DrivePlace.IsVisible = place == DocumentPlace.Drive;
        if (place == DocumentPlace.Drive && DrivePlace.Content is null && _window is not null)
        {
            DrivePlace.Content = new DriveBrowser(_window, DriveBrowserMode.Open);
        }
    }

    private DocumentPlace PlaceOf(object? item) =>
        ReferenceEquals(item, DrivePlaceItem) ? DocumentPlace.Drive : ReferenceEquals(item, ComputerPlaceItem) ? DocumentPlace.Computer : DocumentPlace.Recent;

    private RecentRow? Selected => List.SelectedItem as RecentRow;

    private void OnRecentChanged(object? sender, EventArgs e) => Ui.Post(Refresh);

    private void Refresh()
    {
        var selectedPath = Selected?.Path;
        var order = SortChoice.SelectedIndex == 1 ? RecentDocumentOrder.Name : RecentDocumentOrder.LastOpened;
        Rows = RecentDocuments.List(SearchBox.Text, order).Select(ToRow).ToList();
        List.ItemsSource = Rows;
        List.SelectedItem = Rows.FirstOrDefault(row => row.Path == selectedPath);
        var hasAny = RecentDocuments.List().Count > 0;
        EmptyText.Text = hasAny
            ? T("Kein zuletzt verwendetes Dokument passt zur Suche.", "No recent document matches the search.")
            : T("Noch keine Dokumente. Was Sie öffnen oder speichern, erscheint hier – angeheftete Dokumente bleiben oben.", "No documents yet. What you open or save appears here – pinned documents stay at the top.");
        EmptyText.IsVisible = Rows.Count == 0;
        RemoveMissingButton.IsVisible = Rows.Any(row => !row.Exists);
        UpdateActions();
    }

    private void UpdateActions()
    {
        var selected = Selected;
        OpenButton.IsEnabled = selected is { Exists: true };
        PinButton.IsEnabled = selected is not null;
        RevealButton.IsEnabled = selected is { Exists: true, IsInDrive: false };
        RevealButton.IsVisible = selected is not { IsInDrive: true };
        RemoveButton.IsEnabled = selected is not null;
        PinLabel.Text = selected?.IsPinned == true ? T("Lösen", "Unpin") : T("Anheften", "Pin");
    }

    private static RecentRow ToRow(RecentDocumentItem item) => new(
        item.Document.Path,
        item.Document.FileName,
        item.Document.Folder,
        item.Exists ? Ui.FormatDateTime(item.Document.LastOpened) : item.Document.IsInDrive ? T("Nicht angemeldet", "Not signed in") : T("Nicht gefunden", "Not found"),
        item.Document.IsPinned,
        item.Exists,
        item.Document.IsInDrive);

    private async Task OpenSelectedAsync()
    {
        if (Selected is not { Exists: true } row || _window is null || RecentDocuments.Find(row.Path) is not { } entry)
        {
            return;
        }

        if (!entry.IsInDrive)
        {
            _window.Backstage.Close();
        }

        if (await OfficeApplication.Instance.OpenRecentAsync(entry, _window) is not null)
        {
            _window.Backstage.Close();
        }
    }

    private async Task BrowseAsync(string? folder)
    {
        if (_window is null)
        {
            return;
        }

        var files = await OfficeApplication.FileDialogs.PickFilesToOpenAsync(_window, folder ?? DocumentService.SuggestedFolder(_window.Document));
        if (files.Count > 0)
        {
            _window.Backstage.Close();
            await OfficeApplication.Instance.OpenFilesAsync(files, _window);
        }
    }

    private async void OnBrowseClick(object? sender, RoutedEventArgs e) => await BrowseAsync(null);

    private async void OnOpenClick(object? sender, RoutedEventArgs e) => await OpenSelectedAsync();

    private void OnPinClick(object? sender, RoutedEventArgs e) => Guard(() =>
    {
        if (Selected is { } row)
        {
            RecentDocuments.Pin(row.Path, !row.IsPinned);
        }
    });

    private void OnRevealClick(object? sender, RoutedEventArgs e)
    {
        if (Selected is { Exists: true, IsInDrive: false } row)
        {
            Ui.RevealFile(row.Path);
        }
    }

    private void OnRemoveClick(object? sender, RoutedEventArgs e) => Guard(() =>
    {
        if (Selected is { } row)
        {
            RecentDocuments.Remove(row.Path);
            Message.Show(row.IsInDrive
                ? F("„{0}“ steht nicht mehr in der Liste. In MatDrive bleibt es, wo es ist.", "“{0}” is no longer in the list. In MatDrive it stays where it is.", row.FileName)
                : F("„{0}“ steht nicht mehr in der Liste. Die Datei selbst bleibt, wo sie ist.", "“{0}” is no longer in the list. The file itself stays where it is.", row.FileName), InfoSeverity.Info);
        }
    });

    private void OnRemoveMissingClick(object? sender, RoutedEventArgs e) => Guard(() =>
    {
        var removed = RecentDocuments.RemoveMissing();
        Message.Show(removed == 1 ? T("Ein nicht gefundenes Dokument wurde aus der Liste entfernt.", "One document that was not found was removed from the list.") : F("{0} nicht gefundene Dokumente wurden aus der Liste entfernt.", "{0} documents that were not found were removed from the list.", removed), InfoSeverity.Info);
    });

    private void Guard(Action action)
    {
        try
        {
            Message.Hide();
            action();
        }
        catch (BusinessException exception)
        {
            Message.Show(exception.Message, InfoSeverity.Error);
        }
    }
}
