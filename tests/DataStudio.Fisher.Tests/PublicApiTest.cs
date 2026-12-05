using Microsoft.AspNetCore.Components;

using PublicApiGenerator;

namespace DataStudio.Fisher.Tests;

/// <summary>
/// Snapshots the whole public surface of the Fisher module (AGENTS.md hard rule 7): the registration (<c>AddFisher</c>), its options, its capabilities and the resource an authorization
/// handler is shown. Anything else appearing in the baseline is a mistake rather than a feature (D12).
/// </summary>
/// <remarks>
/// A failure here is not automatically a bug. Run the test, open the <c>.received.txt</c> beside the <c>.verified.txt</c>, read the diff line by line, say in the pull request what
/// moved and why, and only then accept the new baseline. Never hand-edit the baseline.
/// </remarks>
public class PublicApiTest
{
    [Fact]
    public async Task The_public_api_has_not_changed_unintentionally()
    {
        await Verify(PublicApi(typeof(FisherOptions).Assembly), extension: "txt")
            .UseDirectory("Verify")
            .UseFileName("PublicApiTest_DataStudioFisher");
    }

    /// <summary>The public types by name, so an extra one fails with its name rather than a diff.</summary>
    [Fact]
    public void The_public_types_are_the_registration_the_options_the_capabilities_and_the_resource()
    {
        Exported(typeof(FisherOptions).Assembly).Should().Equal(
            "DataStudio.Fisher.FisherCapabilities",
            "DataStudio.Fisher.FisherOptions",
            "DataStudio.Fisher.FisherStoreResource",
            "DataStudio.FisherDataStudioBuilderExtensions");
    }

    private static string PublicApi(System.Reflection.Assembly assembly)
    {
        var options = new ApiGeneratorOptions
        {
            // The same generator options as the other modules' baselines, for the same reasons.
            ExcludeAttributes =
            [
                // Applied to every assembly that references JasperFx.Events, which Fisher brings: a marker its source generator leaves, not a part of the surface.
                "JasperFx.Events.Aggregation.JasperFxSourceGeneratorAppliedAttribute",
                "System.Diagnostics.DebuggerDisplayAttribute",
                "System.Reflection.AssemblyMetadataAttribute",
                "System.Runtime.CompilerServices.CompilerGeneratedAttribute",
                "System.Runtime.CompilerServices.InternalsVisibleToAttribute",
                "System.Runtime.CompilerServices.IsReadOnlyAttribute",
                "System.Runtime.CompilerServices.NullableAttribute",
                "System.Runtime.CompilerServices.NullableContextAttribute",
                "System.Runtime.CompilerServices.RefSafetyRulesAttribute",
                "System.Runtime.Versioning.TargetFrameworkAttribute",
            ],

            TreatRecordsAsClasses = false,

            // D20: Blazor components are the studio's UI, not API anyone calls; _Imports is the @using list.
            ExcludeTypes = assembly.GetExportedTypes()
                .Where(static type => typeof(IComponent).IsAssignableFrom(type) || type.Name == "_Imports")
                .ToArray(),
        };

        return assembly.GeneratePublicApi(options);
    }

    private static string[] Exported(System.Reflection.Assembly assembly) =>
    [
        .. assembly.GetExportedTypes()
            .Where(static type => !typeof(IComponent).IsAssignableFrom(type) && type.Name != "_Imports")
            .Select(static type => type.FullName!)
            .Order(StringComparer.Ordinal),
    ];
}
