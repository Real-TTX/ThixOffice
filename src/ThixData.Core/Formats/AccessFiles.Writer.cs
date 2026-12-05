using ThixData.Core.Editing;
using ThixData.Core.Model;
using ThixOffice.Core.Models;

namespace ThixData.Core.Formats;

public static partial class AccessFiles
{
    /// <summary>The database as an Access file of <paramref name="format"/>: the changed tables rewritten in <paramref name="baseFile"/> (or an empty file).</summary>
    public static byte[] Write(DataSession session, byte[]? baseFile, DatabaseFormat format) =>
        throw new BusinessException("Speichern als Access-Datenbank kommt im nächsten Schritt; speichern Sie bis dahin als SQLite-Datenbank (.sqlite).");
}
