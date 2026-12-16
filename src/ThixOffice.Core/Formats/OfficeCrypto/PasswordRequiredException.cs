using ThixOffice.Core.Models;

namespace ThixOffice.Core.Formats.OfficeCrypto;

/// <summary>
/// The file is protected with "Mit Kennwort verschlüsseln" and was read without a password: the UI asks for it (PasswordDialog) and
/// reads again. <see cref="FileName"/> is the name the person knows the file by ("Bericht.docx").
/// </summary>
public sealed class PasswordRequiredException(string fileName)
    : BusinessException(F("„{0}“ ist mit einem Kennwort geschützt.", "“{0}” is protected with a password.", fileName), OfficeEncryption.PasswordField)
{
    public string FileName { get; } = fileName;
}
