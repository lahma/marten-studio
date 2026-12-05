using System.Security.Cryptography;

using DataStudio.Sqlite.Internal.Sql;

using Microsoft.Data.Sqlite;

using Weasel.Core;
using Weasel.Sqlite;

namespace DataStudio.Fisher.Tests.Sql;

/// <summary>
/// The Schema page's first decision (P401D, MAP-P401 §1.5): Weasel's <c>SchemaMigration.DetermineAsync</c> runs on the SQLite module's <b>guarded</b> read connection - <c>Mode=ReadOnly</c>,
/// <c>query_only</c> and the authorizer of D52 installed - and the authorizer refuses nothing Weasel's introspection needs. Proved on an applied file, an outdated one, a 0-byte one and a missing one.
/// </summary>
public class FisherSchemaCheckGuardTests
{
    /// <summary>The declared objects of the store, as the check reads them: pure, built from the options, opening nothing.</summary>
    private static ISchemaObject[] Declared(global::Fisher.DocumentStore store) =>
        [.. store.Tenancy.AllDatabases().Single().BuildFeatureSchemas().SelectMany(static x => x.Objects)];

    private static Task<SchemaMigration> DetermineAsync(string connectionString, ISchemaObject[] declared) =>
        new SqliteStatementRunner(TimeSpan.FromSeconds(30)).RunAsync(
            connectionString,
            connection => SchemaMigration.DetermineAsync(connection, new SqliteMigrator(), CancellationToken.None, declared).GetAwaiter().GetResult(),
            CancellationToken.None);

    private static string Hash(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        return Convert.ToHexString(SHA256.HashData(stream));
    }

    [Fact]
    public async Task An_applied_file_has_no_difference_through_the_guarded_connection()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        string before = Hash(file.FilePath);

        SchemaMigration migration = await DetermineAsync(file.ConnectionString, Declared(file.Store));

        migration.Difference.Should().Be(SchemaPatchDifference.None);
        migration.Deltas.Should().NotBeEmpty().And.OnlyContain(static x => x.Difference == SchemaPatchDifference.None);
        Hash(file.FilePath).Should().Be(before);
    }

    [Fact]
    public async Task A_file_made_by_an_older_configuration_reports_an_update_and_the_tables_it_lacks()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using DocumentStoreScope declaring = DocumentStoreScope.Declaring(file, withGhost: true, withExtraDuplicate: true);

        SchemaMigration migration = await DetermineAsync(file.ConnectionString, Declared(declaring.Store));

        migration.Difference.Should().Be(SchemaPatchDifference.Update);
        migration.Deltas.Where(static x => x.Difference == SchemaPatchDifference.Create).Select(static x => x.SchemaObject.Identifier.Name)
            .Should().Contain(static x => x.Contains("ghost", StringComparison.OrdinalIgnoreCase));
        migration.Deltas.Where(static x => x.Difference == SchemaPatchDifference.Update).Select(static x => x.SchemaObject.Identifier.Name)
            .Should().Contain(static x => x.Contains("customer", StringComparison.OrdinalIgnoreCase));

        // A preview renders; it is text, and nothing was run.
        StringWriter writer = new();
        migration.WriteAllUpdates(writer, new SqliteMigrator(), JasperFx.AutoCreate.CreateOrUpdate);
        writer.ToString().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task A_zero_byte_file_shows_every_object_as_to_be_created_and_stays_zero_bytes()
    {
        using Support.TempFiles files = new();
        files.Touch("empty.db");
        await using DocumentStoreScope declaring = DeclaringOver(files.FileNamed("empty.db"));

        SchemaMigration migration = await DetermineAsync(files.ConnectionStringFor("empty.db"), Declared(declaring.Store));

        migration.Difference.Should().Be(SchemaPatchDifference.Create);
        migration.Deltas.Should().NotBeEmpty().And.OnlyContain(static x => x.Difference == SchemaPatchDifference.Create);
        new FileInfo(files.FileNamed("empty.db")).Length.Should().Be(0);
        files.Entries().Should().Equal("empty.db");
    }

    [Fact]
    public async Task A_missing_file_fails_to_open_and_creates_nothing()
    {
        using Support.TempFiles files = new();
        await using DocumentStoreScope declaring = DeclaringOver(files.FileNamed("missing.db"));

        Func<Task> act = () => DetermineAsync(files.ConnectionStringFor("missing.db"), Declared(declaring.Store));

        (await act.Should().ThrowAsync<SqliteException>()).Which.SqliteErrorCode.Should().Be(14);
        files.Entries().Should().BeEmpty();
    }

    private static DocumentStoreScope DeclaringOver(string path) =>
        DocumentStoreScope.Over(path);
}
