using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>
/// A table's definition, read through the kit's service (P204E, REVIEW-2F F3): it is the statement the table was created with, and - as a routine's or a trigger's text is - it is never
/// printed when it names a table the host hides, which a store module over SQLite will have.
/// </summary>
public sealed class TableDefinitionTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly string path;

    public TableDefinitionTests()
    {
        path = TestDatabase.Create(folder);

        using Microsoft.Data.Sqlite.SqliteConnection connection = new(TestDatabase.HostString(path));
        connection.Open();
        TestDatabase.Execute(connection, "CREATE TABLE lone (id INTEGER PRIMARY KEY, label TEXT)");
    }

    public void Dispose() => folder.Dispose();

    private ServiceProvider Host(Action<IServiceCollection>? register = null) =>
        SqliteHost.Build(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)));
            },
            register);

    private static async Task<DatabaseObjectDefinition> DefinitionAsync(ServiceProvider host, string table)
    {
        using IServiceScope scope = host.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<IDatabaseObjectService>().GetDefinitionAsync(
            new StudioScope("db", "db", null),
            new DatabaseObjectRef(DatabaseObjectKind.Table, "main", table),
            Xunit.TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_table_that_names_no_hidden_table_has_its_definition()
    {
        using ServiceProvider host = Host();

        DatabaseObjectDefinition definition = await DefinitionAsync(host, "t");

        definition.Refusal.Should().Be(DatabaseRefusal.None);
        definition.Sql.Should().Contain("CREATE TABLE t").And.Contain("REFERENCES o");
    }

    [Fact]
    public async Task A_table_whose_definition_names_a_table_the_host_hides_has_none_and_the_name_is_never_printed()
    {
        using ServiceProvider host = Host(static services => services.AddScoped<IDatabaseDeclarationsSource, HidingDeclarations>());

        DatabaseObjectDefinition refused = await DefinitionAsync(host, "t");

        refused.Refusal.Should().Be(DatabaseRefusal.HiddenDependency);
        refused.Sql.Should().BeNull();
        refused.Reason.Should().Be(host.GetRequiredService<IDatabaseSettings>().Text.HiddenTableNamedDenial);
        (refused.Reason ?? string.Empty).Should().NotContain("REFERENCES o");

        // A table that names none still has its definition, so the refusal is the text's and not the table's.
        DatabaseObjectDefinition allowed = await DefinitionAsync(host, "lone");
        allowed.Refusal.Should().Be(DatabaseRefusal.None);
        allowed.Sql.Should().Contain("CREATE TABLE lone");
    }
}
