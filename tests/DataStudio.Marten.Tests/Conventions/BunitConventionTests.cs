using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using Bunit;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// What every project that renders components with bUnit is held to (testing.md, <i>Waits</i>). This file is linked into each of them.
/// </summary>
/// <remarks>
/// <para>
/// <b>A condition wait waits ten seconds</b> (<c>WaitForAssertion</c>, <c>WaitForState</c>, <c>WaitForElement</c>). One that passes no timeout of its own waits
/// <see cref="BunitContext.DefaultWaitTimeout" />, whose bUnit default is one second: on a shared machine that is a timing assertion in effect, and a correct
/// render that came back late failed at exactly 1 s while the same class passed alone. The module initializer sets the default before the first test; a test that
/// means to prove something happens quickly passes its own timeout and says why.
/// </para>
/// <para>
/// <b>An interaction is awaited</b> (<c>await button.ClickAsync()</c>). The synchronous ones, <c>Click()</c>, <c>Change()</c> and the rest, only queue the event
/// while a render or a load still runs on another thread, and the next line then sees the page before it.
/// </para>
/// </remarks>
public class BunitConventionTests
{
    /// <summary>How long a condition wait waits when it names no timeout: long enough never to bound a correct test.</summary>
    internal static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private const string ThisFile = "BunitConventionTests.cs";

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
            "a project that references bUnit links tests/DataStudio.Marten.Tests/Conventions/" + ThisFile + ", or its waits fall back to bUnit's one second and nothing holds its interactions to be awaited");
    }

    [Fact]
    public void Every_interaction_is_an_awaitable_one()
    {
        string[] interactions = CompiledInteractions();

        interactions.Should().Contain(static x => x.EndsWith("Async", StringComparison.Ordinal), "finding none would pass for the wrong reason");
        interactions.Should().OnlyContain(
            static x => x.EndsWith("Async", StringComparison.Ordinal),
            "a synchronous one only queues the event while the page is busy: await its Async form, or keep the task and await it once the handler the test holds open is released");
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

    /// <summary>The names of bUnit's event methods this assembly calls, from its metadata: a lambda's call is there, and a method of ours with the same name is not.</summary>
    private static string[] CompiledInteractions()
    {
        using FileStream file = File.OpenRead(typeof(BunitConventionTests).Assembly.Location);
        using PEReader image = new(file);
        MetadataReader metadata = image.GetMetadataReader();

        return
        [
            .. metadata.MemberReferences
                .Select(metadata.GetMemberReference)
                .Where(member => member.Parent.Kind == HandleKind.TypeReference && IsInteractions(metadata.GetTypeReference((TypeReferenceHandle) member.Parent)))
                .Select(member => metadata.GetString(member.Name))
                .Distinct(StringComparer.Ordinal),
        ];

        // EventHandlerDispatchExtensions and TriggerEventDispatchExtensions.
        bool IsInteractions(TypeReference type) =>
            metadata.GetString(type.Namespace) == nameof(Bunit) && metadata.GetString(type.Name).EndsWith("DispatchExtensions", StringComparison.Ordinal);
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
