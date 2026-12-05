using System.Diagnostics;
using System.Text;

namespace ThixData.Core.Tests;

/// <summary>
/// Microsoft's own Jet 4.0 engine (32-bit, part of Windows) as the judge of the .mdb files ThixData writes: a PowerShell script in the 32-bit
/// shell opens the file with ADO, reads, searches through indexes, writes, and compacts it (Jet's integrity check). Missing elsewhere: skipped.
/// </summary>
internal static class JetOracle
{
    private static readonly string Shell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SysWOW64", "WindowsPowerShell", "v1.0", "powershell.exe");

    public static bool IsAvailable =>
        OperatingSystem.IsWindows() && File.Exists(Shell) && File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SysWOW64", "msjetoledb40.dll"));

    /// <summary>Runs <paramref name="body"/> with <c>$db</c> (an open ADODB.Connection to <paramref name="mdb"/>) and returns what it wrote.</summary>
    public static string Run(string mdb, string body)
    {
        var script = Path.Combine(Path.GetTempPath(), $"thixdata-jet-{Guid.NewGuid():N}.ps1");
        var text = $$"""
            $ErrorActionPreference = 'Stop'
            [Console]::OutputEncoding = [Text.Encoding]::UTF8
            $db = New-Object -ComObject ADODB.Connection
            $db.Open('Provider=Microsoft.Jet.OLEDB.4.0;Data Source={{mdb}}')
            function Query([string]$sql) {
              $rs = $db.Execute($sql)
              $lines = @()
              while (-not $rs.EOF) {
                $values = @()
                for ($i = 0; $i -lt $rs.Fields.Count; $i++) { $v = $rs.Fields.Item($i).Value; if ($v -is [DBNull]) { $values += 'NULL' } else { $values += [string]$v } }
                $lines += ($values -join '|')
                $rs.MoveNext()
              }
              $rs.Close()
              return $lines
            }
            try {
            {{body}}
            } finally { $db.Close() }
            """;
        File.WriteAllText(script, text, new UTF8Encoding(true));
        try
        {
            var start = new ProcessStartInfo(Shell, $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0 || error.Trim().Length > 0)
            {
                throw new InvalidOperationException("Jet: " + error + output);
            }

            return output;
        }
        finally
        {
            File.Delete(script);
        }
    }

    /// <summary>Compacts the file with JRO (Jet rewrites every table and index and refuses a damaged file).</summary>
    public static void Compact(string mdb)
    {
        var target = mdb + ".compact.mdb";
        var script = Path.Combine(Path.GetTempPath(), $"thixdata-jro-{Guid.NewGuid():N}.ps1");
        File.WriteAllText(script, $"$ErrorActionPreference = 'Stop'\n$jro = New-Object -ComObject JRO.JetEngine\n$jro.CompactDatabase('Provider=Microsoft.Jet.OLEDB.4.0;Data Source={mdb}', 'Provider=Microsoft.Jet.OLEDB.4.0;Data Source={target};Jet OLEDB:Engine Type=5')\n", new UTF8Encoding(true));
        try
        {
            var start = new ProcessStartInfo(Shell, $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\"") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var process = Process.Start(start)!;
            var error = process.StandardError.ReadToEnd();
            process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0 || error.Trim().Length > 0)
            {
                throw new InvalidOperationException("Jet konnte die Datei nicht komprimieren: " + error);
            }
        }
        finally
        {
            File.Delete(script);
            if (File.Exists(target))
            {
                File.Delete(target);
            }
        }
    }
}
