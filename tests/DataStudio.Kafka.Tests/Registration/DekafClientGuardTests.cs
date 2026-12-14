using System.Reflection;
using System.Xml.Linq;

using DataStudio.Kafka.Dekaf;

namespace DataStudio.Kafka.Tests.Registration;

/// <summary>
/// <c>UseDekaf</c> refuses a Dekaf below the driver's floor or of another major with one sentence that names the version found and the range accepted (#109 2). The refusal is driven through the guard's
/// seam, because this test host runs the one Dekaf the build restored.
/// </summary>
public class DekafClientGuardTests
{
    private const string Own = "3.0.0-preview.2";

    private static readonly Version Floor = new(1, 34, 0);

    [Fact]
    public void The_Dekaf_this_build_restored_passes_and_so_does_UseDekaf()
    {
        Version loaded = DekafClientGuard.ReleaseVersion(
            typeof(global::Dekaf.Admin.AdminClient).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion)!;

        loaded.Should().BeGreaterThanOrEqualTo(DekafClientGuard.Floor(typeof(DekafClientGuard).Assembly));
        loaded.Major.Should().Be(DekafClientGuard.SupportedMajor);
        FluentActions.Invoking(DekafClientGuard.Ensure).Should().NotThrow();
        FluentActions.Invoking(() => new KafkaEngineOptions().UseDekaf()).Should().NotThrow();
    }

    [Fact]
    public void The_floor_is_the_builds_own_and_not_a_literal()
    {
        // Directory.Packages.props is the one place the floor is written; the project file hands it to the assembly, and the guard reads it from there.
        string directory = AppContext.BaseDirectory;

        while (!File.Exists(Path.Combine(directory, "Directory.Packages.props")))
        {
            directory = Path.GetDirectoryName(directory) ?? throw new InvalidOperationException("Directory.Packages.props was not found above the test output.");
        }

        string written = XDocument.Load(Path.Combine(directory, "Directory.Packages.props")).Descendants("DataStudioDekafFloor").Single().Value;

        DekafClientGuard.Floor(typeof(DekafClientGuard).Assembly).Should().Be(Version.Parse(written));
    }

    [Fact]
    public void A_build_with_no_floor_is_a_defect_that_says_so()
    {
        FluentActions.Invoking(() => DekafClientGuard.Floor(typeof(string).Assembly))
            .Should().Throw<InvalidOperationException>().WithMessage("DataStudio.Kafka.Dekaf was built without its Dekaf floor (DataStudioDekafFloor is missing)*");
    }

    [Theory]
    [InlineData("1.34.0")]
    [InlineData("1.34.1")]
    [InlineData("1.35.0")]
    [InlineData("1.99.9")]
    public void A_Dekaf_inside_the_range_passes(string loaded)
    {
        FluentActions.Invoking(() => DekafClientGuard.Ensure(Version.Parse(loaded), Floor, Own)).Should().NotThrow();
    }

    [Fact]
    public void A_Dekaf_that_cannot_be_read_is_not_refused()
    {
        FluentActions.Invoking(() => DekafClientGuard.Ensure(null, Floor, Own)).Should().NotThrow();
    }

    [Theory]
    [InlineData("1.33.0", "1.33.0")]
    [InlineData("1.32.1", "1.32.1")]
    [InlineData("1.31.0", "1.31.0")]
    [InlineData("1.30.0", "1.30.0")]
    [InlineData("1.29.0", "1.29.0")]
    [InlineData("1.25.0", "1.25.0")]
    [InlineData("1.0.0", "1.0.0")]
    [InlineData("0.9.0", "0.9.0")]
    public void A_Dekaf_below_the_floor_is_refused_with_the_version_found_and_the_range_accepted(string loaded, string shown)
    {
        FluentActions.Invoking(() => DekafClientGuard.Ensure(Version.Parse(loaded), Floor, Own))
            .Should().Throw<InvalidOperationException>()
            .WithMessage(
                $"Data Studio {Own} reads Kafka with Dekaf 1.34.0 up to, but not including, 2.0.0, and this application uses Dekaf {shown}. "
                + "Use a Dekaf 1.34.0 or later of major version 1 for this Data Studio.");
    }

    [Theory]
    [InlineData("2.0.0", "2.0.0")]
    [InlineData("2.3.1", "2.3.1")]
    [InlineData("3.0.0", "3.0.0")]
    public void A_Dekaf_of_another_major_is_refused_with_the_same_sentence(string loaded, string shown)
    {
        FluentActions.Invoking(() => DekafClientGuard.Ensure(Version.Parse(loaded), Floor, Own))
            .Should().Throw<InvalidOperationException>()
            .WithMessage(
                $"Data Studio {Own} reads Kafka with Dekaf 1.34.0 up to, but not including, 2.0.0, and this application uses Dekaf {shown}. "
                + "Use a Dekaf 1.34.0 or later of major version 1 for this Data Studio.");
    }

    [Theory]
    [InlineData("1.25.0+Branch.main.Sha.c07c504c.c07c504c", "1.25.0")]
    [InlineData("1.29.0", "1.29.0")]
    [InlineData("1.34.0-rc.1+abc", "1.34.0")]
    public void The_version_is_read_from_the_informational_version_before_its_suffixes(string text, string expected)
    {
        DekafClientGuard.ReleaseVersion(text).Should().Be(Version.Parse(expected));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a version")]
    public void A_text_that_is_no_version_reads_as_none(string? text)
    {
        DekafClientGuard.ReleaseVersion(text).Should().BeNull();
    }

    [Theory]
    [InlineData(nameof(KafkaDekafExtensions.UseDekaf))]
    [InlineData(nameof(KafkaDekafExtensions.AddCluster))]
    public void The_guard_runs_before_the_body_that_names_the_engines_internals_and_after_the_engines_own_build_is_checked(string entryPoint)
    {
        MethodInfo entry = typeof(KafkaDekafExtensions).GetMethod(entryPoint)!;
        List<MethodBase> calls = Calls(entry);
        int version = calls.FindIndex(static x => x.DeclaringType == typeof(KafkaDekafVersionGuard) && x.Name == nameof(KafkaDekafVersionGuard.Ensure));
        int client = calls.FindIndex(static x => x.DeclaringType == typeof(DekafClientGuard) && x.Name == nameof(DekafClientGuard.Ensure));
        int body = calls.FindIndex(static x => x.DeclaringType == typeof(KafkaDekafExtensions));

        version.Should().BeGreaterThanOrEqualTo(0, "the engine's own build is checked first");
        client.Should().BeGreaterThan(version, "and then the client's");
        body.Should().BeGreaterThan(client, "before the body that names the engine's internals runs");
    }

    [Fact]
    public void The_guard_names_no_dekaf_type_so_that_a_dekaf_without_the_drivers_members_can_still_be_described()
    {
        MethodInfo ensure = typeof(DekafClientGuard).GetMethod(nameof(DekafClientGuard.Ensure), Type.EmptyTypes)!;

        ensure.MethodImplementationFlags.HasFlag(MethodImplAttributes.NoInlining).Should().BeTrue();
        typeof(DekafClientGuard).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .SelectMany(static x => x.GetParameters().Select(static p => p.ParameterType).Append(x.ReturnType))
            .Should().OnlyContain(static x => x.Assembly != typeof(global::Dekaf.Admin.AdminClient).Assembly);
    }

    /// <summary>The methods an entry point calls, in IL order: a <c>call</c> (0x28) and its token, resolved or skipped when the byte is no instruction.</summary>
    private static List<MethodBase> Calls(MethodInfo method)
    {
        byte[] il = method.GetMethodBody()!.GetILAsByteArray()!;
        List<MethodBase> calls = [];

        for (int i = 0; i < il.Length - 4; i++)
        {
            if (il[i] != 0x28)
            {
                continue;
            }

            try
            {
                calls.Add(method.Module.ResolveMethod(BitConverter.ToInt32(il, i + 1))!);
                i += 4;
            }
            catch (ArgumentException)
            {
            }
        }

        return calls;
    }
}
