using ThixData.Access;
using ThixData.Core.Editing;
using ThixData.Core.Formats;
using ThixData.Core.Model;
using ThixData.Core.Store;
using ThixOffice.Core.Documents;
using ThixOffice.Core.Models;

namespace ThixData.Core.Documents;

/// <summary>
/// A database as a document of ThixOffice: its <see cref="Session"/> on a working copy. Reading sniffs the file (SQLite's header, Jet's or ACE's
/// page 0); writing produces the file of the save type – a SQLite file from the working copy, an Access file by rewriting only the changed
/// tables of the file it was read from (forms, reports, macros, modules and everything else stay byte for byte) or from an empty Access file.
/// After a save into the other family (Access ⇄ SQLite) the document reads its new file again (the rules of the format change with it).
/// </summary>
public sealed class DataDocument : OfficeDocument, IDisposable
{
    /// <summary>The first bytes of every SQLite file.</summary>
    private static readonly byte[] SqliteHeader = "SQLite format 3\0"u8.ToArray();

    private DataSession _session;

    /// <summary>The Access file the working copy came from (the base of the next save into Access), or null.</summary>
    private byte[]? _accessFile;

    /// <summary>A new, empty database ("Leere Datenbank": an Access database with the table "Tabelle1", its key "ID" an AutoWert).</summary>
    public DataDocument(string untitledName)
        : base(untitledName)
    {
        _session = CreateBlank();
    }

    /// <summary>The session of the working copy (a new one after a format change).</summary>
    public DataSession Session => _session;

    /// <summary>The session was replaced (a file read into the document, a save into the other format family).</summary>
    public event EventHandler? SessionReplaced;

    /// <summary>What the file had that ThixData keeps but does not show (the opening warning), or null.</summary>
    public string? Notes { get; private set; }

    /// <summary>The table the window opens first (a new database: Tabelle1; the sample: Kunden), or null.</summary>
    public string? StartTable { get; set; } = FirstTableName;

    /// <summary>The format of the database as it is now.</summary>
    public DatabaseFormat Format => _session.Format;

    public override bool CanUndo => _session.CanUndo;

    public override bool CanRedo => _session.CanRedo;

    public override void Undo() => _session.Undo();

    public override void Redo() => _session.Redo();

    /// <summary>The name of a blank database's first table.</summary>
    public static string FirstTableName => T("Tabelle1", "Table1");

    private DataSession CreateBlank()
    {
        var store = DataStore.CreateEmpty();
        var table = BlankTable(FirstTableName);
        var session = new DataSession(store, new DatabaseSchema(DatabaseFormat.Accdb, [table]));
        session.BuildTable(table, []);
        Attach(session);
        return session;
    }

    /// <summary>The table Access makes for "Erstellen › Tabelle": one field "ID", an AutoWert and the primary key.</summary>
    public static TableSchema BlankTable(string name) =>
        new(name, [new FieldSchema("ID", FieldType.Long) { IsAutoNumber = true }])
        {
            Indexes = [new IndexSchema("PrimaryKey", [new IndexColumn("ID")], IsUnique: true, IsPrimary: true)],
        };

    private void Attach(DataSession session)
    {
        session.Changed += (_, _) =>
        {
            if (!_quiet)
            {
                OnContentChanged();
            }
        };
        session.StateChanged += (_, _) => RaiseChanged();
    }

    private bool _quiet;

    /// <summary>
    /// Fills the database without making it unsaved and without undo steps (the sample of the snapshots and the self test); the views start
    /// afresh afterwards.
    /// </summary>
    public void Fill(Action<DataSession> fill)
    {
        _quiet = true;
        try
        {
            fill(_session);
            _session.ClearUndo();
            _session.MarkSaved();
        }
        finally
        {
            _quiet = false;
        }

        SessionReplaced?.Invoke(this, EventArgs.Empty);
        RaiseChanged();
    }

    private void Replace(DataSession session, byte[]? accessFile, string? notes)
    {
        var old = _session;
        _session = session;
        _accessFile = accessFile;
        Notes = notes;
        Attach(session);
        if (!ReferenceEquals(old, session))
        {
            old.Dispose();
        }

        SessionReplaced?.Invoke(this, EventArgs.Empty);
        RaiseChanged();
    }

    /// <summary>True for the first bytes of a SQLite file.</summary>
    public static bool IsSqlite(ReadOnlySpan<byte> header) => header.Length >= 16 && header[..16].SequenceEqual(SqliteHeader);

    protected override void Read(Stream stream) => ReadFrom(stream, OpeningPath, null);

    protected override void Read(Stream stream, string? password) => ReadFrom(stream, OpeningPath, password);

    private void ReadFrom(Stream stream, string? path, string? password = null)
    {
        var header = new byte[32];
        var read = stream.Read(header, 0, header.Length);
        stream.Position = 0;
        if (IsSqlite(header.AsSpan(0, read)))
        {
            var store = path is not null && new FileInfo(path + "-wal") is { Exists: true, Length: > 0 }
                ? DataStore.FromSqliteFile(path) // the write-ahead log holds changes the file does not have yet
                : DataStore.FromSqliteStream(stream);
            try
            {
                var schema = SqliteSchema.Read(store);
                _writeAheadLog = read > 18 && header[18] == 2;
                StartTable = null;
        Replace(new DataSession(store, schema), null, null);
            }
            catch
            {
                store.Dispose();
                throw;
            }

            return;
        }

        if (AccessFiles.IsAccess(header.AsSpan(0, read)))
        {
            var bytes = stream is MemoryStream memory && memory.TryGetBuffer(out var buffer) && buffer.Offset == 0 && buffer.Count == memory.Length
                ? buffer.ToArray()
                : ReadAll(stream);
            var (session, notes) = AccessFiles.Read(bytes, password);
            _accessPassword = password;
            StartTable = null;
            Replace(session, bytes, notes);
            return;
        }

        throw new InvalidDataException(T("Die Datei ist weder eine Access- noch eine SQLite-Datenbank.", "The file is neither an Access nor a SQLite database."));
    }

    private bool _writeAheadLog;

    /// <summary>The database password of the Access file it came from (Jet 4), kept for its next save.</summary>
    private string? _accessPassword;

    private static byte[] ReadAll(Stream stream)
    {
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    protected override void Write(Stream stream) => Write(stream, FileType ?? ThixDataApp.Definition.SaveType);

    protected override void Write(Stream stream, DocumentType type)
    {
        if (ThixDataApp.IsSqliteExtension(type.Extension))
        {
            if (_session.IsSqliteFile)
            {
                _session.Store.WriteSqlite(stream, _writeAheadLog);
                return;
            }

            AccessFiles.WriteSqlite(_session, stream);
            return;
        }

        var format = string.Equals(type.Extension, ".mdb", StringComparison.OrdinalIgnoreCase) ? DatabaseFormat.Mdb : DatabaseFormat.Accdb;
        var bytes = AccessFiles.Write(_session, _accessFile, format, _accessPassword);
        stream.Write(bytes);
        _pendingAccessFile = bytes;
    }

    private byte[]? _pendingAccessFile;

    protected override void OnSaved(DocumentType type)
    {
        var sqlite = ThixDataApp.IsSqliteExtension(type.Extension);
        if (sqlite == _session.IsSqliteFile)
        {
            if (!sqlite && _pendingAccessFile is not null)
            {
                _accessFile = _pendingAccessFile;
                var format = string.Equals(type.Extension, ".mdb", StringComparison.OrdinalIgnoreCase) ? DatabaseFormat.Mdb : DatabaseFormat.Accdb;
                AccessFiles.Refresh(_session, _accessFile, format, _accessPassword);
            }

            _pendingAccessFile = null;
            _session.MarkSaved();
            return;
        }

        // another family: the document is the new file now – read it again (its rules and SQL dialect change)
        _pendingAccessFile = null;
        if (FilePath is not { } path || !File.Exists(path))
        {
            return;
        }

        using var file = new MemoryStream(File.ReadAllBytes(path));
        ReadFrom(file, path);
    }

    public void Dispose() => _session.Dispose();

    /// <summary>The table names, field counts and rows of the database, for a quick look (tests, self test).</summary>
    public string Describe() => string.Join("; ", _session.Schema.Tables.Select(t => $"{t.Name}({t.Fields.Count}): {_session.CountRows(t.Name, RowQuery.All)}"));

    /// <summary>Raises the warning text of a document that came from Access with content ThixData keeps but does not open.</summary>
    internal static string? NotesOf(DatabaseSchema schema)
    {
        if (schema.Objects.Count == 0)
        {
            return null;
        }

        var groups = schema.Objects.GroupBy(o => o.Kind).Select(g => $"{g.Count()} {(g.Count() == 1 ? Singular(g.Key) : Plural(g.Key))}");
        return T($"Diese Datenbank enthält {string.Join(", ", groups)}. ThixData zeigt sie nicht an, behält sie beim Speichern aber unverändert.",
            $"This database contains {string.Join(", ", groups)}. ThixData doesn’t show them, but keeps them unchanged when saving.");
    }

    private static string Singular(DatabaseObjectKind kind) => kind switch
    {
        DatabaseObjectKind.Form => T("Formular", "form"),
        DatabaseObjectKind.Report => T("Bericht", "report"),
        DatabaseObjectKind.Macro => T("Makro", "macro"),
        DatabaseObjectKind.Module => T("Modul", "module"),
        _ => T("Verknüpfte Tabelle", "linked table"),
    };

    private static string Plural(DatabaseObjectKind kind) => kind switch
    {
        DatabaseObjectKind.Form => T("Formulare", "forms"),
        DatabaseObjectKind.Report => T("Berichte", "reports"),
        DatabaseObjectKind.Macro => T("Makros", "macros"),
        DatabaseObjectKind.Module => T("Module", "modules"),
        _ => T("Verknüpfte Tabellen", "linked tables"),
    };

    /// <summary>
    /// What the database loses when it is saved as <paramref name="type"/>, in German (empty: nothing). Access files: saved queries are written
    /// (new, changed, renamed, deleted) – only SQL Access cannot store as a query is named: in the file it came from such a query keeps its old
    /// version, a new one stays out; a new Access file (another version, a new database) gets none of the forms, reports, macros and modules, and a
    /// SQLite database's views (SQLite's SQL) do not become Access queries. SQLite files: <see cref="AccessFiles.SqliteLosses"/>.
    /// </summary>
    public IReadOnlyList<string> SaveLosses(DocumentType type)
    {
        var schema = _session.Schema;
        if (ThixDataApp.IsSqliteExtension(type.Extension))
        {
            return _session.IsSqliteFile ? [] : AccessFiles.SqliteLosses(schema);
        }

        var format = string.Equals(type.Extension, ".mdb", StringComparison.OrdinalIgnoreCase) ? DatabaseFormat.Mdb : DatabaseFormat.Accdb;
        var losses = new List<string>();
        static string Names(IReadOnlyCollection<string> names) => string.Join(", ", names.Take(5).Select(n => T($"„{n}“", $"“{n}”"))) + (names.Count > 5 ? " …" : string.Empty);
        var sameFile = _accessFile is not null && _session.Format == format;
        if (!schema.UsesAccessSql)
        {
            var views = schema.Queries.Select(q => q.Name).ToList();
            if (views.Count > 0)
            {
                losses.Add(T($"{views.Count} {(views.Count == 1 ? "Abfrage" : "Abfragen")} ({Names(views)}) – SQLite-Sichten übernimmt ThixData nicht als Access-Abfragen",
                    $"{views.Count} {(views.Count == 1 ? "query" : "queries")} ({Names(views)}) – ThixData doesn’t take over SQLite views as Access queries"));
            }
        }
        else
        {
            foreach (var query in schema.Queries)
            {
                var source = sameFile ? query.Source as AccessQuery : null;
                if (AccessFiles.QueryProblem(query, source) is { } problem)
                {
                    losses.Add(source is not null
                        ? T($"Abfrage „{query.Name}“ – die Datei behält ihren alten Stand: {problem}", $"Query “{query.Name}” – the file keeps its old version: {problem}")
                        : T($"Abfrage „{query.Name}“ fehlt in der Datei: {problem}", $"Query “{query.Name}” is left out of the file: {problem}"));
                }
            }
        }

        if (!sameFile && schema.Objects.Count > 0)
        {
            losses.Add(T($"{schema.Objects.Count} Formulare, Berichte, Makros oder Module", $"{schema.Objects.Count} forms, reports, macros or modules"));
        }

        return losses;
    }

    /// <summary>Throws when the document cannot be saved as <paramref name="type"/> (nothing at the moment; kept for the editor's question).</summary>
    public static void CheckSaveType(DocumentType type)
    {
        if (!ThixDataApp.Definition.SupportedTypes.Contains(type))
        {
            throw new BusinessException(T($"ThixData kann nicht als {type.Description} speichern.", $"ThixData can’t save as {type.Description}."));
        }
    }
}
