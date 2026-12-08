using System.Text.RegularExpressions;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Kafka.Tests.Conventions;

/// <summary>
/// D34's words and assets: The Kafka module ships no static web asset and no Blazor JS initializer (D24), its stylesheet is a titled section of the one
/// stylesheet (D26) whose classes are prefixed <c>ms-k-</c>, and every class the module's markup uses has a rule there.
/// </summary>
public partial class KafkaAssetsTests
{
    private const string Header = "/* ===== KS-SHELL: the module seams (cluster selector, the Kafka capability group, the trademark line) ===== */";

    [Fact]
    public void Kafka_ships_no_wwwroot()
    {
        Directory.Exists(RepositoryRoot.Combine("src", "DataStudio.Kafka", "wwwroot")).Should().BeFalse(
            "static assets live only in _content/DataStudio/ (D30): the shell serves those to every visitor of the studio, and a _content/DataStudio.Kafka/ file would be one of the host's files under the mount, forwarded only where the host's own policies admit the visitor");
    }

    [Fact]
    public void Kafka_ships_no_js_initializer_and_no_script()
    {
        string root = RepositoryRoot.Combine("src", "DataStudio.Kafka");
        string[] files = [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(static x => !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))];

        files.Should().NotBeEmpty();
        files.Where(static x => x.EndsWith(".lib.module.js", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".js", StringComparison.OrdinalIgnoreCase)).Should().BeEmpty(
            "a *.lib.module.js in a package would be loaded into every Blazor app in the process (D24), and a helper belongs in the Postgres module's studio.js");
        File.ReadAllText(Path.Combine(root, "DataStudio.Kafka.csproj")).Should().NotContain("StaticWebAsset");
    }

    [Fact]
    public void The_shell_section_is_in_the_one_stylesheet_after_the_earlier_ones()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.Should().Contain(Header);
        css.IndexOf(Header, StringComparison.Ordinal).Should().BeGreaterThan(css.IndexOf("/* ===== 1.2-FINAL-FIX-4", StringComparison.Ordinal), "sections are appended in cascade order (D26)");

        // The Kafka module's sections run from its first to the first one that is not its own (the shell's V2-C section is appended after them, D26).
        int start = css.IndexOf(Header, StringComparison.Ordinal);
        int end = css.Length;
        foreach (Match header in SectionHeader().Matches(css, start + Header.Length))
        {
            if (!header.Value.StartsWith("/* ===== KS-", StringComparison.Ordinal))
            {
                end = header.Index;
                break;
            }
        }

        string section = css[start..end];
        section.Should().Contain("KS-UI-A").And.Contain("KS-PUI", "the Kafka sections that follow the first are still held to the prefix");
        ClassSelectors(section).Where(static x => !x.StartsWith("ms-k-", StringComparison.Ordinal)).Should().BeEmpty(
            "the module's classes are prefixed ms-k-; it re-declares no host class");
    }

    [Fact]
    public void Every_ms_k_class_the_markup_uses_has_a_rule_in_the_stylesheet()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        string[] used =
        [
            .. Directory.EnumerateFiles(RepositoryRoot.Combine("src", "DataStudio.Kafka"), "*.razor", SearchOption.AllDirectories)
                .SelectMany(static x => MsK().Matches(File.ReadAllText(x)).Select(static m => m.Value))
                .Distinct()
                .Order(StringComparer.Ordinal),
        ];

        used.Should().NotBeEmpty();
        used.Where(x => !css.Contains("." + x, StringComparison.Ordinal)).Should().BeEmpty("a class with no rule is dead markup");
    }

    private static IEnumerable<string> ClassSelectors(string css) =>
        ClassName().Matches(Regex.Replace(css, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline, TimeSpan.FromSeconds(5)))
            .Select(static m => m.Groups[1].Value)
            .Where(static x => !char.IsDigit(x[0]))
            .Distinct();

    [GeneratedRegex(@"\bms-k-[a-z0-9-]+", RegexOptions.None, matchTimeoutMilliseconds: 5000)]
    private static partial Regex MsK();

    [GeneratedRegex(@"^/\* ===== [^\n]*$", RegexOptions.Multiline, matchTimeoutMilliseconds: 5000)]
    private static partial Regex SectionHeader();

    [GeneratedRegex(@"\.([a-zA-Z][a-zA-Z0-9_-]*)(?=[\s,{:.>+~\[])", RegexOptions.None, matchTimeoutMilliseconds: 5000)]
    private static partial Regex ClassName();
}
