namespace ThixOffice.Core.Models;

/// <summary>How far an app is with a document type.</summary>
public enum DocumentTypeSupport
{
    /// <summary>The app opens and saves it: the file type is registered with the system (ProgID, "Öffnen mit").</summary>
    Supported = 0,

    /// <summary>Declared for later (the format comes in a later phase): never registered, never offered in a file dialog.</summary>
    Planned = 1,

    /// <summary>
    /// Written only (PDF): "Speichern unter" offers it and writes a copy in it, the document itself stays in its own file and format
    /// (like Word's "PDF (*.pdf)"). Never registered, never opened.
    /// </summary>
    Export = 2,
}

/// <summary>The two kinds of apps of the suite (<see cref="OfficeAppDefinition.Kind"/>).</summary>
public enum OfficeAppKind
{
    /// <summary>A window per document, the file flows of Word (ThixWrite, ThixCalc, ThixShow).</summary>
    Document = 0,

    /// <summary>One main window over the app's own data, kept by the app itself (ThixContacts, later ThixMail).</summary>
    Workspace = 1,
}

/// <summary>
/// A document type of an app. <see cref="ProgId"/> is the Windows class of the type (<c>ThixWrite.Document</c>), the
/// <see cref="Description"/> the name Explorer and Finder show. <see cref="IsDefault"/> is the app's own format (new
/// documents are saved in it); it is still never taken over from another program silently (FileAssociations).
/// </summary>
public sealed record DocumentType(
    string Extension,
    string ProgId,
    string Description,
    DocumentTypeSupport Support = DocumentTypeSupport.Supported,
    bool IsDefault = false,
    string? MimeType = null,
    string? MacTypeIdentifier = null)
{
    private readonly string _description = Description;

    /// <summary>The name of the type in the language of the program (Explorer, Finder, the file dialogs, Speichern unter): German as given, else <see cref="EnglishDescription"/>.</summary>
    public string Description
    {
        get => T(_description, EnglishDescription ?? _description);
        init => _description = value;
    }

    /// <summary>The English name of the type ("Word Document"); the German one stands in when there is none.</summary>
    public string? EnglishDescription { get; init; }

    /// <summary>The extension without the dot, lower case ("docx").</summary>
    public string Name => Extension.TrimStart('.').ToLowerInvariant();

    public bool IsSupported => Support == DocumentTypeSupport.Supported;

    /// <summary>True for a type that is only written as a copy (<see cref="DocumentTypeSupport.Export"/>).</summary>
    public bool IsExport => Support == DocumentTypeSupport.Export;

    /// <summary>
    /// True when a file of this type can carry a password ("Mit Kennwort verschlüsseln"): by default the Office Open XML and OpenDocument types
    /// (.docx, .xlsx, .pptx, .odt, .ods, .odp …, <see cref="Formats.OfficeCrypto.OfficeEncryption.CanEncrypt"/>); a test type may say so itself.
    /// </summary>
    public bool CanEncrypt { get; init; } = Formats.OfficeCrypto.OfficeEncryption.CanEncrypt(Extension);

    /// <summary>PDF, the export type of every app: the pages exactly as laid out.</summary>
    public static DocumentType Pdf { get; } = new(".pdf", "", "PDF", DocumentTypeSupport.Export, MimeType: "application/pdf", MacTypeIdentifier: "com.adobe.pdf");
}

/// <summary>
/// Everything that makes one app of the suite different from the others, as data: id, name, accent, file names, registry
/// keys, bundle id and document types. Every shared service (settings, setup, file types, updates, policies, autostart)
/// takes its names from here instead of being copied per app; <see cref="Infrastructure.AppInfo.Initialize"/> makes it the
/// definition of the running process.
/// </summary>
public sealed record OfficeAppDefinition
{
    /// <summary>A definition; <paramref name="id"/> is lower case (<c>thixwrite</c>), <paramref name="name"/> the product name (<c>ThixWrite</c>).</summary>
    public OfficeAppDefinition(string id, string name, string accent, string description, IReadOnlyList<DocumentType> documentTypes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!name.StartsWith(SuiteMarkPrefix, StringComparison.Ordinal) || !string.Equals(id, name.ToLowerInvariant(), StringComparison.Ordinal))
        {
            throw new ArgumentException($"An app of the suite is called Thix<Suffix> and its id is the name in lower case ({name}, {id}).", nameof(id));
        }

        Id = id;
        Name = name;
        Accent = accent;
        _description = description;
        DocumentTypes = documentTypes;
    }

    /// <summary>The first part of every name and word mark ("Thix"); the rest is drawn in the accent.</summary>
    public const string SuiteMarkPrefix = "Thix";

    /// <summary>The publisher of every app (uninstall entry, copyright).</summary>
    public const string Publisher = "Matthias Schmoldt";

    /// <summary>The GitHub repository that builds every app of the suite.</summary>
    public const string Repository = "Real-TTX/ThixOffice";

    /// <summary>The app id: <c>thixwrite</c>.</summary>
    public string Id { get; }

    /// <summary>The product name: <c>ThixWrite</c>.</summary>
    public string Name { get; }

    /// <summary>The accent of the app (<c>#185ABD</c>): the one literal colour an app has (MatTheme derives everything from it).</summary>
    public string Accent { get; }

    private readonly string _description;
    private readonly string _untitledBaseName = "Dokument";
    private readonly string _blankDocumentLabel = "Leeres Dokument";

    /// <summary>One sentence: what the app is (setup, about page, shortcuts), German as given or <see cref="EnglishDescription"/> – chosen when it is read, after the language is applied.</summary>
    public string Description => T(_description, EnglishDescription ?? _description);

    /// <summary>The English sentence of <see cref="Description"/>.</summary>
    public string? EnglishDescription { get; init; }

    public IReadOnlyList<DocumentType> DocumentTypes { get; }

    /// <summary>
    /// The types "Speichern unter" writes as a copy without the document changing its own file (<see cref="DocumentType.Pdf"/>); each
    /// has <see cref="DocumentTypeSupport.Export"/>. Kept apart from <see cref="DocumentTypes"/>: they are never registered or opened.
    /// </summary>
    public IReadOnlyList<DocumentType> ExportTypes { get; init; } = [];

    /// <summary>The name of a new document before it is saved, numbered per process: "Dokument" → Dokument1, Dokument2 …</summary>
    public string UntitledBaseName
    {
        get => T(_untitledBaseName, EnglishUntitledBaseName);
        init => _untitledBaseName = value;
    }

    /// <summary>The English <see cref="UntitledBaseName"/> ("Document" → Document1).</summary>
    public string EnglishUntitledBaseName { get; init; } = "Document";

    /// <summary>The tile of "Neu" that makes an empty document ("Leeres Dokument", "Leere Arbeitsmappe").</summary>
    public string BlankDocumentLabel
    {
        get => T(_blankDocumentLabel, EnglishBlankDocumentLabel);
        init => _blankDocumentLabel = value;
    }

    /// <summary>The English <see cref="BlankDocumentLabel"/> ("Blank document").</summary>
    public string EnglishBlankDocumentLabel { get; init; } = "Blank document";

    /// <summary>
    /// The default of "Anwendung ins Tray minimieren" (<see cref="AppSettings.MinimizeToTray"/> as long as the user has not chosen; the app's
    /// installer.json offers the same default – a test of each app holds them together). Off by default: an ordinary program ends with its last
    /// window (the editors, ThixContacts, ThixData); an app that has to keep working with its window closed turns it on (ThixMail: new mail must
    /// arrive).
    /// </summary>
    public bool MinimizeToTrayDefault { get; init; }

    /// <summary>
    /// What the app is: a <see cref="OfficeAppKind.Document"/> app (ThixWrite: a window per document, Neu/Öffnen/Speichern, recent list, recovery,
    /// the unsaved prompt) or a <see cref="OfficeAppKind.Workspace"/> app (ThixContacts: ONE main window over the app's own data, no document flows;
    /// <see cref="DocumentTypes"/> are then the types it IMPORTS – a file opened with it is handed to the app, never "opened").
    /// </summary>
    public OfficeAppKind Kind { get; init; } = OfficeAppKind.Document;

    /// <summary>True for a <see cref="OfficeAppKind.Workspace"/> app.</summary>
    public bool IsWorkspace => Kind == OfficeAppKind.Workspace;

    /// <summary>
    /// The app shows system notifications (ThixMail: new mail). On Windows its Start-menu shortcut then carries <see cref="AppUserModelId"/> (toasts of
    /// an unpackaged app need it) and the process uses it too, and the setup registers the URL scheme <see cref="UrlScheme"/> (a click on a toast starts
    /// "&lt;scheme&gt;:…", which the running instance takes over).
    /// </summary>
    public bool ShowsNotifications { get; init; }

    /// <summary>The Windows AppUserModelID of an app with notifications (the bundle id: <c>info.schmoldt.thixmail</c>).</summary>
    public string AppUserModelId => MacBundleId;

    /// <summary>The app's own URL scheme for activations from notifications: <c>thixmail</c>.</summary>
    public string UrlScheme => Id;

    /// <summary>
    /// The app's id at MatCloud (its <c>CloudApps</c>: <c>write</c>, <c>calc</c>, <c>show</c>): its devices sign in as this app and
    /// reach the Drive of their account (MatDrive). Null: the app has no cloud (sign-in, the MatDrive places and the Cloud tab are hidden).
    /// </summary>
    public string? CloudAppId { get; init; }

    /// <summary>True when the app can connect to MatCloud (it has a <see cref="CloudAppId"/>).</summary>
    public bool HasCloud => CloudAppId is not null;

    /// <summary>
    /// What the sign-in at MatCloud is for, the end of "Melden Sie sich an, um …" in the sign-in panel. A document app opens and saves in MatDrive (the
    /// default); a workspace app talks about its data ("Ihre Kontakte auf allen Geräten abzugleichen").
    /// </summary>
    public string CloudPurpose
    {
        get => T(_cloudPurpose, EnglishCloudPurpose);
        init => _cloudPurpose = value;
    }

    /// <summary>The English <see cref="CloudPurpose"/>, the end of "Sign in to …" ("open and save your documents in MatDrive …").</summary>
    public string EnglishCloudPurpose { get; init; } = "open and save your documents in MatDrive – on any computer and in the browser";

    /// <summary>The introduction of Einstellungen › Cloud; null: the one of a document app (MatDrive and its working copies).</summary>
    public string? CloudIntro
    {
        get => _cloudIntro is null ? null : T(_cloudIntro, EnglishCloudIntro ?? _cloudIntro);
        init => _cloudIntro = value;
    }

    /// <summary>The English <see cref="CloudIntro"/>.</summary>
    public string? EnglishCloudIntro { get; init; }

    /// <summary>The message after a sign-in in Einstellungen › Cloud; null: the one of a document app (where the MatDrive documents are).</summary>
    public string? CloudSignedInText
    {
        get => _cloudSignedInText is null ? null : T(_cloudSignedInText, EnglishCloudSignedInText ?? _cloudSignedInText);
        init => _cloudSignedInText = value;
    }

    /// <summary>The English <see cref="CloudSignedInText"/>.</summary>
    public string? EnglishCloudSignedInText { get; init; }

    private readonly string _cloudPurpose = "Ihre Dokumente in MatDrive zu öffnen und zu speichern – auf jedem Computer und im Browser";
    private readonly string? _cloudIntro;
    private readonly string? _cloudSignedInText;

    /// <summary>The part of the name after "Thix", drawn in the accent of the word mark: <c>Write</c>.</summary>
    public string Suffix => Name[SuiteMarkPrefix.Length..];

    /// <summary>The program file on Windows: <c>ThixWrite.exe</c>.</summary>
    public string ExecutableName => Name + ".exe";

    /// <summary>The setup that CI publishes: <c>ThixWriteSetup.exe</c> (the program itself under another name).</summary>
    public string SetupFileName => Name + "Setup.exe";

    /// <summary>The key of the entry in "Installierte Apps" below HKCU (MatLauncher looks for it).</summary>
    public string UninstallKey => $@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{Name}";

    /// <summary>The machine policies (DWORD values): <c>SOFTWARE\Policies\ThixWrite</c> below HKLM.</summary>
    public string PolicyKey => $@"SOFTWARE\Policies\{Name}";

    /// <summary>The bundle id on macOS, also the domain of its configuration profile, the LaunchAgent and the Keychain item.</summary>
    public string MacBundleId => $"info.schmoldt.{Id}";

    /// <summary>The update manifest in the rolling releases: <c>thixwrite-update.json</c>.</summary>
    public string ManifestFileName => $"{Id}-update.json";

    /// <summary>The zipped Mac app of one architecture (the update package): <c>ThixWrite-macOS-arm64.zip</c>.</summary>
    public string MacPackageFileName(string architecture) => $"{Name}-macOS-{architecture}.zip";

    /// <summary>The variable that points a development run to a data folder of its own: <c>THIXWRITE_DATA_DIR</c>.</summary>
    public string DataDirectoryVariable => Name.ToUpperInvariant() + "_DATA_DIR";

    /// <summary>The variable that makes the UI tests keep their pictures: <c>THIXWRITE_SCREENSHOTS</c>.</summary>
    public string ScreenshotsVariable => Name.ToUpperInvariant() + "_SCREENSHOTS";

    /// <summary>The icon file of the documents, written next to the program (the single-file exe carries only the app's icon).</summary>
    public string DocumentIconFileName => Name + "-Document.ico";

    /// <summary>The types the app opens and saves now.</summary>
    public IReadOnlyList<DocumentType> SupportedTypes => DocumentTypes.Where(type => type.IsSupported).ToList();

    /// <summary>The app's own format; a planned one until its reader exists (then <see cref="SaveType"/> is the first supported type).</summary>
    public DocumentType DefaultType => DocumentTypes.FirstOrDefault(type => type.IsDefault) ?? DocumentTypes[0];

    /// <summary>The type a new document is saved in: the default type when it is supported, otherwise the first supported one.</summary>
    public DocumentType SaveType => DefaultType.IsSupported ? DefaultType : SupportedTypes.FirstOrDefault() ?? DefaultType;

    /// <summary>What "Speichern unter" offers: the supported types, then the export types.</summary>
    public IReadOnlyList<DocumentType> SaveAsTypes => [.. SupportedTypes, .. ExportTypes];

    /// <summary>The export type of a file name ("Bericht.pdf"), or null.</summary>
    public DocumentType? ExportTypeOf(string path)
    {
        var extension = Path.GetExtension(path);
        return ExportTypes.FirstOrDefault(type => string.Equals(type.Extension, extension, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The supported type of a file name, or null.</summary>
    public DocumentType? SupportedTypeOf(string path)
    {
        var extension = Path.GetExtension(path);
        return SupportedTypes.FirstOrDefault(type => string.Equals(type.Extension, extension, StringComparison.OrdinalIgnoreCase));
    }
}
