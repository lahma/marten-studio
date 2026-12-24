using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Sources;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>The catalog reads of the reach check (D58). Every name is read without the blanks the catalog pads it with.</summary>
internal static class FirebirdReachQueries
{
    private const string Dependencies =
        "select trim(trailing from rdb$dependent_name), cast(rdb$dependent_type as integer), trim(trailing from rdb$depended_on_name), "
        + "cast(rdb$depended_on_type as integer), trim(trailing from rdb$package_name) from rdb$dependencies";

    private const string Relations =
        "select trim(trailing from rdb$relation_name), cast(iif(rdb$view_blr is null, 0, 1) as integer), rdb$view_source, "
        + "cast(iif(rdb$external_file is null, 0, 1) as integer) from rdb$relations";

    private const string Columns =
        "select trim(trailing from f.rdb$relation_name), trim(trailing from f.rdb$field_name), trim(trailing from f.rdb$field_source) "
        + "from rdb$relation_fields f join rdb$relations r on r.rdb$relation_name = f.rdb$relation_name where coalesce(r.rdb$system_flag, 0) = 0";

    private const string ComputedFields =
        "select trim(trailing from rdb$field_name), rdb$computed_source from rdb$fields where rdb$computed_blr is not null";

    private const string DomainChecks =
        "select trim(trailing from rdb$field_name), rdb$validation_source from rdb$fields where rdb$validation_blr is not null";

    private const string Procedures =
        "select trim(trailing from rdb$procedure_name), trim(trailing from rdb$package_name), rdb$procedure_source, "
        + "cast(iif(rdb$engine_name is null and rdb$entrypoint is null, 0, 1) as integer) from rdb$procedures where coalesce(rdb$system_flag, 0) = 0";

    private const string Functions =
        "select trim(trailing from rdb$function_name), trim(trailing from rdb$package_name), rdb$function_source, "
        + "cast(iif(rdb$engine_name is null and rdb$entrypoint is null and rdb$module_name is null, 0, 1) as integer) "
        + "from rdb$functions where coalesce(rdb$system_flag, 0) = 0";

    private const string Packages =
        "select trim(trailing from rdb$package_name), cast(coalesce(rdb$system_flag, 0) as integer), rdb$package_header_source, rdb$package_body_source "
        + "from rdb$packages";

    /// <summary>
    /// The verdicts on the database, read in <paramref name="session" />'s own transaction: what the browser caches, and what a console run reads afresh, in the
    /// statement's own transaction.
    /// </summary>
    public static async Task<FirebirdReachMap> ReadMapAsync(FirebirdReadSession session, CancellationToken cancellationToken) =>
        FirebirdReach.Close(await ReadRowsAsync(session, cancellationToken).ConfigureAwait(false));

    /// <summary>The rows the closure follows.</summary>
    public static async Task<FirebirdReachRows> ReadRowsAsync(FirebirdReadSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        List<FirebirdDependency> dependencies = await session.CreateCommand(Dependencies).ListAsync(
            static row => new FirebirdDependency(row.GetString(0), Number(row, 1), row.GetString(2), Number(row, 3), Text(row, 4)),
            cancellationToken).ConfigureAwait(false);

        List<FirebirdRelationRow> relations = await session.CreateCommand(Relations).ListAsync(
            static row => new FirebirdRelationRow(row.GetString(0), Number(row, 1) == 1, Text(row, 2), Number(row, 3) == 1),
            cancellationToken).ConfigureAwait(false);

        List<FirebirdColumnField> columns = await session.CreateCommand(Columns).ListAsync(
            static row => new FirebirdColumnField(row.GetString(0), row.GetString(1), row.GetString(2)),
            cancellationToken).ConfigureAwait(false);

        List<FirebirdComputedField> computed = await session.CreateCommand(ComputedFields).ListAsync(
            static row => new FirebirdComputedField(row.GetString(0), Text(row, 1)),
            cancellationToken).ConfigureAwait(false);

        List<FirebirdDomainCheck> checks = await session.CreateCommand(DomainChecks).ListAsync(
            static row => new FirebirdDomainCheck(row.GetString(0), Text(row, 1)),
            cancellationToken).ConfigureAwait(false);

        List<FirebirdRoutineRow> routines = await session.CreateCommand(Procedures).ListAsync(
            static row => Routine(FirebirdRoutineKind.Procedure, row),
            cancellationToken).ConfigureAwait(false);

        routines.AddRange(await session.CreateCommand(Functions).ListAsync(
            static row => Routine(FirebirdRoutineKind.Function, row),
            cancellationToken).ConfigureAwait(false));

        List<FirebirdPackageRow> packages = await session.CreateCommand(Packages).ListAsync(
            static row => new FirebirdPackageRow(row.GetString(0), Number(row, 1) == 1, Text(row, 2), Text(row, 3)),
            cancellationToken).ConfigureAwait(false);

        return new FirebirdReachRows(dependencies, relations, columns, computed, checks, routines, packages);
    }

    private static FirebirdRoutineRow Routine(FirebirdRoutineKind kind, FirebirdRows row) =>
        new(kind, row.GetString(0), Text(row, 1), Text(row, 2), Number(row, 3) == 1);

    private static string? Text(FirebirdRows row, int ordinal) => row.IsDBNull(ordinal) ? null : row.GetString(ordinal);

    /// <remarks>Every number the statements above select is cast to an integer.</remarks>
    private static int Number(FirebirdRows row, int ordinal) => row.GetInt32(ordinal);
}

/// <summary>
/// The reach check's verdicts for the browser, remembered as the catalog's reads are (the same cache, the same sixty seconds). A console run does not use it: it reads
/// the catalog in its own transaction (<see cref="FirebirdReachQueries.ReadMapAsync" />).
/// </summary>
/// <param name="reader">The module's reader.</param>
internal sealed class FirebirdReachSource(FirebirdReader reader)
{
    private readonly CatalogCache<FirebirdReachMap> cache = new();

    /// <summary>The verdicts on <paramref name="database" />.</summary>
    public async Task<FirebirdReachMap> GetAsync(IStudioDatabase database, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);

        if (cache.TryGet(database.Identity, out FirebirdReachMap cached))
        {
            return cached;
        }

        FirebirdReachMap read = await reader.ReadAsync(database, FirebirdReachQueries.ReadMapAsync, cancellationToken).ConfigureAwait(false);
        cache.Set(database.Identity, read);

        return read;
    }
}
