using DataStudio.Database.Services;
using DataStudio.Sqlite.Services.Sources;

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

        FisherDatabase? database;

        if (store.Tenancy is DynamicTenancy dynamic)
        {
            string tenant = TenantOf(file);
            string shown = StudioLogValue.Cap(tenant);

            if (file.IsDisabled)
            {
                return (null, FisherWords.SchemaTenantSuspended(shown));
            }

            if (!dynamic.Source.TryFindExisting(tenant, out _))
            {
                return (null, FisherWords.SchemaTenantNotExisting(shown));
            }

            try
            {
                database = store.Tenancy.ExistingDatabaseFor(tenant);
            }
            catch (JasperFx.MultiTenancy.DisabledTenantException)
            {
                // A source reports a suspended tenant whose file is there as existing (it asks for the file only), and Fisher refuses it afterwards.
                return (null, FisherWords.SchemaTenantSuspended(shown));
            }
            catch (JasperFx.MultiTenancy.UnknownTenantIdException)
            {
                return (null, FisherWords.SchemaTenantNotExisting(shown));
            }
        }
        else
        {
            database = file.FixedDatabase;
        }

        if (database is null)
        {
            return (null, FisherWords.SchemaNoFisherDatabase(file.FileName));
        }

        // Fisher answers from the databases it has already resolved, and a tenant that moved since is still the old file there: the one it returns has to be the one the visitor read.
        return IsFile(database, file) ? (database, null) : (null, FisherWords.SchemaFisherOtherFile(file.FileName));
    }

    /// <summary>
    /// The tenant an apply on <paramref name="file" /> asks Fisher about, and so the one it registers in a dynamic store: the first of the file's tenants, or the file's identity when it lists none.
    /// The page names this tenant before the apply, and <see cref="Find" /> asks for it, so the two cannot differ.
    /// </summary>
    /// <param name="file">The file.</param>
    public static string TenantOf(FisherFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return file.TenantIds.Count > 0 ? file.TenantIds[0] : file.Identity;
    }

    /// <summary>Whether Fisher's <paramref name="database" /> is on the file <paramref name="file" /> names: both connection strings' data sources, as full paths.</summary>
    private static bool IsFile(FisherDatabase database, FisherFile file)
    {
        string actual = new SqliteDatabase(file.Identity, database.ConnectionString, null).FilePath;
        string confirmed = file.Database.FilePath;

        if (actual.Length == 0 || confirmed.Length == 0)
        {
            return false;
        }

        try
        {
            return string.Equals(
                Path.GetFullPath(actual),
                Path.GetFullPath(confirmed),
                OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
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
