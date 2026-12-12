using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ThixContacts.Web.Hosting;

namespace ThixContacts.Web.Tests;

/// <summary>
/// The rules of the layers (MatDesign docs/PRODUCT-MODULES.md, section 1a) for ThixContacts.Web, each a test that fails: the product knows nothing of
/// MatCloud (no reference, not even the module contract), shows no public type of its record format (a host with MatCloud.Contract of its own must not
/// see a second CloudApps or ContactData), its business layer knows no web, its pages never touch the store, its partials cannot be taken for a host's.
/// </summary>
public sealed partial class RulesTests
{
    private static readonly System.Reflection.Assembly Product = typeof(ContactsWeb).Assembly;

    [Fact]
    public void The_product_references_nothing_of_MatCloud()
    {
        var references = Product.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.DoesNotContain(references, name => name.StartsWith("MatCloud", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(references, name => name.StartsWith("ThixOffice", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Every_public_type_of_the_product_is_its_own()
    {
        var foreign = Product.GetExportedTypes().Where(t => t.Namespace is null || !t.Namespace.StartsWith("ThixContacts.Web", StringComparison.Ordinal))
            .Select(t => t.FullName).ToList();
        Assert.Empty(foreign);

        // the record format and the rules are inside: compiled in, not shown
        Assert.False(typeof(ContactData).IsPublic);
        Assert.False(typeof(CloudApps).IsPublic);
        Assert.False(typeof(ContactRules).IsPublic);
    }

    [Fact]
    public void The_business_layer_knows_no_web_and_no_host()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(ProductFolder(), "Business"), "*.cs"))
        {
            var code = File.ReadAllText(file);
            Assert.False(code.Contains("HttpContext", StringComparison.Ordinal), $"{Path.GetFileName(file)} uses HttpContext");
            Assert.False(code.Contains("Microsoft.AspNetCore", StringComparison.Ordinal), $"{Path.GetFileName(file)} uses ASP.NET Core");
        }
    }

    [Fact]
    public void The_pages_never_touch_the_store()
    {
        var pages = Directory.GetFiles(Path.Combine(ProductFolder(), "Pages"), "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".cs") || f.EndsWith(".cshtml"));
        foreach (var file in pages)
        {
            Assert.False(StoreCall().IsMatch(File.ReadAllText(file)), $"{Path.GetFileName(file)} reads or writes the store itself instead of through the business layer");
        }
    }

    [Fact]
    public void The_shared_partials_carry_the_products_name()
    {
        // a partial of the same name as one of the host's (_Toolbar, _Pager …) would be taken for the host's or hide it
        var partials = Directory.GetFiles(Path.Combine(ProductFolder(), "Pages", "Shared"), "*.cshtml").Select(Path.GetFileName).ToList();
        Assert.NotEmpty(partials);
        Assert.All(partials, name => Assert.StartsWith("_Contacts", name));
    }

    [Fact]
    public void Nothing_of_the_product_sits_where_a_hosts_libraries_have_theirs()
    {
        // /Pages/_ViewStart.cshtml of several libraries: only one runs, for every page of every library; _ViewImports only compiles
        var root = Directory.GetFiles(Path.Combine(ProductFolder(), "Pages"), "*.cshtml").Select(Path.GetFileName).ToList();
        Assert.Equal(["_ViewImports.cshtml"], root);
        Assert.True(File.Exists(Path.Combine(ProductFolder(), "Pages", "Contacts", "_ViewStart.cshtml")));
    }

    [Fact]
    public void The_stylesheet_of_the_pages_uses_only_MatUis_tokens()
    {
        var css = File.ReadAllText(Path.Combine(ProductFolder(), "wwwroot", "css", "contacts.css"));
        Assert.DoesNotMatch(@"#[0-9a-fA-F]{3,8}\b|rgba?\(|hsla?\(", css);
    }

    [GeneratedRegex(@"\bHost\.(ItemsAsync|ItemAsync|PushAsync|LatestAsync|WaitAsync)\b")]
    private static partial Regex StoreCall();

    private static string ProductFolder([CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "ThixContacts.Web"));
}
