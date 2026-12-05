using ThixData.Core.Editing;
using ThixData.Core.Model;

namespace ThixData.Core.Formats;

/// <summary>Access files (.accdb, .mdb) in and out of the working copy, through ThixData.Access.</summary>
public static partial class AccessFiles
{
    /// <summary>True for the first bytes of a Jet or ACE database ("Standard Jet DB" / "Standard ACE DB" at offset 4).</summary>
    public static bool IsAccess(ReadOnlySpan<byte> header) =>
        header.Length >= 19 && (header[4..19].SequenceEqual("Standard Jet DB"u8) || header[4..19].SequenceEqual("Standard ACE DB"u8));

    public static (DataSession Session, string? Notes) Read(byte[] file) => throw new NotSupportedException();

    public static byte[] Write(DataSession session, byte[]? baseFile, DatabaseFormat format) => throw new NotSupportedException();

    public static void Refresh(DataSession session, byte[] file, DatabaseFormat format)
    {
    }

    public static void WriteSqlite(DataSession session, Stream stream) => throw new NotSupportedException();
}
