using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Fisher.Tests.Conventions;

/// <summary>
/// The stores, sources and tenancy of the Fisher module call nothing of Fisher that registers a tenant, creates a file, migrates a table or opens a session: the studio lists a store's files
/// and tenants from what the tenancy and its source already hold, and from the files themselves on its own guarded connection. The scan reads the module's code with its comments
/// stripped; the sibling suite that scans every call the module makes is the storage-ensuring one, and this is the narrower check of what this layer must never name.
/// </summary>
public class FisherTenancyCallTests
{
    /// <summary>Each of these registers a tenant, provisions, or opens a Fisher connection or session.</summary>
    private static readonly string[] Forbidden =
    [
        ".DatabaseFor(", ".ExistingDatabaseFor(", ".RefreshAsync(", ".OpenConnectionAsync(", ".CreateMigrationAsync(", ".CreateAllMigrationsAsync(",
        ".AssertDatabaseMatchesConfigurationAsync(", ".ApplyAllConfiguredChangesToDatabaseAsync(", ".PreviewHighWaterAdvanceAsync(", ".BuildProjectionDaemonAsync(",
        ".BuildProjectionDaemonsAsync(", ".LightweightSession(", ".OpenSession(", ".QuerySession(", ".IdentitySession(", ".DirtyTrackedSession(",
        "Tenancy.Default", "tenancy.Default", ".EnsureStorageExistsAsync(", ".EnsureEventStorageAsync(",
    ];

    [Fact]
    public void The_stores_sources_and_tenancy_register_nothing_and_provision_nothing()
    {
        string[] files = [.. Directory.EnumerateFiles(RepositoryRoot.Combine("src", "DataStudio.Fisher", "Services"), "*.cs"), .. Directory.EnumerateFiles(RepositoryRoot.Combine("src", "DataStudio.Fisher", "Internal"), "*.cs", SearchOption.AllDirectories)];
        files.Should().Contain(static x => x.EndsWith("FisherTenancyReader.cs", StringComparison.Ordinal), "an empty scan would pass for the wrong reason");

        List<string> offences = [];
        foreach (string file in files)
        {
            string code = string.Join('\n', File.ReadAllLines(file).Where(static x => !x.TrimStart().StartsWith("//", StringComparison.Ordinal)));

            offences.AddRange(Forbidden.Where(code.Contains).Select(x => Path.GetFileName(file) + ": " + x));
        }

        offences.Should().BeEmpty("a listing of a store's files must not register a tenant, create a file or migrate a table");
    }

    [Fact]
    public void A_tenant_sources_listing_is_asked_only_of_the_two_sources_that_hold_what_they_list()
    {
        string reader = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio.Fisher", "Services", "FisherTenancyReader.cs"));

        // The one call is the directory's and the in-memory source's, in the case that names exactly those two; the registry's own listing creates its file and table.
        int calls = reader.Split(".AllAsync(").Length - 1;
        calls.Should().Be(1);
        reader.Should().Contain("case DirectoryTenantSource or InMemoryTenantSource:");
        reader.IndexOf(".AllAsync(", StringComparison.Ordinal).Should().BeGreaterThan(reader.IndexOf("case DirectoryTenantSource or InMemoryTenantSource:", StringComparison.Ordinal))
            .And.BeLessThan(reader.IndexOf("case MasterTableTenantSource", StringComparison.Ordinal));
    }
}
