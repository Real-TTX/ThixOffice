using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MatDesktop;
using ThixOffice.Core.Business;
using ThixOffice.Core.Models;
using ThixOffice.Desktop.Shell;

namespace ThixOffice.Desktop.Tests;

/// <summary>
/// A document window starts where the window moved last was (MatDesktop's MatWindowPlacement): on the screens connected now, else centred in its default size;
/// a further window opens beside the newest open one.
/// </summary>
public sealed class WindowPlacementTests
{
    [AvaloniaFact]
    public void The_window_starts_where_it_was_a_further_one_beside_it_and_centred_in_its_default_size_when_that_is_off_the_screens()
    {
        using var data = new TestData();
        var probe = new OfficeWindow(TestData.App, TestData.App.CreateDocument("Probe"));
        var screen = probe.ScreenAreas().Single(area => area.IsPrimary);
        probe.Close();

        // on the screen: where it was
        SettingsService.Remember(settings => settings with { WindowX = screen.X + 30, WindowY = screen.Y + 20, WindowWidth = 1000, WindowHeight = 700 });
        var window = TestData.App.NewDocumentWindow();
        TestData.Settle();
        Assert.Equal(new PixelPoint(screen.X + 30, screen.Y + 20), window.Position);
        Assert.Equal((1000d, 700d), (window.Width, window.Height));

        // a further window: beside the newest open one, in its size – never exactly on top of it
        var step = (int)Math.Round(OfficeWindow.CascadeStep * window.DesktopScaling);
        var second = TestData.App.NewDocumentWindow();
        TestData.Settle();
        Assert.Equal(new PixelPoint(screen.X + 30 + step, screen.Y + 20 + step), second.Position);
        Assert.Equal((1000d, 700d), (second.Width, second.Height));
        second.Close();
        TestData.Settle();

        // a move, a resize and maximising are remembered
        window.Position = new PixelPoint(screen.X + 50, screen.Y + 40);
        window.Width = 1100;
        TestData.Settle();
        window.CapturePlacement();
        window.WindowState = WindowState.Maximized;
        TestData.Settle();
        window.CapturePlacement();
        var saved = SettingsService.Get();
        Assert.Equal((screen.X + 50, screen.Y + 40, 1100d, 700d, "Maximized"), (saved.WindowX, saved.WindowY, saved.WindowWidth, saved.WindowHeight, saved.WindowMode));
        window.Close();
        TestData.Settle();
        Assert.Empty(TestData.App.DocumentWindows);

        // on a screen that is gone: maximised again, its normal bounds the default size centred on the primary screen
        SettingsService.Remember(settings => settings with { WindowX = screen.Right + 4000, WindowY = screen.Y, WindowWidth = 2400, WindowHeight = 1500 });
        var again = new OfficeWindow(TestData.App, TestData.App.CreateDocument("Wieder"));
        var defaults = new AppSettings();
        var width = Math.Min(defaults.WindowWidth, screen.Width / screen.Scaling);
        var height = Math.Min(defaults.WindowHeight, screen.Height / screen.Scaling);
        Assert.Equal(WindowState.Maximized, again.WindowState);
        Assert.Equal((width, height), (again.Width, again.Height));
        Assert.True(MatWindowPlacement.IsVisible(again.Position.X, again.Position.Y, again.Width, again.Height, [screen]));

        // normal and off the screens: centred in the default size
        SettingsService.Remember(settings => settings with { WindowMode = "Normal" });
        var normal = new OfficeWindow(TestData.App, TestData.App.CreateDocument("Normal"));
        Assert.Equal(WindowState.Normal, normal.WindowState);
        Assert.Equal((width, height), (normal.Width, normal.Height));
        Assert.Equal(screen.X + ((screen.Width - (int)Math.Round(width * screen.Scaling)) / 2), normal.Position.X);
        again.Close();
        normal.Close();
    }
}
