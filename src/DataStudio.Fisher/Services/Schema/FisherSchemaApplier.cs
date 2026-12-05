using DataStudio.Database.Services;

using Fisher;
using Fisher.Storage;

using JasperFx;

using Weasel.Core;

namespace DataStudio.Fisher.Services.Schema;

/// <summary>
/// The only code of the module that asks Fisher to change a database's schema, and the only one that asks a tenancy for a database by tenant. Both are gated by
/// <c>ApplySchemaChanges</c> in <see cref="FisherSchemaService" />, which calls this after the capability, both policies, the typed confirmation and the preview; <c>FisherStorageEnsuringCallTests</c>
/// allows these two calls here and nowhere else (D54).
/// </summary>
internal static class FisherSchemaApplier
{
    /// <summary>
    /// The Fisher database behind <paramref name="file" />, or why there is none.
    /// </summary>
    /// <remarks>
    /// A store whose files are named at configuration lists them already: the database is the one the listing built the file from (<see cref="FisherFile.FixedDatabase" />). A runtime tenant's file is found only
    /// through the tenant source's own <c>TryFindExisting</c>, which answers for an id that was never registered only when its file is there, and then through the tenancy's
    /// <c>ExistingDatabaseFor</c>, which <em>registers</em> the tenant in the running process (the decision D-5; the page says so before it asks).
    /// </remarks>
    /// <param name="store">The store.</param>
    /// <param name="file">The file the visitor resolved.</param>
    public static (FisherDatabase? Database, string? Refusal) Find(IDocumentStore store, FisherFile file)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(file);

        if (store.Tenancy is DynamicTenancy dynamic)
        {
            string? tenant = file.TenantIds.FirstOrDefault(id => dynamic.Source.TryFindExisting(id, out _));

            return tenant is null
                ? (null, FisherWords.SchemaTenantNotExisting(StudioLogValue.Cap(file.TenantIds.Count > 0 ? file.TenantIds[0] : file.Identity)))
                : (store.Tenancy.ExistingDatabaseFor(tenant), null);
        }

        return file.FixedDatabase is { } found ? (found, null) : (null, FisherWords.SchemaNoFisherDatabase(file.FileName));
    }

    /// <summary>Applies the options' schema to the file under <c>AutoCreate.CreateOrUpdate</c>, never <c>All</c>.</summary>
    /// <param name="database">A database <see cref="Find" /> returned.</param>
    /// <param name="cancellationToken">The apply's own token, never the circuit's.</param>
    public static Task<SchemaPatchDifference> ApplyAsync(FisherDatabase database, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);

        return database.ApplyAllConfiguredChangesToDatabaseAsync(AutoCreate.CreateOrUpdate, ct: cancellationToken);
    }
}
