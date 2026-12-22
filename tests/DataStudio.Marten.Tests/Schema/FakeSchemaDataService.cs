using DataStudio.Marten.Services.Schema;
using DataStudio.Database.Services;

namespace DataStudio.Marten.Tests.Schema;

/// <summary>
/// What the Schema page is given, said outright by a test.
/// </summary>
/// <remarks>
/// Hand-written rather than a mocking framework's call matcher (AGENTS.md's package budget says so): the
/// data seam is our own interface, the whole fake fits on a screen, and what it records is exactly what
/// the page tests are about - whether the page called the service at all.
/// </remarks>
internal sealed class FakeSchemaDataService : ISchemaDataService
{
    /// <summary>What <see cref="CheckAsync" /> answers.</summary>
    public SchemaCheck Check { get; set; } = SchemaCheck.Matches(["studio"], "Marten reports a match.");

    /// <summary>What <see cref="PreviewAsync" /> answers.</summary>
    public MigrationPreview Preview { get; set; } = MigrationPreview.None;

    /// <summary>What <see cref="CheckAsync" /> and <see cref="PreviewAsync" /> throw instead, when a test is about the failure.</summary>
    public Exception? Failure { get; set; }

    /// <summary>What <see cref="TablesAsync" /> answers.</summary>
    public SchemaTables Tables { get; set; } = SchemaTables.Empty;

    /// <summary>What <see cref="IndexesAsync" /> answers.</summary>
    public SchemaIndexes Indexes { get; set; } = SchemaIndexes.Empty;

    /// <summary>What <see cref="FunctionsAsync" /> answers.</summary>
    public SchemaFunctions Functions { get; set; } = SchemaFunctions.Empty;

    /// <summary>What <see cref="DdlAsync" /> answers.</summary>
    public DdlScript Ddl { get; set; } = DdlScript.Empty;

    /// <summary>How many times each method was called.</summary>
    public int Checks { get; private set; }

    /// <inheritdoc cref="Checks" />
    public int Previews { get; private set; }

    /// <summary>
    /// How many times the DDL script was asked for.
    /// </summary>
    /// <remarks>
    /// Counted because producing the script walks <c>AllObjects()</c>, which can create Marten's own HiLo
    /// objects - so "nobody asked for it on navigation" is a fact a test has to be able to assert.
    /// </remarks>
    public int Ddls { get; private set; }

    public Task<SchemaCheck> CheckAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        Checks++;
        return Failure is null ? Task.FromResult(Check) : Task.FromException<SchemaCheck>(Failure);
    }

    public Task<MigrationPreview> PreviewAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        Previews++;
        return Failure is null ? Task.FromResult(Preview) : Task.FromException<MigrationPreview>(Failure);
    }

    public Task<SchemaTables> TablesAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
        Task.FromResult(Tables);

    public Task<SchemaIndexes> IndexesAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
        Task.FromResult(Indexes);

    /// <summary>What <see cref="IndexDefinitionAsync" /> answers, by index name; an index not named is not found.</summary>
    public Dictionary<string, SchemaIndexDefinition> IndexDefinitions { get; } = new(StringComparer.Ordinal);

    /// <summary>The index names <see cref="IndexDefinitionAsync" /> was asked for, in order.</summary>
    public List<string> IndexDefinitionRequests { get; } = [];

    public Task<SchemaIndexDefinition> IndexDefinitionAsync(
        StudioScope scope,
        string schema,
        string table,
        string name,
        CancellationToken cancellationToken = default)
    {
        IndexDefinitionRequests.Add(name);

        return Task.FromResult(IndexDefinitions.TryGetValue(name, out SchemaIndexDefinition? found) ? found : SchemaIndexDefinition.NotFound(schema, name));
    }

    public Task<SchemaFunctions> FunctionsAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
        Task.FromResult(Functions);

    public Task<DdlScript> DdlAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        Ddls++;
        return Task.FromResult(Ddl);
    }

    public Task<string> DatabaseIdentityAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
        Task.FromResult("localhost.marten");
}
