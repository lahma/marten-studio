using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Sources;

namespace DataStudio.Postgres.Services.Diagnostics;

/// <summary>What <see cref="IndexInventory.Build" /> made: the section, and how many tables a screen kept out of it.</summary>
/// <param name="Section">The section.</param>
/// <param name="TablesWithheld">How many tables the <c>mayName</c> screen kept out - none for the diagnostics API, which has no visitor.</param>
internal sealed record IndexInventoryResult(PostgresIndexesSection Section, int TablesWithheld);

/// <summary>
/// The snapshot's <c>indexes</c> section from the regular sweep's own index read: pure, so each rule is a unit test's (packet
/// 760-IX). No statement is run for it - the sweep read the indexes for the checks that judge tables by them, and keeps the read.
/// </summary>
/// <remarks>
/// <para>
/// <b>One builder, two readers.</b> The diagnostics API (no visitor) passes every table and the identity; the studio's snapshot
/// download passes its visitor's gates - which table's name the database browser's gate shows, and each definition through the
/// gate's mask - so a section is never built twice with two sets of rules.
/// </para>
/// <para>
/// <b>Order and bound.</b> By table - the tables whose listed indexes weigh most (their estimated sizes together) first, then by schema and table name - then each table's indexes by size (largest first) and name; at most
/// <see cref="MaxIndexes" />, the rest counted in <see cref="PostgresIndexesSection.IndexesLeftOut" />. A table the sweep found
/// locked for a schema change keeps its indexes - the catalog's validity, scans and size need no lock - but has no definition or
/// column text, which <c>pg_get_indexdef</c> would have queued behind the lock to deparse.
/// </para>
/// </remarks>
internal static class IndexInventory
{
    /// <summary>The most indexes the section lists.</summary>
    public const int MaxIndexes = 1000;

    /// <summary>What the section says when some tables' indexes were listed without their definitions.</summary>
    public const string UndeparsedNote =
        "Some tables were locked for a schema change when the sweep read their indexes: those indexes are listed with their validity, size "
        + "and scans, and without their definition or columns.";

    /// <summary>What the section says when it is cut at <see cref="MaxIndexes" />.</summary>
    public const string CappedNote = "The list holds at most 1,000 indexes; the rest are left out, and their number is said beside it.";

    /// <summary>What the section says when the sweep kept no index read and its index checks did not fail.</summary>
    public const string NotReadNote =
        "The sweep kept no index read: this studio registers no table source, or the read of the indexes was refused. The index checks "
        + "(T03, T04, T05, T15, T25) say which.";

    /// <summary>What the section says when the sweep's read of the indexes failed.</summary>
    public const string ReadFailedNote =
        "The sweep's read of the indexes failed: the index checks (T03, T04, T05, T15, T25) say why, and the server log has it (event 9222).";

    /// <summary>The codes of the checks that judge a table by its indexes: when all of them failed, the read did.</summary>
    internal static readonly IReadOnlyList<string> IndexCheckCodes = ["T03", "T04", "T05", "T15", "T25"];

    /// <summary>The section a sweep that kept no index read gives.</summary>
    /// <param name="failed">Whether the index checks failed (<see cref="PostgresReadOutcome.Failed" />) rather than stood down.</param>
    /// <param name="measuredAt">When the sweep read.</param>
    public static PostgresIndexesSection Absent(bool failed, DateTimeOffset measuredAt) =>
        new()
        {
            Outcome = failed ? PostgresReadOutcome.Failed : PostgresReadOutcome.Unavailable,
            Reason = failed ? ReadFailedNote : NotReadNote,
            MeasuredAt = measuredAt,
        };

    /// <summary>The section a snapshot of an unreached database says in place of reading anything.</summary>
    /// <param name="reason">The sentence.</param>
    /// <param name="measuredAt">The moment.</param>
    public static PostgresIndexesSection Unreached(string reason, DateTimeOffset measuredAt) =>
        new() { Outcome = PostgresReadOutcome.Failed, Reason = reason, MeasuredAt = measuredAt };

    /// <summary>
    /// The section of a regular sweep: built from the index read, the judged set and the table read's statistics reset that the
    /// sweep kept (<see cref="HealthSweep.Shared" />), or <see cref="Absent" /> when it kept no index read. Never a statement.
    /// </summary>
    /// <param name="sweep">The regular sweep, as the Health page and the diagnostics API share it.</param>
    /// <param name="mayName">Whether a table may be named to this reader, or <see langword="null" /> for every one.</param>
    /// <param name="redact">Masks a definition's or a column's text for this reader, or <see langword="null" /> for none.</param>
    /// <param name="isDocumentTypeVisible">The host's document-type filter, or <see langword="null" />.</param>
    /// <param name="coverageOf">
    /// Which sentence of the judged set this reader is told it leaves out, or <see langword="null" /> for the whole one
    /// (<see cref="IStudioTableSet.Coverage" />): a visitor the database browser keeps out is told the own schemas' count alone.
    /// </param>
    public static IndexInventoryResult FromSweep(
        HealthSweep sweep,
        Func<StudioTable, bool>? mayName = null,
        Func<string, string>? redact = null,
        Func<Type, bool>? isDocumentTypeVisible = null,
        Func<IStudioTableSet, string?>? coverageOf = null)
    {
        ArgumentNullException.ThrowIfNull(sweep);

        // A database the sweep could not reach has no index read to show, and says so in the studio's one sentence for it.
        if (!PostgresDiagnosticsService.Reached(sweep, out string? unreachable))
        {
            return new IndexInventoryResult(Unreached(unreachable ?? PostgresDiagnosticsService.NotReachedSection, sweep.MeasuredAt), 0);
        }

        if (sweep.TryShared<HealthIndexRead>(HealthTables.IndexesKey, out HealthIndexRead? read) && sweep.TryShared<IStudioTableSet>(HealthTables.SetKey, out IStudioTableSet? set))
        {
            DateTimeOffset? since = sweep.TryShared<IReadOnlyList<TableFacts>>(HealthTables.TablesKey, out IReadOnlyList<TableFacts>? tables)
                ? DatabaseStatistics.Of(tables).StatsReset
                : null;

            return Build(read, set, sweep.MeasuredAt, since, mayName, redact, isDocumentTypeVisible, coverageOf);
        }

        // The checks that judge a table by its indexes say whether the read failed or simply was not made (no table source).
        HealthCheckResult[] judged =
        [
            .. sweep.Results.Where(static x => IndexCheckCodes.Contains(x.Check.Code, StringComparer.Ordinal) && x.Outcome != HealthCheckOutcome.NotApplicable),
        ];

        return new IndexInventoryResult(Absent(judged.Length > 0 && judged.All(static x => x.Outcome == HealthCheckOutcome.Failed), sweep.MeasuredAt), 0);
    }

    /// <summary>The section for <paramref name="read" />.</summary>
    /// <param name="read">The sweep's index read.</param>
    /// <param name="set">The judged tables and what they leave out.</param>
    /// <param name="measuredAt">When the sweep read.</param>
    /// <param name="statisticsSince">When the scan counts began, or <see langword="null" /> when that is not known.</param>
    /// <param name="mayName">Whether a table may be named to this reader, or <see langword="null" /> for every one.</param>
    /// <param name="redact">Masks a definition's or a column's text for this reader, or <see langword="null" /> for none.</param>
    /// <param name="isDocumentTypeVisible">The host's document-type filter, or <see langword="null" />: a table of a hidden type is left out.</param>
    /// <param name="coverageOf">
    /// Which sentence of the judged set this reader is told it leaves out, or <see langword="null" /> for the whole one
    /// (<see cref="IStudioTableSet.Coverage" />).
    /// </param>
    public static IndexInventoryResult Build(
        HealthIndexRead read,
        IStudioTableSet set,
        DateTimeOffset measuredAt,
        DateTimeOffset? statisticsSince,
        Func<StudioTable, bool>? mayName = null,
        Func<string, string>? redact = null,
        Func<Type, bool>? isDocumentTypeVisible = null,
        Func<IStudioTableSet, string?>? coverageOf = null)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(set);

        string? coverage = coverageOf is null ? set.Coverage : coverageOf(set);

        Dictionary<string, StudioTable> byKey = new(StringComparer.Ordinal);

        foreach (StudioTable table in set.Tables)
        {
            byKey.TryAdd(table.Key, table);
        }

        // Each table is asked once: a screen may cost a gate read.
        Dictionary<string, bool> shown = new(StringComparer.Ordinal);
        int withheld = 0;

        bool Shown(StudioTable table)
        {
            if (shown.TryGetValue(table.Key, out bool known))
            {
                return known;
            }

            bool hidden = isDocumentTypeVisible is not null && table.DocumentTypes.Any(type => !isDocumentTypeVisible(type));
            bool named = !hidden && (mayName is null || mayName(table));

            // A hidden type's table is absent, as from every list; one a screen keeps out is counted.
            if (!hidden && !named)
            {
                withheld++;
            }

            shown[table.Key] = named;
            return named;
        }

        List<PostgresIndex> listed = [];
        HashSet<string> lockedShown = new(StringComparer.Ordinal);

        foreach (IndexFacts facts in read.Indexes.Concat(read.LockedIndexes))
        {
            if (!Shown(facts.Table))
            {
                continue;
            }

            bool deparsed = !facts.Row.TableLocked && !read.IsLocked(facts.Table.Key);
            listed.Add(Map(facts, deparsed, redact));
        }

        foreach (string key in read.LockedTables)
        {
            if (byKey.TryGetValue(key, out StudioTable? table) && Shown(table))
            {
                lockedShown.Add(key);
            }
        }

        // The tables whose indexes weigh most come first, so the bound keeps what matters most: a table's weight is the estimated size of
        // all the indexes listed on it.
        Dictionary<(string Schema, string Table), long> weight = [];

        foreach (PostgresIndex index in listed)
        {
            (string, string) table = (index.Schema, index.Table);
            weight[table] = weight.GetValueOrDefault(table) + index.Bytes;
        }

        PostgresIndex[] ordered =
        [
            .. listed
                .OrderByDescending(x => weight[(x.Schema, x.Table)])
                .ThenBy(static x => x.Schema, StringComparer.Ordinal)
                .ThenBy(static x => x.Table, StringComparer.Ordinal)
                .ThenByDescending(static x => x.Bytes)
                .ThenBy(static x => x.Name, StringComparer.Ordinal),
        ];

        List<string> sentences = [];

        if (lockedShown.Count > 0)
        {
            sentences.Add(UndeparsedNote);
        }

        if (ordered.Length > MaxIndexes)
        {
            sentences.Add(CappedNote);
        }

        if (!string.IsNullOrWhiteSpace(coverage))
        {
            sentences.Add("Judged: " + coverage + ".");
        }

        return new IndexInventoryResult(
            new PostgresIndexesSection
            {
                Outcome = PostgresReadOutcome.Read,
                Reason = sentences.Count == 0 ? null : string.Join(" ", sentences),
                MeasuredAt = measuredAt,
                SizesAreEstimates = true,
                StatisticsSince = statisticsSince,
                Coverage = string.IsNullOrWhiteSpace(coverage) ? null : coverage,
                IndexesLeftOut = Math.Max(0, ordered.Length - MaxIndexes),
                UndeparsedTables = lockedShown.Count,
                Indexes = ordered.Length <= MaxIndexes ? ordered : ordered[..MaxIndexes],
            },
            withheld);
    }

    /// <summary>The public origin of an internal one: every member, one to one.</summary>
    /// <param name="origin">The origin.</param>
    public static PostgresIndexOrigin Origin(IndexOrigin origin) => origin switch
    {
        IndexOrigin.PrimaryKey => PostgresIndexOrigin.PrimaryKey,
        IndexOrigin.Structural => PostgresIndexOrigin.Structural,
        IndexOrigin.Declared => PostgresIndexOrigin.Declared,
        IndexOrigin.EventStore => PostgresIndexOrigin.EventStore,
        IndexOrigin.Managed => PostgresIndexOrigin.Managed,
        IndexOrigin.Ignored => PostgresIndexOrigin.Ignored,
        IndexOrigin.Undeclared => PostgresIndexOrigin.Undeclared,
        IndexOrigin.Host => PostgresIndexOrigin.Host,
        IndexOrigin.StoreManaged => PostgresIndexOrigin.StoreManaged,
        _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, "An index origin with no public value."),
    };

    private static PostgresIndex Map(IndexFacts facts, bool deparsed, Func<string, string>? redact)
    {
        HealthIndexRow row = facts.Row;
        string Mask(string text) => redact is null ? text : redact(text);

        // pg_get_indexdef(oid, k, true) lists the key columns first and then the INCLUDE ones; indnkeyatts says where one ends.
        int keys = row.KeyColumnCount > 0 ? Math.Min(row.KeyColumnCount, row.Columns.Count) : row.Columns.Count;

        return new PostgresIndex
        {
            Schema = facts.Table.Schema,
            Table = facts.Table.Table,
            Name = row.Name,
            AccessMethod = row.AccessMethod,
            Definition = deparsed ? Mask(row.Definition) : null,
            KeyColumns = deparsed ? row.Columns.Take(keys).Select(Mask).ToArray() : Array.Empty<string>(),
            IncludeColumns = deparsed ? row.Columns.Skip(keys).Select(Mask).ToArray() : Array.Empty<string>(),
            IsUnique = row.IsUnique,
            IsPrimaryKey = row.IsPrimaryKey,
            IsPartial = row.IsPartial,
            IsValid = row.IsValid,
            BuildPhase = row.BuildPhase,
            Bytes = row.Bytes,
            Scans = row.Scans,
            LastScan = row.LastScan,
            Origin = Origin(facts.Origin),
        };
    }
}
