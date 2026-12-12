namespace ThixContacts.Domain.Tests;

/// <summary>
/// The rules are a source package: they compile into ThixContacts and into MatCloud (which keeps its contract untrimmed, ThixContacts trimmed in parts).
/// They must use no reflection – the analyzers of the check project leave out the warnings of the linked contract, so this reads the rules themselves.
/// </summary>
public sealed class SourceTests
{
    private static readonly string[] Forbidden = ["JsonSerializer.", "typeof(", ".GetType()", "Activator.", "Assembly.", "MakeGenericType", "MakeGenericMethod", "GetMethod(", "GetProperty("];

    [Fact]
    public void The_rules_use_no_reflection()
    {
        var folder = Path.Combine(Root(), "src", "ThixContacts.Domain");
        var files = Directory.GetFiles(folder, "*.cs");
        Assert.Equal(["ContactCsv.cs", "ContactDuplicates.cs", "ContactRules.cs", "VCard.cs"], files.Select(Path.GetFileName).Order(StringComparer.Ordinal));
        var found = files.SelectMany(file => File.ReadAllLines(file).Select((line, index) => (file, line, index)))
            .Where(x => !x.line.TrimStart().StartsWith("//", StringComparison.Ordinal) && Forbidden.Any(f => x.line.Contains(f, StringComparison.Ordinal)))
            .Select(x => $"{Path.GetFileName(x.file)}:{x.index + 1}: {x.line.Trim()}")
            .ToList();
        Assert.Empty(found);
    }

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ThixOffice.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("ThixOffice.slnx not found");
    }
}
