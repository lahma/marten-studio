using System.Reflection;

using JasperFx.Events;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The shipped assembly is compiled without the JasperFx aggregate source generator Marten bundles, and
/// the test assemblies are compiled with it.
/// </summary>
/// <remarks>
/// <para>
/// From JasperFx.Events 2.75 (Marten 9.40) the generator emits
/// <c>[assembly: JasperFx.Events.Aggregation.JasperFxSourceGeneratorApplied]</c> into every assembly it
/// processes, unconditionally. On <c>DataStudio.Marten.dll</c> that would be a JasperFx attribute on the
/// shipped assembly whenever it was built at a newer Marten than the floor, and a line in the public API
/// baseline that is present on one CI leg and absent on the other. The
/// <c>MartenWithoutTheJasperFxSourceGenerator</c> target in <c>src/DataStudio.Marten/DataStudio.Marten.csproj</c>
/// takes the generator out of that one compilation - <c>ExcludeAssets="analyzers"</c> was measured not to
/// (docs/maintainers/package-budget-changes.md, 2026-10-15).
/// </para>
/// <para>
/// The second fact is the anti-vacuity half. The test projects need the generator (the 9.22.4 - 9.23.0
/// "no source-generated dispatcher" wall), and an assembly that carries the marker is proof the check in
/// the first fact can see one. At the floor, JasperFx.Events 2.74.0 has no marker type at all, so the
/// second fact asserts that instead - and fails if the marker exists while the test assembly lacks it,
/// which would mean the target reached further than this one project.
/// </para>
/// </remarks>
public class JasperFxSourceGeneratorTests
{
    private const string MarkerAttribute = "JasperFx.Events.Aggregation.JasperFxSourceGeneratorAppliedAttribute";

    [Fact]
    public void The_shipped_assembly_is_compiled_without_the_JasperFx_source_generator()
    {
        var studio = typeof(MartenOptions).Assembly;

        CarriesMarker(studio).Should().BeFalse(
            "DataStudio.Marten.dll declares no aggregate and no projection; the only thing the generator would put " +
            "in it is a JasperFx attribute on the shipped assembly. See MartenWithoutTheJasperFxSourceGenerator " +
            "in src/DataStudio.Marten/DataStudio.Marten.csproj");
    }

    /// <summary>
    /// The store kit is held to the same line as the Marten module: <c>StoreKitWithoutTheJasperFxSourceGenerator</c> in
    /// <c>src/DataStudio.JasperFx/DataStudio.JasperFx.csproj</c> takes the generator out of its compilation, so the shipped kit never carries the marker.
    /// Defensive: <c>JasperFx.Events</c> 3.23.0 (the kit's floor; 3.22.0 and 3.21.1 before it) ships no generator (only Marten and Fisher bundle it), so the outcome holds today whatever the target
    /// does; the target keeps it true for a <c>JasperFx.Events</c> that one day does, and the test holds the target in place.
    /// </summary>
    [Fact]
    public void The_store_kit_is_compiled_without_the_JasperFx_source_generator()
    {
        var kit = typeof(DataStudio.StoreKit.StoreKitAssembly).Assembly;

        CarriesMarker(kit).Should().BeFalse(
            "DataStudio.JasperFx.dll declares no aggregate and no projection; the only thing the generator would put " +
            "in it is a JasperFx attribute on the shipped assembly. See StoreKitWithoutTheJasperFxSourceGenerator " +
            "in src/DataStudio.JasperFx/DataStudio.JasperFx.csproj");

        File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio.JasperFx", "DataStudio.JasperFx.csproj")).Should()
            .Contain("StoreKitWithoutTheJasperFxSourceGenerator")
            .And.Contain("JasperFx.Events.SourceGenerator.dll", "the target removes the generator by its file name, as the Marten module's does");
    }

    [Fact]
    public void The_test_assembly_keeps_the_generator()
    {
        var events = typeof(IEvent).Assembly;
        var marker = events.GetType(MarkerAttribute);

        if (marker is null)
        {
            events.GetName().Version.Should().BeLessThan(new Version(2, 75),
                "JasperFx.Events has stamped JasperFxSourceGeneratorAppliedAttribute since 2.75; a newer " +
                "JasperFx.Events without it means the marker moved, and the first fact would be checking for " +
                "a name that no longer exists");
            return;
        }

        CarriesMarker(typeof(JasperFxSourceGeneratorTests).Assembly).Should().BeTrue(
            "the test projects declare projections of their own (TimeTravelSummaryProjection) and must be " +
            "compiled the way a host's project is, generator included, so the removal target in " +
            "DataStudio.Marten.csproj must not reach them");
    }

    private static bool CarriesMarker(Assembly assembly) =>
        assembly.GetCustomAttributesData().Any(x => x.AttributeType.FullName == MarkerAttribute);
}
