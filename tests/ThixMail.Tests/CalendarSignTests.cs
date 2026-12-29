using System.Diagnostics;
using ThixMail.Editor;

namespace ThixMail.Tests;

/// <summary>ThixMail sees that ThixCalendar runs and does not remind as well: by a name both know (RunningSign in ThixCalendar), on Linux by its program.</summary>
public sealed class CalendarSignTests
{
    [Fact]
    public async Task A_running_ThixCalendar_is_seen()
    {
        if (!OperatingSystem.IsLinux())
        {
            using var sign = new Mutex(initiallyOwned: false, MailReminders.CalendarSign);
            Assert.True(MailReminders.ThixCalendarRuns());
            return;
        }

        var folder = Directory.CreateTempSubdirectory("thixcalendar-");
        var program = Path.Combine(folder.FullName, "ThixCalendar");
        File.CreateSymbolicLink(program, "/bin/sh"); // any program of this name
        using var calendar = Process.Start(new ProcessStartInfo(program) { ArgumentList = { "-c", "while :; do sleep 1; done" } })!;
        try
        {
            Assert.True(MailReminders.ThixCalendarRuns());
        }
        finally
        {
            calendar.Kill();
            await calendar.WaitForExitAsync();
            folder.Delete(recursive: true);
        }

        Assert.False(MailReminders.ThixCalendarRuns());
    }
}
