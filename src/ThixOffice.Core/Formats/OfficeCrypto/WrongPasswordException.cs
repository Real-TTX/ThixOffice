using ThixOffice.Core.Models;

namespace ThixOffice.Core.Formats.OfficeCrypto;

/// <summary>The password does not open the encrypted document (the verifier did not match). Nothing else is tried.</summary>
public sealed class WrongPasswordException() : BusinessException(Text, OfficeEncryption.PasswordField)
{
    public static string Text => T("Das Kennwort ist falsch. Achten Sie auf Groß- und Kleinschreibung.", "The password is incorrect. Note that passwords are case-sensitive.");
}
