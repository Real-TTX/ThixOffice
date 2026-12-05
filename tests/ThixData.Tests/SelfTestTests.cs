using Avalonia.Headless.XUnit;

namespace ThixData.Tests;

/// <summary>ThixData's own checks of the self test (what "ThixData.exe --self-test" runs in CI on the trimmed publish), here on the build.</summary>
public sealed class SelfTestTests
{
    [AvaloniaFact]
    public async Task The_self_test_checks_pass()
    {
        using var data = new TestData();
        foreach (var (name, check) in TestData.App.SelfTestChecks())
        {
            Assert.False(string.IsNullOrWhiteSpace(await check()), name);
        }
    }
}
