using Microsoft.AspNetCore.Components;

using PublicApiGenerator;

namespace DataStudio.Postgres.Tests;

/// <summary>
/// Snapshots the whole public surface of the Postgres module package.
/// </summary>
/// <remarks>
/// <para>
/// The surface is the six registration types - three static classes, two classes and one record, mirroring
/// The Marten module's - and the seven inbound types a host implements or builds: <c>IPostgresDatabaseSource</c>,
/// <c>IPostgresCapacitySource</c>, <c>IPostgresPoolIdentitySource</c> (issue #209), <c>PostgresComputeCapacity</c>,
/// <c>PostgresDatabaseRef</c>, <c>PostgresServerInfo</c> and <c>PostgresPlatformKind</c> - and the diagnostics read model (D31, W5-API): the
/// <c>IPostgresDiagnostics</c> service, its request, its snapshot, findings and checks, the four sections and their rows, and
/// five enums. Anything else appearing in the baseline is a mistake rather than a feature (AGENTS.md hard rule 7, D12).
/// </para>
/// <para>
/// A failure here is not automatically a bug. Run the test, open the <c>.received.txt</c> beside the
/// <c>.verified.txt</c>, read the diff line by line, say in the pull request what moved and why, and only then accept
/// the new baseline. Never hand-edit the baseline.
/// </para>
/// </remarks>
public class PublicApiTest
{
    [Fact]
    public async Task The_public_api_has_not_changed_unintentionally()
    {
        await Verify(PublicApi(typeof(PostgresOptions).Assembly), extension: "txt")
            .UseDirectory("Verify")
            .UseFileName("PublicApiTest_DataStudioPostgres");
    }

    /// <summary>
    /// The diagnostics engine's own baseline (0.11-C): the types that moved out of <c>DataStudio.Postgres.dll</c> with the engine,
    /// and the two the engine adds - <c>PostgresDiagnosticsOptions</c>, the base of <c>PostgresOptions</c>, and
    /// <c>AddPostgresDiagnostics</c>. Read like the other: a diff is deliberate, never accepted by hand.
    /// </summary>
    [Fact]
    public async Task The_diagnostics_public_api_has_not_changed_unintentionally()
    {
        await Verify(PublicApi(typeof(PostgresDiagnosticsOptions).Assembly), extension: "txt")
            .UseDirectory("Verify")
            .UseFileName("PublicApiTest_DataStudioPostgresDiagnostics");
    }

    /// <summary>
    /// The database core's baseline (3.0): the package has no public type - everything in it is internal, shared with the packages built on it - so what the generator
    /// writes for it is nothing at all. That is asserted as text rather than snapshotted: Verify reads an empty <c>.verified.txt</c> as no baseline. A public type
    /// appearing here is a mistake, not a feature.
    /// </summary>
    [Fact]
    public void The_database_core_public_api_is_empty()
    {
        PublicApi(typeof(DataStudio.Database.Services.StudioScope).Assembly).Should().BeNullOrWhiteSpace(
            "the core's surface is the empty one: a public type here would be an API nobody designed");
    }

    /// <summary>
    /// The database kit's baseline (3.0): the package has no public type either - its pages and services are internal, shared with the modules built on it, and its
    /// Razor components are the studio's UI, which the baseline leaves out (D20) - so the generator writes nothing at all, asserted as text for the reason the core's is.
    /// </summary>
    [Fact]
    public void The_database_kit_public_api_is_empty()
    {
        PublicApi(typeof(DataStudio.Database.Services.Settings.DatabaseKitRegistration).Assembly).Should().BeNullOrWhiteSpace(
            "the kit's surface is the empty one: a public type here would be an API nobody designed");
    }

    private static string PublicApi(System.Reflection.Assembly assembly)
    {
        var options = new ApiGeneratorOptions
        {
            // The same generator options as the Marten module's baseline, for the same reasons.
            ExcludeAttributes =
            [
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

    /// <summary>
    /// The thirty-seven public types of the two assemblies, by name, so an extra one fails with its name rather than a diff:
    /// the studio's five (its options, capabilities, resource, registration and mapping) and the engine's thirty-two - the
    /// registration, the options it shares as a base, the seven inbound types, the twenty of the diagnostics read model (API
    /// design §5.1, and issue #31's <c>PostgresWalSection</c>), the two that link into the studio (issue #24) and the
    /// health-check export (0.11-C).
    /// </summary>
    [Fact]
    public void The_public_types_are_the_registration_types_the_inbound_types_and_the_diagnostics_read_model()
    {
        Exported(typeof(PostgresOptions).Assembly).Should().Equal(
            "DataStudio.Postgres.PostgresCapabilities",
            "DataStudio.Postgres.PostgresOptions",
            "DataStudio.Postgres.PostgresResource",
            "DataStudio.PostgresDataStudioBuilderExtensions");

        Exported(typeof(PostgresDiagnosticsOptions).Assembly).Should().Equal(
            "DataStudio.Postgres.IPostgresCapacitySource",
            "DataStudio.Postgres.IPostgresConnectionHistoryStore",
            "DataStudio.Postgres.IPostgresDatabaseSource",
            "DataStudio.Postgres.IPostgresDiagnostics",
            "DataStudio.Postgres.IPostgresPoolIdentitySource",
            "DataStudio.Postgres.PostgresActionKind",
            "DataStudio.Postgres.PostgresCheck",
            "DataStudio.Postgres.PostgresComputeCapacity",
            "DataStudio.Postgres.PostgresConnectionCounts",
            "DataStudio.Postgres.PostgresConnectionHistoryOptions",
            "DataStudio.Postgres.PostgresConnectionHistorySection",
            "DataStudio.Postgres.PostgresConnectionHistoryServiceCollectionExtensions",
            "DataStudio.Postgres.PostgresConnectionPeak",
            "DataStudio.Postgres.PostgresConnectionSample",
            "DataStudio.Postgres.PostgresConnectionsSection",
            "DataStudio.Postgres.PostgresDatabaseRef",
            "DataStudio.Postgres.PostgresDiagnosticsHealthChecksBuilderExtensions",
            "DataStudio.Postgres.PostgresDiagnosticsOptions",
            "DataStudio.Postgres.PostgresDiagnosticsRequest",
            "DataStudio.Postgres.PostgresDiagnosticsServiceCollectionExtensions",
            "DataStudio.Postgres.PostgresDiagnosticsSnapshot",
            "DataStudio.Postgres.PostgresExtension",
            "DataStudio.Postgres.PostgresFinding",
            "DataStudio.Postgres.PostgresFindingCategory",
            "DataStudio.Postgres.PostgresFindingGroup",
            "DataStudio.Postgres.PostgresIndex",
            "DataStudio.Postgres.PostgresIndexOrigin",
            "DataStudio.Postgres.PostgresIndexesSection",
            "DataStudio.Postgres.PostgresPage",
            "DataStudio.Postgres.PostgresPageLink",
            "DataStudio.Postgres.PostgresPlatformKind",
            "DataStudio.Postgres.PostgresReadOutcome",
            "DataStudio.Postgres.PostgresServerInfo",
            "DataStudio.Postgres.PostgresSetting",
            "DataStudio.Postgres.PostgresSettingsSection",
            "DataStudio.Postgres.PostgresSeverity",
            "DataStudio.Postgres.PostgresStatement",
            "DataStudio.Postgres.PostgresStatementsSection",
            "DataStudio.Postgres.PostgresStorageSection",
            "DataStudio.Postgres.PostgresTableOwnership",
            "DataStudio.Postgres.PostgresTableStorage",
            "DataStudio.Postgres.PostgresWalSection");
    }

    [Fact]
    public void The_database_core_has_no_public_type()
    {
        Exported(typeof(DataStudio.Database.Services.StudioScope).Assembly).Should().BeEmpty("the core is internal to the packages built on it");
    }

    private static string[] Exported(System.Reflection.Assembly assembly) =>
    [
        .. assembly.GetExportedTypes()
            .Where(static type => !typeof(IComponent).IsAssignableFrom(type) && type.Name != "_Imports")
            .Select(static type => type.FullName!)
            .Order(StringComparer.Ordinal),
    ];
}
