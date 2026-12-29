using Microsoft.Data.Sqlite;
using ThixOffice.Core.Business;
using ThixOffice.Core.Infrastructure;

namespace ThixData.Core.Store;

/// <summary>
/// The working copy of one open database: a SQLite file of its own in the working folder (never the user's file). A SQLite database is copied
/// into it as it is; an Access database is read into it table by table. Everything the window does – showing rows, sorting, filtering,
/// queries, changes – runs on this copy; saving writes the user's file from it. Not thread-safe: the session uses it from the UI thread.
/// </summary>
public sealed class DataStore : IDisposable
{
    private static string? _workingDirectoryForTests;
    private readonly SqliteConnection _connection;
    private bool _disposed;

    private DataStore(string path)
    {
        Path = path;
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _connection.Open();
        Execute("PRAGMA journal_mode = MEMORY; PRAGMA synchronous = OFF; PRAGMA temp_store = FILE; PRAGMA foreign_keys = ON; PRAGMA recursive_triggers = ON;");
    }

    /// <summary>The folder of the working copies (in the temporary folder, on Linux one for each user; tests may point it elsewhere).</summary>
    public static string WorkingDirectory
    {
        get => _workingDirectoryForTests ?? LinuxFiles.TemporaryFolder("ThixData");
        set => _workingDirectoryForTests = value;
    }

    /// <summary>The working copy's file.</summary>
    public string Path { get; }

    internal SqliteConnection Connection => _connection;

    /// <summary>A new, empty working copy.</summary>
    public static DataStore CreateEmpty() => new(NewPath());

    /// <summary>A working copy holding the bytes of a SQLite file (the whole file in <paramref name="stream"/>).</summary>
    public static DataStore FromSqliteStream(Stream stream)
    {
        var path = NewPath();
        using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        {
            stream.CopyTo(target);
        }

        return OpenChecked(path);
    }

    /// <summary>
    /// A working copy of the SQLite file at <paramref name="source"/> through SQLite's backup (what a write-ahead log next to it holds is part of
    /// the copy). The file itself is only read.
    /// </summary>
    public static DataStore FromSqliteFile(string source)
    {
        var path = NewPath();
        using (var from = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = source, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        {
            from.Open();
            using var to = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            to.Open();
            from.BackupDatabase(to);
        }

        return OpenChecked(path);
    }

    private static DataStore OpenChecked(string path)
    {
        DataStore? store = null;
        try
        {
            store = new DataStore(path);
            var result = store.Scalar("PRAGMA quick_check") as string;
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(T("Die SQLite-Datenbank ist beschädigt.", "The SQLite database is damaged."));
            }

            // a working copy never keeps a write-ahead log
            store.Execute("PRAGMA journal_mode = MEMORY;");
            return store;
        }
        catch (SqliteException exception)
        {
            store?.Dispose();
            throw new InvalidDataException(exception.SqliteErrorCode == 26 ? T("Die Datei ist keine SQLite-Datenbank.", "The file is not a SQLite database.") : T("Die SQLite-Datenbank kann nicht gelesen werden: ", "The SQLite database can’t be read: ") + exception.Message, exception);
        }
        catch
        {
            store?.Dispose();
            throw;
        }
    }

    private static string NewPath()
    {
        Directory.CreateDirectory(WorkingDirectory);
        return System.IO.Path.Combine(WorkingDirectory, $"{Guid.NewGuid():N}.sqlite");
    }

    /// <summary>Deletes working copies older than two days (left behind by a crash); called once at start-up.</summary>
    public static void CleanUp()
    {
        try
        {
            if (!Directory.Exists(WorkingDirectory))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(WorkingDirectory))
            {
                if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-2))
                {
                    TryDelete(file);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Warning("ThixData: working copies not cleaned up: " + exception.Message);
        }
    }

    /// <summary>A command on the working copy with positional parameters <c>$1</c>, <c>$2</c> …</summary>
    public SqliteCommand Command(string sql, params object?[] parameters)
    {
        var command = _connection.CreateCommand();
        command.CommandText = sql;
        for (var index = 0; index < parameters.Length; index++)
        {
            command.Parameters.AddWithValue("$" + (index + 1), parameters[index] ?? DBNull.Value);
        }

        return command;
    }

    public int Execute(string sql, params object?[] parameters)
    {
        using var command = Command(sql, parameters);
        return command.ExecuteNonQuery();
    }

    public object? Scalar(string sql, params object?[] parameters)
    {
        using var command = Command(sql, parameters);
        var value = command.ExecuteScalar();
        return value is DBNull ? null : value;
    }

    /// <summary>All rows of a statement, each as its values (DBNull as null).</summary>
    public List<object?[]> Rows(string sql, params object?[] parameters)
    {
        using var command = Command(sql, parameters);
        using var reader = command.ExecuteReader();
        var rows = new List<object?[]>();
        while (reader.Read())
        {
            var row = new object?[reader.FieldCount];
            for (var index = 0; index < row.Length; index++)
            {
                row[index] = reader.IsDBNull(index) ? null : reader.GetValue(index);
            }

            rows.Add(row);
        }

        return rows;
    }

    /// <summary>Runs <paramref name="work"/> in one transaction (rolled back when it throws).</summary>
    public T InTransaction<T>(Func<SqliteTransaction, T> work)
    {
        using var transaction = _connection.BeginTransaction();
        var result = work(transaction);
        transaction.Commit();
        return result;
    }

    public void InTransaction(Action<SqliteTransaction> work) => InTransaction(transaction =>
    {
        work(transaction);
        return 0;
    });

    /// <summary>
    /// Writes the working copy as a SQLite file into <paramref name="target"/> (VACUUM INTO a temporary file, which holds only the main database –
    /// never the temporary tables of undo); <paramref name="writeAheadLog"/> keeps a file that had WAL in that mode.
    /// </summary>
    public void WriteSqlite(Stream target, bool writeAheadLog, Action<SqliteConnection>? prepare = null)
    {
        var temporary = NewPath();
        try
        {
            Execute("VACUUM main INTO $1", temporary);
            if (writeAheadLog || prepare is not null)
            {
                using var output = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temporary, Pooling = false }.ToString());
                output.Open();
                prepare?.Invoke(output);
                using var mode = output.CreateCommand();
                mode.CommandText = writeAheadLog ? "PRAGMA journal_mode = WAL; PRAGMA wal_checkpoint(TRUNCATE);" : "PRAGMA journal_mode = DELETE;";
                mode.ExecuteNonQuery();
            }

            using var source = new FileStream(temporary, FileMode.Open, FileAccess.Read);
            source.CopyTo(target);
        }
        finally
        {
            TryDelete(temporary);
            TryDelete(temporary + "-wal");
            TryDelete(temporary + "-shm");
            TryDelete(temporary + "-journal");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _connection.Dispose();
        TryDelete(Path);
        TryDelete(Path + "-journal");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // a working copy still open elsewhere: the next start cleans it up
        }
    }
}
