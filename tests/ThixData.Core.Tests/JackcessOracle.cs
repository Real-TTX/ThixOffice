using System.Diagnostics;
using System.Text;

namespace ThixData.Core.Tests;

/// <summary>
/// Jackcess (Apache 2.0, the Java library that reads and writes Access files) as a second judge, above all of the .accdb files Jet 4.0 cannot
/// open: Jackcess/Check.java reads every table, walks every index, finds every row through it and lists the relationships. Only when
/// THIXDATA_JAVA (a java executable, 21 or later) and THIXDATA_JACKCESS_CLASSPATH (jackcess, commons-lang3, commons-logging) are set.
/// </summary>
internal static class JackcessOracle
{
    private static string? Java => Environment.GetEnvironmentVariable("THIXDATA_JAVA");

    private static string? ClassPath => Environment.GetEnvironmentVariable("THIXDATA_JACKCESS_CLASSPATH");

    public static bool IsAvailable => File.Exists(Java) && !string.IsNullOrWhiteSpace(ClassPath);

    /// <summary>What Check.java says about the file: a line per index, the relationships, "OK" or "PROBLEMS n" at the end.</summary>
    public static string Check(string file)
    {
        var program = Path.Combine(AppContext.BaseDirectory, "Jackcess", "Check.java");
        var start = new ProcessStartInfo(Java!)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("-cp");
        start.ArgumentList.Add(ClassPath!);
        start.ArgumentList.Add(program);
        start.ArgumentList.Add(file);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("Jackcess: " + error + output.Result);
        }

        return output.Result;
    }
}
