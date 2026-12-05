using Avalonia;
using ThixOffice.Desktop;
using ThixData.Core;

namespace ThixData;

internal static class Program
{
    /// <summary>
    /// One program for everything (OfficeApplication decides): the database and – on Windows – its own setup, the self
    /// test (--self-test) and the snapshots (--snapshot). Closing the last window ends ThixData.
    /// </summary>
    [STAThread]
    public static int Main(string[] args) => OfficeProgram.Run<App>(args, ThixDataApp.Definition);

    /// <summary>Used by the XAML previewer.</summary>
    public static AppBuilder BuildAvaloniaApp() => OfficeProgram.BuildAvaloniaApp<App>();
}
