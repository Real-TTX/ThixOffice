using ThixMail.Editor;

namespace ThixMail.Tests;

/// <summary>ThixMail finds a running ThixCalendar by a name both know (RunningSign in ThixCalendar, whose tests hold the same names) and does not remind as well.</summary>
public sealed class CalendarSignTests
{
    [Fact]
    public void ThixCalendar_knows_the_name() =>
        Assert.Equal(OperatingSystem.IsLinux() ? @"Global\ThixCalendar.SingleInstance." + Environment.UserName : "ThixCalendar.SingleInstance", MailReminders.CalendarSign);

    [Fact]
    public void The_sign_of_a_running_ThixCalendar_is_seen()
    {
        using var sign = new Mutex(initiallyOwned: false, MailReminders.CalendarSign);
        Assert.True(MailReminders.ThixCalendarRuns());
    }
}
