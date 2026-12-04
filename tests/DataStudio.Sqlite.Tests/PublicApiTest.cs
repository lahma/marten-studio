using Microsoft.AspNetCore.Components;

using PublicApiGenerator;

namespace DataStudio.Sqlite.Tests;

/// <summary>
/// Snapshots the whole public surface of the SQLite module (AGENTS.md hard rule 7): the registration (<c>AddSqlite</c>), its options and capabilities, the resource an authorization
/// handler is shown, and the two inbound types a host implements or builds to list its own databases (<c>ISqliteDatabaseSource</c>, and <c>SqliteOptions.AddDatabaseSource</c>'s). Anything
/// else appearing in the baseline is a mistake rather than a feature (D12).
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
        await Verify(PublicApi(typeof(SqliteOptions).Assembly), extension: "txt")
            .UseDirectory("Verify")
            .UseFileName("PublicApiTest_DataStudioSqlite");
    }

    /// <summary>The public types by name, so an extra one fails with its name rather than a diff.</summary>
    [Fact]
    public void The_public_types_are_the_registration_the_options_the_capabilities_the_resource_and_the_database_source()
    {
        Exported(typeof(SqliteOptions).Assembly).Should().Equal(
            "DataStudio.Sqlite.ISqliteDatabaseSource",
            "DataStudio.Sqlite.SqliteCapabilities",
            "DataStudio.Sqlite.SqliteOptions",
            "DataStudio.Sqlite.SqliteResource",
            "DataStudio.SqliteDataStudioBuilderExtensions");
    }

    private static string PublicApi(System.Reflection.Assembly assembly)
    {
        var options = new ApiGeneratorOptions
        {
            // The same generator options as the other modules' baselines, for the same reasons.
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

    private static string[] Exported(System.Reflection.Assembly assembly) =>
    [
        .. assembly.GetExportedTypes()
            .Where(static type => !typeof(IComponent).IsAssignableFrom(type) && type.Name != "_Imports")
            .Select(static type => type.FullName!)
            .Order(StringComparer.Ordinal),
    ];
}
