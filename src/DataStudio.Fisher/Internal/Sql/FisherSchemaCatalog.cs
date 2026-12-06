using System.Globalization;

using DataStudio.Database.Services.Sources;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Schema;
using DataStudio.Sqlite.Internal.Sql;

using Fisher;

using JasperFx;

using Weasel.Core;
using Weasel.Sqlite;

namespace DataStudio.Fisher.Internal.Sql;

/// <summary>
/// The Schema page's reads, and the one place Weasel's migration is asked what it would do: the objects this host's Fisher options declare, compared with the file on the SQLite module's
/// <b>guarded</b> read connection (D52), and rendered as the SQL the migration would run - never applied here.
/// </summary>
/// <remarks>
/// <para>
/// <b>What it calls.</b> The declared objects come from the store's own database object, <c>BuildFeatureSchemas()</c>, which builds them from the options and opens nothing. The comparison is
/// <c>SchemaMigration.DetermineAsync</c> over a connection the SQLite module opened read-only with <c>query_only</c> and its authorizer, which admits the catalog reads the introspection makes
/// (<c>FisherSchemaCheckGuardTests</c> proves it on an applied, an outdated, a 0-byte and a missing file). It never calls the store-level migration, assertion or apply overloads, which create a
/// 0-byte file for a missing database or register tenants; <c>FisherStorageEnsuringCallTests</c> bans them.
/// </para>
/// <para>This file holds no SQL text of its own: the statements are Weasel's, run on the guarded connection.</para>
/// </remarks>
internal static class FisherSchemaCatalog
{
    /// <summary>What one pass on the guarded connection read: the file's own facts and the comparison.</summary>
    /// <param name="Facts">The file's journal mode, <c>user_version</c>, <c>application_id</c> and the library's version.</param>
    /// <param name="Migration">What the migration would change.</param>
    internal sealed record Examined(SqliteConnectionFacts Facts, SchemaMigration Migration);

    /// <summary>The objects the store's options declare, built from the options alone.</summary>
    /// <param name="store">The store.</param>
    public static ISchemaObject[] Declared(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        return [.. store.Database.BuildFeatureSchemas().SelectMany(static x => x.Objects)];
    }

    /// <summary>Reads the file's facts and compares it with <paramref name="declared" />, on one guarded connection that is closed when the call ends.</summary>
    /// <param name="runner">The SQLite module's runner, with its budget.</param>
    /// <param name="database">The file's database.</param>
    /// <param name="declared">What the options declare.</param>
    /// <param name="cancellationToken">Interrupts the read.</param>
    public static Task<Examined> ExamineAsync(SqliteStatementRunner runner, IStudioDatabase database, ISchemaObject[] declared, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(declared);

        // The runner's work is synchronous on a worker thread, and Microsoft.Data.Sqlite completes every call synchronously, so the migration's await is already finished when it is asked for.
        return runner.RunAsync(
            database,
            connection => new Examined(
                SqlitePageQueries.ReadConnectionFacts(connection),
                SchemaMigration.DetermineAsync(connection, new SqliteMigrator(), cancellationToken, declared).GetAwaiter().GetResult()),
            cancellationToken);
    }

    /// <summary>The declared objects that are not as the file has them.</summary>
    /// <param name="migration">What the comparison found.</param>
    public static IReadOnlyList<FisherSchemaObject> Differences(SchemaMigration migration)
    {
        ArgumentNullException.ThrowIfNull(migration);

        return
        [
            .. migration.Deltas
                .Where(static x => x.Difference != SchemaPatchDifference.None)
                .Select(static x => new FisherSchemaObject(
                    x.SchemaObject.Identifier.Name,
                    x.SchemaObject is ITable ? "Table" : x.SchemaObject.GetType().Name,
                    x.Difference switch
                    {
                        SchemaPatchDifference.Create => FisherWords.SchemaObjectMissing,
                        SchemaPatchDifference.Update => FisherWords.SchemaObjectDiffers,
                        _ => x is ISchemaObjectDeltaWithRebuild { CanRebuildInPlace: true } ? FisherWords.SchemaObjectRebuilt : FisherWords.SchemaObjectInvalid,
                    })),
        ];
    }

    /// <summary>
    /// The SQL Fisher's migration would run under <c>AutoCreate.CreateOrUpdate</c>, as text, or empty when there is nothing to run. Rendered, never run: the writer is a string.
    /// </summary>
    /// <param name="migration">What the comparison found.</param>
    public static string Render(SchemaMigration migration)
    {
        ArgumentNullException.ThrowIfNull(migration);

        if (migration.Difference == SchemaPatchDifference.None)
        {
            return string.Empty;
        }

        using StringWriter writer = new(CultureInfo.InvariantCulture);
        migration.WriteAllUpdates(writer, new SqliteMigrator(), AutoCreate.CreateOrUpdate);

        return writer.ToString().Trim();
    }
}
