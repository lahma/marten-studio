using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>
/// The kit's object page over a catalog whose read of what uses what fails: it is one part of the page, so the page stands with everything else and says which
/// part it could not read. The catalog is SQLite's over a real file, with that one read answered by the test.
/// </summary>
public sealed class ObjectUsesFailureTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly string path;

    public ObjectUsesFailureTests() => path = TestDatabase.Create(folder);

    public void Dispose() => folder.Dispose();

    [Fact]
    public async Task A_uses_read_that_fails_leaves_the_object_page_with_all_the_rest()
    {
        using ServiceProvider host = Host(new InvalidOperationException("no dependencies today"));

        DatabaseObjectDetail detail = await ObjectAsync(host, "t");

        detail.Refusal.Should().Be(DatabaseRefusal.None);
        detail.Found.Should().BeTrue();
        detail.Columns.Should().NotBeEmpty();
        detail.Uses!.Uses.Should().BeEmpty();
        detail.Uses.UsedBy.Should().BeEmpty();
        detail.Uses.Unread.Should().StartWith(SqliteText.Instance.UsesNotRead + " The catalog could not be read: ");
    }

    [Fact]
    public async Task A_cancellation_in_the_uses_read_is_still_a_cancellation()
    {
        using ServiceProvider host = Host(new OperationCanceledException());

        Func<Task> read = async () => await ObjectAsync(host, "t");

        await read.Should().ThrowAsync<OperationCanceledException>();
    }

    private ServiceProvider Host(Exception uses) =>
        SqliteHost.Build(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)));
            },
            services => services.AddSingleton<IDatabaseCatalogSource>(provider => new FailingUses(ActivatorUtilities.CreateInstance<SqliteCatalogSource>(provider), uses)));

    private static async Task<DatabaseObjectDetail> ObjectAsync(ServiceProvider host, string table)
    {
        using IServiceScope scope = host.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<IDatabaseObjectService>()
            .GetObjectAsync(new StudioScope("db", "db", null), "main", table, Xunit.TestContext.Current.CancellationToken);
    }

    /// <summary>A catalog source that answers as the one behind it does, but for what uses what, which fails.</summary>
    private sealed class FailingUses(IDatabaseCatalogSource source, Exception failure) : IDatabaseCatalogSource
    {
        public Task<IReadOnlyList<CatalogSchema>> ReadSchemasAsync(IStudioDatabase database, CancellationToken cancellationToken) =>
            source.ReadSchemasAsync(database, cancellationToken);

        public Task<CatalogSnapshot> ReadAsync(IStudioDatabase database, IReadOnlyList<string> schemas, CatalogParts parts, string nameFilter, int cap, CancellationToken cancellationToken) =>
            source.ReadAsync(database, schemas, parts, nameFilter, cap, cancellationToken);

        public Task<IReadOnlyList<CatalogObjectCount>> ReadCountsAsync(IStudioDatabase database, IReadOnlyList<string> schemas, IReadOnlyList<string> hiddenTables, CancellationToken cancellationToken) =>
            source.ReadCountsAsync(database, schemas, hiddenTables, cancellationToken);

        public Task<CatalogRelationDetail?> ReadRelationAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
            source.ReadRelationAsync(database, schema, name, cancellationToken);

        public Task<CatalogSequence?> ReadSequenceAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
            source.ReadSequenceAsync(database, schema, name, cancellationToken);

        public Task<CatalogSequenceValue?> ReadSequenceValueAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
            source.ReadSequenceValueAsync(database, schema, name, cancellationToken);

        public Task<CatalogDefinition?> ReadViewDefinitionAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
            source.ReadViewDefinitionAsync(database, schema, name, cancellationToken);

        public Task<CatalogDefinition?> ReadTableDefinitionAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
            source.ReadTableDefinitionAsync(database, schema, name, cancellationToken);

        public Task<PhysicalForeignKeyRead> ReadForeignKeysAsync(IStudioDatabase database, IReadOnlyList<string> schemas, int cap, CancellationToken cancellationToken) =>
            source.ReadForeignKeysAsync(database, schemas, cap, cancellationToken);

        public Task<CatalogDefinition?> ReadRoutineDefinitionAsync(IStudioDatabase database, string schema, string name, string identityArguments, CancellationToken cancellationToken) =>
            source.ReadRoutineDefinitionAsync(database, schema, name, identityArguments, cancellationToken);

        public Task<CatalogDefinition?> ReadTriggerDefinitionAsync(IStudioDatabase database, string schema, string table, string name, CancellationToken cancellationToken) =>
            source.ReadTriggerDefinitionAsync(database, schema, table, name, cancellationToken);

        public Task<CatalogDefinition?> ReadObjectDefinitionAsync(IStudioDatabase database, DatabaseObjectKind kind, string schema, string name, CancellationToken cancellationToken) =>
            source.ReadObjectDefinitionAsync(database, kind, schema, name, cancellationToken);

        public Task<CatalogUses?> ReadUsesAsync(IStudioDatabase database, DatabaseObjectKind kind, string schema, string name, int cap, CancellationToken cancellationToken) =>
            Task.FromException<CatalogUses?>(failure);
    }
}
