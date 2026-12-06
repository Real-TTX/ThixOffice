using System.Runtime.Versioning;
using ThixOffice.Core.Infrastructure;

namespace ThixOffice.Core.Platform.MacOS;

/// <summary>
/// The Dock icon of this process ("Anwendung ins Tray minimieren"): NSApplication's activation policy – regular with a Dock icon and the app's
/// menu bar, accessory without (the icon in the menu bar stays). Call on the main thread.
/// </summary>
[SupportedOSPlatform("macos")]
internal static class MacDock
{
    private const nint Regular = 0;
    private const nint Accessory = 1;

    /// <summary>Puts the app into the Dock (and to the front) or takes it out.</summary>
    public static void Show(bool inDock)
    {
        try
        {
            var application = ObjectiveC.Send(ObjectiveC.objc_getClass("NSApplication"), ObjectiveC.Selector("sharedApplication"));
            if (application == IntPtr.Zero)
            {
                return;
            }

            ObjectiveC.SendBoolForInteger(application, ObjectiveC.Selector("setActivationPolicy:"), inDock ? Regular : Accessory);
            if (inDock)
            {
                ObjectiveC.SendVoid(application, ObjectiveC.Selector("activateIgnoringOtherApps:"), true);
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Warning($"The Dock icon could not be changed: {exception.Message}");
        }
    }
}
