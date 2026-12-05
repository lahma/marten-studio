using System.Runtime.CompilerServices;
using Bunit;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// bUnit's condition waits (<c>WaitForAssertion</c>, <c>WaitForState</c>, <c>WaitForElement</c>) wait ten seconds in every project that renders
/// components (testing.md, <i>Waits</i>). A wait that passes no timeout of its own waits <see cref="BunitContext.DefaultWaitTimeout" />, whose bUnit
/// default is one second: on a shared machine that is a timing assertion in effect, and a correct render that came back late failed at exactly
/// 1 s while the same class passed alone. This file is linked into each project that references bUnit, and its module initializer sets the
/// default before the first test; a test that means to prove something happens quickly passes its own timeout and says why.
/// </summary>
public class BunitWaitTimeoutTests
{
    /// <summary>How long a condition wait waits when it names no timeout: long enough never to bound a correct test.</summary>
    internal static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private const string ThisFile = "BunitWaitTimeoutTests.cs";

    /// <summary>Sets bUnit's default wait for the whole process, before the first test.</summary>
    [ModuleInitializer]
    internal static void RaiseTheDefaultWait() => BunitContext.DefaultWaitTimeout = Wait;

    [Fact]
    public void A_condition_wait_waits_ten_seconds_unless_it_names_its_own() =>
        BunitContext.DefaultWaitTimeout.Should().Be(Wait, "the module initializer sets it before the first test, in every project that renders with bUnit");

    [Fact]
    public void Every_project_that_renders_with_bunit_compiles_this_file()
    {
        string[] missing = Directory.GetFiles(RepositoryRoot.Combine("tests"), "*.csproj", SearchOption.AllDirectories)
            .Where(project => File.ReadAllText(project).Contains("Include=\"bunit\"", StringComparison.OrdinalIgnoreCase))
            .Where(project => !CompilesThisFile(project))
            .Select(project => Path.GetFileName(project))
            .ToArray();

        missing.Should().BeEmpty(
            "a project that references bUnit links tests/DataStudio.Marten.Tests/Conventions/" + ThisFile + ", or its waits fall back to bUnit's one second");
    }

    [Fact]
    public void Nothing_else_sets_the_default_wait()
    {
        string[] setters = Directory.GetFiles(RepositoryRoot.Combine("tests"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !IsBuildOutput(file) && Path.GetFileName(file) != ThisFile)
            .Where(file => File.ReadAllText(file).Contains("DefaultWaitTimeout =", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(RepositoryRoot.FullPath, file))
            .ToArray();

        setters.Should().BeEmpty("the default is process-wide, so a test that changed it would change every other test running beside it");
    }

    private static bool CompilesThisFile(string project) =>
        File.Exists(Path.Combine(Path.GetDirectoryName(project)!, "Conventions", ThisFile))
        || File.ReadAllText(project).Contains("Conventions/" + ThisFile, StringComparison.Ordinal);

    private static bool IsBuildOutput(string file)
    {
        string relative = Path.GetRelativePath(RepositoryRoot.FullPath, file).Replace('\\', '/');
        return relative.Contains("/bin/", StringComparison.Ordinal) || relative.Contains("/obj/", StringComparison.Ordinal);
    }
}
