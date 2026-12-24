using Microsoft.Data.Sqlite;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Services.Database;

/// <summary>A catalog read the library cannot answer: it is older than the browser's floor.</summary>
/// <param name="message">The sentence a page says.</param>
internal sealed class SqliteCatalogUnsupportedException(string message) : StudioSentenceException(message);

/// <summary>
/// Reads the database browser's catalog from SQLite (<see cref="IDatabaseCatalogSource" />): the tables, views and triggers of <c>main</c>, their columns, indexes and foreign keys,
/// each call one run of the statement runner on the guarded connection (D52), inside <c>QueryTimeout</c>, with nothing left open when it returns.
/// </summary>
/// <remarks>
/// <para>
/// <b>What SQLite has and what it shows.</b> One schema, <c>main</c>. Tables of every kind (ordinary, <c>WITHOUT ROWID</c>, <c>STRICT</c>, virtual, and a virtual table's shadow
/// tables) and views, and triggers; an index lives inside its table's detail. No functions, sequences, types, partitions, materialized views or foreign tables: those lists are
/// empty. <c>sqlite_*</c> tables and shadow tables are listed, flagged (<see cref="RelationStorage" />) and readable under <c>BrowseDatabase</c> (MAP-P204 §7, decisions 2 and 3).
/// </para>
/// <para>
/// <b>Every field only another engine's catalog has stays neutral:</b> no row security, <c>Populated</c> true, no comment, no partitions, no foreign server, no descendants, no object id, no
/// sizes (the Storage page measures those when a visitor asks: reading <c>dbstat</c> reads every page). The row estimate is <c>sqlite_stat1</c>'s, and unknown (never zero) until
/// <c>ANALYZE</c> has run. <b>The library's floor is 3.37</b> (<see cref="SqliteCatalogQueries.Floor" />): below it every read says so.
/// </para>
/// </remarks>
internal sealed class SqliteCatalogSource : IDatabaseCatalogSource
{
    /// <summary>The only schema a SQLite database shows.</summary>
    internal const string Main = "main";

    private readonly IDatabaseSettings settings;
    private readonly TimeProvider timeProvider;
    private readonly Func<string, string>? libraryVersion;

    /// <summary>Creates the source over the module's settings (the query timeout).</summary>
    /// <param name="settings">The module's settings.</param>
    public SqliteCatalogSource(IDatabaseSettings settings)
        : this(settings, null, null)
    {
    }

    /// <summary>Creates the source with a clock, and with what the library says its version is, for a test of the floor.</summary>
    /// <param name="settings">The module's settings.</param>
    /// <param name="timeProvider">The clock of the runner's budget; the system's when <see langword="null" />.</param>
    /// <param name="libraryVersion">Answers a version in place of the library's, given the library's own; <see langword="null" /> to say the library's.</param>
    internal SqliteCatalogSource(IDatabaseSettings settings, TimeProvider? timeProvider, Func<string, string>? libraryVersion)
    {
        ArgumentNullException.ThrowIfNull(settings);

        this.settings = settings;
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.libraryVersion = libraryVersion;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CatalogSchema>> ReadSchemasAsync(IStudioDatabase database, CancellationToken cancellationToken) =>
        RunAsync<IReadOnlyList<CatalogSchema>>(database, static _ => [new CatalogSchema(Main, HasUsage: true, OwnedByExtension: false)], cancellationToken);

    /// <inheritdoc />
    public Task<CatalogSnapshot> ReadAsync(
        IStudioDatabase database,
        IReadOnlyList<string> schemas,
        CatalogParts parts,
        string nameFilter,
        int cap,
        CancellationToken cancellationToken) =>
        RunAsync(
            database,
            connection =>
            {
                if (!HasMain(schemas))
                {
                    return CatalogSnapshot.Empty;
                }

                CatalogList<CatalogRelation> relations = CatalogList<CatalogRelation>.Empty;
                CatalogList<CatalogTrigger> triggers = CatalogList<CatalogTrigger>.Empty;
                CatalogList<CatalogForeignKey> foreignKeys = CatalogList<CatalogForeignKey>.Empty;

                if (parts.HasFlag(CatalogParts.Relations))
                {
                    relations = CatalogList.Capped(Relations(connection, nameFilter, string.Empty, cap + 1), cap);
                }

                if (parts.HasFlag(CatalogParts.Triggers))
                {
                    triggers = CatalogList.Capped(Triggers(connection, nameFilter, string.Empty, cap + 1), cap);
                }

                // Foreign keys are what a list's rows are annotated with, whatever the list was filtered by, so they are not name-filtered.
                if (parts.HasFlag(CatalogParts.ForeignKeys))
                {
                    foreignKeys = CatalogList.Capped(ForeignKeys(connection), cap);
                }

                return CatalogSnapshot.Empty with { Relations = relations, Triggers = triggers, ForeignKeys = foreignKeys };
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<CatalogObjectCount>> ReadCountsAsync(
        IStudioDatabase database,
        IReadOnlyList<string> schemas,
        IReadOnlyList<string> hiddenTables,
        CancellationToken cancellationToken) =>
        RunAsync<IReadOnlyList<CatalogObjectCount>>(
            database,
            connection => HasMain(schemas)
                ? [.. SqliteCatalogQueries.ReadCounts(connection).Select(static x => new CatalogObjectCount(x.Kind, Main, x.Count))]
                : [],
            cancellationToken);

    /// <inheritdoc />
    public Task<CatalogRelationDetail?> ReadRelationAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
        RunAsync(
            database,
            connection => string.Equals(schema, Main, StringComparison.OrdinalIgnoreCase) ? Detail(connection, name) : null,
            cancellationToken);

    /// <inheritdoc />
    public Task<CatalogSequence?> ReadSequenceAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
        RunAsync<CatalogSequence?>(database, static _ => null, cancellationToken);

    /// <inheritdoc />
    public Task<CatalogSequenceValue?> ReadSequenceValueAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
        RunAsync<CatalogSequenceValue?>(database, static _ => null, cancellationToken);

    /// <inheritdoc />
    public Task<CatalogDefinition?> ReadViewDefinitionAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
        RunAsync(
            database,
            connection => SqliteCatalogQueries.ReadSchemaSql(connection, "view", name) is { } sql ? new CatalogDefinition(sql) : null,
            cancellationToken);

    /// <inheritdoc />
    public Task<CatalogDefinition?> ReadTableDefinitionAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
        RunAsync(
            database,
            connection => string.Equals(schema, Main, StringComparison.OrdinalIgnoreCase) && SqliteCatalogQueries.ReadSchemaSql(connection, "table", name) is { } sql ? new CatalogDefinition(sql) : null,
            cancellationToken);

    /// <inheritdoc />
    public Task<CatalogDefinition?> ReadRoutineDefinitionAsync(
        IStudioDatabase database,
        string schema,
        string name,
        string identityArguments,
        CancellationToken cancellationToken) =>
        RunAsync<CatalogDefinition?>(database, static _ => null, cancellationToken);

    /// <inheritdoc />
    public Task<CatalogDefinition?> ReadTriggerDefinitionAsync(
        IStudioDatabase database,
        string schema,
        string table,
        string name,
        CancellationToken cancellationToken) =>
        RunAsync(
            database,
            connection => SqliteCatalogQueries.ReadTriggerSql(connection, table, name) is { } sql ? new CatalogDefinition(sql) : null,
            cancellationToken);

    /// <inheritdoc />
    public Task<PhysicalForeignKeyRead> ReadForeignKeysAsync(
        IStudioDatabase database,
        IReadOnlyList<string> schemas,
        int cap,
        CancellationToken cancellationToken) =>
        RunAsync(
            database,
            connection =>
            {
                if (!HasMain(schemas))
                {
                    return PhysicalForeignKeyRead.Empty;
                }

                IReadOnlyList<SqliteForeignKeyRow> rows = SqliteCatalogQueries.ReadForeignKeys(connection);
                Dictionary<string, string> tables = TableNames(connection);
                Dictionary<string, IReadOnlyList<string>> primaryKeys = new(StringComparer.OrdinalIgnoreCase);

                List<PhysicalForeignKey> keys = [];

                foreach (ForeignKeyShape key in Group(connection, rows, tables))
                {
                    keys.Add(new PhysicalForeignKey(
                        Main,
                        key.Table,
                        key.Columns,
                        Main,
                        key.LinkedTable,
                        key.LinkedColumns,
                        key.Name,
                        key.OnDelete,
                        key.OnUpdate,
                        Validated: true,
                        PrimaryKey: PrimaryKeyOf(connection, key.Table, primaryKeys),
                        LinkedPrimaryKey: PrimaryKeyOf(connection, key.LinkedTable, primaryKeys),
                        Period: false));
                }

                return keys.Count > cap ? new PhysicalForeignKeyRead(keys.Take(cap).ToList(), true) : new PhysicalForeignKeyRead(keys, false);
            },
            cancellationToken);

    // ---------------------------------------------------------------------------------------------------------------

    private Task<T> RunAsync<T>(IStudioDatabase database, Func<SqliteConnection, T> read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);

        SqliteStatementRunner runner = new(settings.QueryTimeout, timeProvider);

        return runner.RunAsync(
            database,
            connection =>
            {
                CheckFloor(connection);
                return read(connection);
            },
            cancellationToken);
    }

    private void CheckFloor(SqliteConnection connection)
    {
        string version = SqliteCatalogQueries.ReadVersion(connection);

        if (libraryVersion is not null)
        {
            version = libraryVersion(version);
        }

        if (SqliteLibrary.TryParseVersion(version, out Version? parsed) && parsed < SqliteCatalogQueries.Floor)
        {
            throw new SqliteCatalogUnsupportedException(SqliteWords.CatalogLibraryTooOld(version, SqliteCatalogQueries.Floor.ToString(3)));
        }
    }

    private static bool HasMain(IReadOnlyList<string> schemas) => schemas.Any(static x => string.Equals(x, Main, StringComparison.OrdinalIgnoreCase));

    // ---------------------------------------------------------------------------------------------------------------
    // Relations

    private static List<CatalogRelation> Relations(SqliteConnection connection, string nameFilter, string exact, int limit) =>
        [.. RelationRows(connection, nameFilter, exact, limit).Select(static x => x.Relation)];

    private static List<(SqliteTableRow Row, CatalogRelation Relation)> RelationRows(SqliteConnection connection, string nameFilter, string exact, int limit)
    {
        List<SqliteTableRow> rows = SqliteCatalogQueries.ReadTables(connection, nameFilter, exact, limit);

        if (rows.Count == 0)
        {
            return [];
        }

        HashSet<string> modules = rows.Any(static x => x.Type == "virtual") ? SqliteCatalogQueries.ReadModules(connection) : [];
        List<string> virtualTables = rows.Any(static x => x.Type == "shadow") ? SqliteCatalogQueries.ReadVirtualTables(connection) : [];

        return [.. rows.Select(row => (row, Relation(row, modules, virtualTables)))];
    }

    internal static CatalogRelation Relation(SqliteTableRow row, IReadOnlySet<string> modules, IReadOnlyList<string> virtualTables)
    {
        bool isView = row.Type == "view";
        bool isVirtual = row.Type == "virtual";
        string? module = isVirtual ? SqliteDdl.VirtualModule(row.Sql) : null;

        // A virtual table whose module this library lacks cannot be opened by any statement: it is listed, never read.
        bool readable = !isVirtual || (module is not null && modules.Contains(module));

        // rowid names the row id only where nothing shadows it: a column of that name hides it, and then no walk by rowid is honest.
        bool hasRowId = !isView && !isVirtual && !row.WithoutRowId && !row.RowIdShadowed;

        return new CatalogRelation(
            Oid: null,
            Schema: Main,
            Name: row.Name,
            Kind: isView ? DatabaseObjectKind.View : DatabaseObjectKind.Table,
            EstimatedRows: isView || isVirtual ? null : row.StatRows,
            SizeBytes: null,
            RowSecurity: false,
            Populated: true,
            Unlogged: false,
            Readable: readable,
            PartitionCount: 0,
            ForeignServer: null,
            Comment: null,
            HasPrimaryKey: row.HasPrimaryKey,
            ForeignDescendant: false,
            DescendantSchemas: null,
            Storage: new RelationStorage(
                hasRowId,
                row.Strict,
                module,
                row.Type == "shadow" ? ShadowOf(row.Name, virtualTables) : null,
                row.Name.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase),
                !isView && !isVirtual && row.WithoutRowId));
    }

    /// <summary>The virtual table a shadow table belongs to: SQLite names them <c>&lt;virtual&gt;_&lt;part&gt;</c>, so the longest virtual table whose name leads this one's.</summary>
    internal static string? ShadowOf(string name, IReadOnlyList<string> virtualTables) =>
        virtualTables
            .Where(table => name.Length > table.Length + 1 && name.StartsWith(table + "_", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(static table => table.Length)
            .FirstOrDefault();

    // ---------------------------------------------------------------------------------------------------------------
    // Triggers

    private static List<CatalogTrigger> Triggers(SqliteConnection connection, string nameFilter, string table, int limit) =>
        Triggers(connection, nameFilter, table, limit, string.Empty);

    private static List<CatalogTrigger> Triggers(SqliteConnection connection, string nameFilter, string table, int limit, string exact) =>
        [.. SqliteCatalogQueries.ReadTriggers(connection, nameFilter, table, exact, limit).Select(Trigger)];

    /// <summary>What a trigger's timing and event are said to be when its text could not be read as a trigger's.</summary>
    internal const string UnknownTrigger = "unknown";

    internal static CatalogTrigger Trigger(SqliteTriggerRow row)
    {
        SqliteTriggerHeader? header = SqliteDdl.TriggerHeader(row.Sql);

        // SQLite triggers fire per row only (it has no FOR EACH STATEMENT), are never disabled and call no function: the function's name is empty. A header this reader could not
        // read is said to be unknown, never guessed.
        return new CatalogTrigger(
            Main,
            row.Table,
            row.Name,
            header?.Timing ?? UnknownTrigger,
            header?.Events ?? [UnknownTrigger],
            ForEachRow: true,
            DatabaseTriggerState.Enabled,
            FunctionSchema: string.Empty,
            FunctionName: string.Empty,
            IsConstraintTrigger: false);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Foreign keys

    /// <summary>One foreign key: its columns gathered from the pragma's rows, its far end resolved to the table's own spelling.</summary>
    private sealed record ForeignKeyShape(
        string Table,
        string Name,
        IReadOnlyList<string> Columns,
        string LinkedTable,
        IReadOnlyList<string> LinkedColumns,
        string OnDelete,
        string OnUpdate);

    private static Dictionary<string, string> TableNames(SqliteConnection connection) =>
        SqliteCatalogQueries.ReadTables(connection, string.Empty, string.Empty, int.MaxValue)
            .ToDictionary(static x => x.Name, static x => x.Name, StringComparer.OrdinalIgnoreCase);

    private static List<ForeignKeyShape> Group(SqliteConnection connection, IReadOnlyList<SqliteForeignKeyRow> rows, Dictionary<string, string> tables)
    {
        List<ForeignKeyShape> keys = [];
        Dictionary<string, IReadOnlyList<string>> primaryKeys = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, IReadOnlyList<string>> spellings = new(StringComparer.OrdinalIgnoreCase);

        foreach (IGrouping<(string Table, int Id), SqliteForeignKeyRow> group in rows.GroupBy(static x => (x.Table, x.Id)))
        {
            List<SqliteForeignKeyRow> columns = [.. group.OrderBy(static x => x.Seq)];
            string parent = tables.TryGetValue(columns[0].Parent, out string? spelled) ? spelled : columns[0].Parent;

            // A key written with no referenced columns points at the parent's primary key; one that names them is spelled as the parent spells them (SQLite compares names ignoring
            // case, and the browser compares them exactly).
            IReadOnlyList<string> linked = columns.All(static x => x.To is not null)
                ? [.. columns.Select(x => SpelledAs(connection, parent, x.To!, spellings))]
                : PrimaryKeyOf(connection, parent, primaryKeys);

            // SQLite takes a key whose far end is no key of the parent - a parent with no declared key, a key of another width - and with foreign keys off (its default) loads data into
            // it. Such a key's far end is unresolvable: it says so by naming no columns, and no check is made of it.
            if (linked.Count != columns.Count)
            {
                linked = [];
            }

            keys.Add(new ForeignKeyShape(
                group.Key.Table,
                "fk_" + group.Key.Table + "_" + group.Key.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                [.. columns.Select(static x => x.From ?? string.Empty)],
                parent,
                linked,
                Action(columns[0].OnDelete),
                Action(columns[0].OnUpdate)));
        }

        return keys;
    }

    /// <summary>A column of <paramref name="table" /> as the table spells it, or as it was written when the table has none of that name.</summary>
    private static string SpelledAs(SqliteConnection connection, string table, string column, Dictionary<string, IReadOnlyList<string>> cache)
    {
        if (!cache.TryGetValue(table, out IReadOnlyList<string>? names))
        {
            names = [.. SqliteCatalogQueries.ReadColumns(connection, table).Where(static x => x.Hidden != 1).Select(static x => x.Name)];
            cache[table] = names;
        }

        return names.FirstOrDefault(x => string.Equals(x, column, StringComparison.OrdinalIgnoreCase)) ?? column;
    }

    private static IReadOnlyList<string> PrimaryKeyOf(SqliteConnection connection, string table, Dictionary<string, IReadOnlyList<string>> cache)
    {
        if (!cache.TryGetValue(table, out IReadOnlyList<string>? key))
        {
            key = SqliteCatalogQueries.ReadPrimaryKey(connection, table);
            cache[table] = key;
        }

        return key;
    }

    /// <summary>SQLite's action word as the browser says it: <c>NO ACTION</c> becomes <c>no action</c>.</summary>
    internal static string Action(string action) =>
        action.ToUpperInvariant() switch
        {
            "CASCADE" => "cascade",
            "RESTRICT" => "restrict",
            "SET NULL" => "set null",
            "SET DEFAULT" => "set default",
            _ => "no action",
        };

    /// <summary>The foreign keys of the database, or - with <paramref name="touching" /> - only the ones with an end at that table, for which alone coverage is then judged.</summary>
    internal static List<CatalogForeignKey> ForeignKeys(SqliteConnection connection, string? touching = null)
    {
        Dictionary<string, string> tables = TableNames(connection);

        IReadOnlyList<SqliteForeignKeyRow> rows = touching is null
            ? SqliteCatalogQueries.ReadForeignKeys(connection)
            : [.. SqliteCatalogQueries.ReadForeignKeys(connection).Where(x => Same(x.Table, touching) || Same(x.Parent, touching))];

        List<ForeignKeyShape> keys = Group(connection, rows, tables);
        Dictionary<string, ChildIndexes> covering = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, ParentFacts> parents = new(StringComparer.OrdinalIgnoreCase);

        return
        [
            .. keys.Select(key => new CatalogForeignKey(
                Main,
                key.Table,
                key.Columns,
                Main,
                key.LinkedTable,
                key.LinkedColumns,
                key.Name,
                Validated: true,
                key.OnDelete,
                key.OnUpdate)
            {
                Covered = ForeignKeyNameCoverage.IsServed(
                    key.Columns,
                    CoveringIndexes(connection, key.Table, covering, key.Columns, ReferencedCollations(connection, key.Table, key.Columns, key.LinkedTable, key.LinkedColumns, parents))),
            }),
        ];
    }

    /// <summary>
    /// Beside each column of <paramref name="key" />, the collation an index column must carry to serve the lookup: the referenced column's
    /// (<see cref="ReferencedCollations" />) where it is known and is not the pointing column's own; <see langword="null" /> where the column's own serves.
    /// </summary>
    /// <param name="connection">The runner's connection.</param>
    /// <param name="key">The foreign key.</param>
    internal static IReadOnlyList<string?> LookupCollations(SqliteConnection connection, CatalogForeignKey key)
    {
        IReadOnlyList<string>? referenced = ReferencedCollations(
            connection, key.Table, key.Columns, key.LinkedTable, key.LinkedColumns, new Dictionary<string, ParentFacts>(StringComparer.OrdinalIgnoreCase));

        if (referenced is null || referenced.Count != key.Columns.Count)
        {
            return [.. key.Columns.Select(static _ => (string?) null)];
        }

        Dictionary<string, string> own = SqliteCatalogQueries.ReadColumnCollations(connection, key.Table, key.Columns);

        return [.. key.Columns.Select((column, i) => own.TryGetValue(column, out string? declared) && Same(declared, referenced[i]) ? null : referenced[i])];
    }

    /// <summary>One table's raw indexes, and the column that is its row id, kept per table so each key masks them for itself.</summary>
    private sealed record ChildIndexes(IReadOnlyList<SqliteIndexRow> Rows, string? RowIdAlias);

    /// <summary>What one parent table gives every key into it, read once per parent: whether it has a row id, the column that is the row id, and - when a key needs them - its indexes.</summary>
    private sealed class ParentFacts(string? rowIdAlias)
    {
        public string? RowIdAlias { get; } = rowIdAlias;

        public IReadOnlyList<SqliteIndexRow>? Indexes { get; set; }
    }

    /// <summary>
    /// The collation SQLite compares each referenced column in for a key's child lookup: the <c>coll</c> of the column in the parent's unique, non-partial index whose key columns
    /// are exactly the key's referenced columns (a set, ASCII case ignored). Several such indexes that agree on every column's collation give it; indexes that disagree and none found
    /// give <see langword="null" />, and the key is judged without a collation test (#179). A key into the parent's row-id alias has no index to read: the lookup compares in the pointing
    /// column's own declared collation, which that column gives (<see langword="null" /> when it is unknown).
    /// </summary>
    private static IReadOnlyList<string>? ReferencedCollations(
        SqliteConnection connection,
        string childTable,
        IReadOnlyList<string> childColumns,
        string parent,
        IReadOnlyList<string> linkedColumns,
        Dictionary<string, ParentFacts> cache)
    {
        if (linkedColumns.Count == 0)
        {
            return null;
        }

        if (!cache.TryGetValue(parent, out ParentFacts? facts))
        {
            bool parentWithoutRowId = SqliteCatalogQueries.ReadTables(connection, string.Empty, parent, 1).FirstOrDefault()?.WithoutRowId ?? false;

            facts = new ParentFacts(!parentWithoutRowId ? RowIdAlias(SqliteCatalogQueries.ReadColumns(connection, parent)) : null);
            cache[parent] = facts;
        }

        if (linkedColumns.Count == 1 && facts.RowIdAlias is { } rowId && Same(rowId, linkedColumns[0]))
        {
            return childColumns.Count == 1 && SqliteCatalogQueries.ReadColumnCollation(connection, childTable, childColumns[0]) is { } own ? [own] : null;
        }

        IReadOnlyList<SqliteIndexRow> indexes = facts.Indexes ??= SqliteCatalogQueries.ReadIndexes(connection, parent, withText: false);

        IReadOnlyList<string>? agreed = null;

        foreach (SqliteIndexRow index in indexes)
        {
            if (!index.Unique || index.Partial || index.KeyColumns.Count != linkedColumns.Count || index.KeyCollations.Count != index.KeyColumns.Count
                || index.KeyColumns.Any(static x => x is null)
                || !linkedColumns.All(x => index.KeyColumns.Any(y => Same(y!, x))))
            {
                continue;
            }

            string[] collations = [.. linkedColumns.Select(x => index.KeyCollations[IndexOfColumn(index.KeyColumns, x)])];

            if (agreed is null)
            {
                agreed = collations;
            }
            else if (!agreed.SequenceEqual(collations, StringComparer.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return agreed;
    }

    private static int IndexOfColumn(IReadOnlyList<string?> keyColumns, string column)
    {
        for (int i = 0; i < keyColumns.Count; i++)
        {
            if (keyColumns[i] is { } name && Same(name, column))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The indexes that can serve a lookup on one table, and the row id's own: an <c>INTEGER PRIMARY KEY</c> is an index SQLite never lists.</summary>
    /// <param name="connection">The runner's connection.</param>
    /// <param name="table">The pointing table.</param>
    /// <param name="cache">The raw indexes per table.</param>
    /// <param name="keyColumns">The key's columns.</param>
    /// <param name="referencedCollations">
    /// The collation of each referenced column (<see cref="ReferencedCollations" />), aligned with <paramref name="keyColumns" />; <see langword="null" /> when it is not known.
    /// An index column naming one of the key's columns in another collation is masked: SQLite's lookup compares in the referenced key's collation and seeks no other. The row id's
    /// own index is never masked.
    /// </param>
    private static List<CoveringIndexColumns> CoveringIndexes(
        SqliteConnection connection,
        string table,
        Dictionary<string, ChildIndexes> cache,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string>? referencedCollations)
    {
        if (!cache.TryGetValue(table, out ChildIndexes? known))
        {
            bool withoutRowId = SqliteCatalogQueries.ReadTables(connection, string.Empty, table, 1).FirstOrDefault()?.WithoutRowId ?? false;
            string? alias = !withoutRowId ? RowIdAlias(SqliteCatalogQueries.ReadColumns(connection, table)) : null;

            known = new ChildIndexes(SqliteCatalogQueries.ReadIndexes(connection, table, withText: false), alias);
            cache[table] = known;
        }

        List<CoveringIndexColumns> indexes = [.. known.Rows.Select(x => new CoveringIndexColumns(Masked(x, keyColumns, referencedCollations), IsValid: true, x.Partial, x.NotNullColumns))];

        if (known.RowIdAlias is { } alias2)
        {
            indexes.Add(new CoveringIndexColumns([alias2], IsValid: true, IsPartial: false));
        }

        return indexes;
    }

    /// <summary>The index's key columns, with each one that names a column of the key in another collation than the referenced key's set to <see langword="null" />, an expression.</summary>
    private static IReadOnlyList<string?> Masked(SqliteIndexRow index, IReadOnlyList<string> keyColumns, IReadOnlyList<string>? referencedCollations)
    {
        if (referencedCollations is null || referencedCollations.Count != keyColumns.Count || index.KeyCollations.Count != index.KeyColumns.Count)
        {
            return index.KeyColumns;
        }

        string?[] columns = [.. index.KeyColumns];

        for (int j = 0; j < columns.Length; j++)
        {
            int i = columns[j] is { } name ? IndexOfKey(keyColumns, name) : -1;

            if (i >= 0 && !string.Equals(index.KeyCollations[j], referencedCollations[i], StringComparison.OrdinalIgnoreCase))
            {
                columns[j] = null;
            }
        }

        return columns;
    }

    private static int IndexOfKey(IReadOnlyList<string> keyColumns, string name)
    {
        for (int i = 0; i < keyColumns.Count; i++)
        {
            if (Same(keyColumns[i], name))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The column that is the table's row id, or <see langword="null" />: a lone <c>INTEGER PRIMARY KEY</c> in a table that has a row id.</summary>
    private static string? RowIdAlias(IReadOnlyList<SqliteColumnRow> columns)
    {
        List<SqliteColumnRow> primary = [.. columns.Where(static x => x.PrimaryKeyPosition > 0)];

        return primary.Count == 1 && string.Equals(primary[0].Type, "INTEGER", StringComparison.OrdinalIgnoreCase) ? primary[0].Name : null;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // One relation

    private static CatalogRelationDetail? Detail(SqliteConnection connection, string name)
    {
        List<(SqliteTableRow Row, CatalogRelation Relation)> found = RelationRows(connection, string.Empty, name, 1);

        if (found.Count == 0 || !string.Equals(found[0].Relation.Name, name, StringComparison.Ordinal))
        {
            return null;
        }

        CatalogRelation relation = found[0].Relation;
        bool withoutRowId = found[0].Row.WithoutRowId;

        // A virtual table whose module is missing answers every question about its columns with an error: it is shown as it is listed.
        if (!relation.Readable)
        {
            return new CatalogRelationDetail(
                relation,
                [],
                [],
                [],
                [],
                CatalogList<CatalogForeignKey>.Empty,
                CatalogList<CatalogViewDependency>.Empty);
        }

        List<SqliteColumnRow> columnRows = SqliteCatalogQueries.ReadColumns(connection, name);
        string? tableSql = relation.Kind == DatabaseObjectKind.View ? null : SqliteCatalogQueries.ReadSchemaSql(connection, "table", name);
        bool autoincrement = SqliteDdl.IsAutoincrement(tableSql);
        string? alias = relation.Kind == DatabaseObjectKind.View || withoutRowId ? null : RowIdAlias(columnRows);

        // A declared type decides only an affinity, and only in an ordinary table: a view's columns have the expression's, a STRICT table's types are enforced, a virtual table's belong to its module.
        bool affinityNote = relation.Kind == DatabaseObjectKind.Table && relation.Storage is { Strict: false, VirtualModule: null };

        List<CatalogColumn> columns = [.. columnRows.Where(static x => x.Hidden != 1).Select(x => Column(x, withoutRowId, alias, autoincrement, affinityNote))];
        List<SqliteIndexRow> indexRows = relation.Kind == DatabaseObjectKind.View ? [] : SqliteCatalogQueries.ReadIndexes(connection, name, withText: true);

        // Each key column's declared collation, read once per column: a comparison or a sort on the column uses it, so an index in another one serves neither.
        Dictionary<string, string> columnCollations = SqliteCatalogQueries.ReadColumnCollations(
            connection,
            name,
            indexRows.SelectMany(static x => x.KeyColumns).OfType<string>());

        List<CatalogIndex> indexes = [.. indexRows.Select(x => Index(x, columnRows, columnCollations))];
        List<CatalogConstraint> constraints = [];
        List<string> primary = [.. columnRows.Where(static x => x.PrimaryKeyPosition > 0).OrderBy(static x => x.PrimaryKeyPosition).Select(static x => x.Name)];

        if (primary.Count > 0)
        {
            constraints.Add(new CatalogConstraint("pk_" + name, DatabaseConstraintKind.PrimaryKey, SqliteCatalogQueries.KeyDefinition("PRIMARY KEY", primary)));

            // The row id's own key is an index SQLite does not list: the browser's row key is read from the primary index, so it is written here. Its name is the studio's own, which nobody could find
            // in the database, so a page says what it is instead.
            if (alias is not null && !indexes.Any(static x => x.IsPrimary))
            {
                indexes.Insert(
                    0,
                    new CatalogIndex(
                        SqliteCatalogQueries.RowIdIndexName(name),
                        SqliteCatalogQueries.KeyDefinition("PRIMARY KEY", [alias]) + ", the table's row id",
                        IsPrimary: true,
                        IsUnique: true,
                        IsValid: true,
                        HasPredicate: false,
                        HasExpressions: false,
                        [alias])
                    {
                        ShownName = "the table's row id",
                    });
            }
        }

        foreach (SqliteIndexRow index in indexRows.Where(static x => x.Origin == "u"))
        {
            constraints.Add(new CatalogConstraint(index.Name, DatabaseConstraintKind.Unique, SqliteCatalogQueries.KeyDefinition("UNIQUE", index.KeyColumns)));
        }

        List<CatalogTrigger> triggers = Triggers(connection, string.Empty, name, int.MaxValue);
        List<CatalogForeignKey> keys = ForeignKeys(connection, touching: name);

        return new CatalogRelationDetail(
            relation,
            columns,
            constraints,
            indexes,
            triggers,
            new CatalogList<CatalogForeignKey>(keys.Take(DatabaseBrowserLimits.ListCap).ToList(), keys.Count > DatabaseBrowserLimits.ListCap),
            CatalogList<CatalogViewDependency>.Empty);
    }

    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    internal static CatalogColumn Column(SqliteColumnRow row, bool withoutRowId, string? rowIdAlias, bool autoincrement, bool affinityNote = false)
    {
        bool isAlias = rowIdAlias is not null && string.Equals(rowIdAlias, row.Name, StringComparison.Ordinal);

        // SQLite lets a primary key column hold NULL in a table with a row id, except the row id itself; a WITHOUT ROWID table's key is NOT NULL by definition.
        bool primaryOfWithoutRowId = row.PrimaryKeyPosition > 0 && withoutRowId;

        return new CatalogColumn(
            row.Name,
            row.Cid + 1,
            row.Type,
            row.NotNull || isAlias || primaryOfWithoutRowId,
            row.Default,
            isAlias && autoincrement ? DatabaseIdentityKind.ByDefault : DatabaseIdentityKind.None,
            row.Hidden switch
            {
                2 => CatalogGeneratedKind.Virtual,
                3 => CatalogGeneratedKind.Stored,
                _ => CatalogGeneratedKind.None,
            },
            Sortable: true,
            Comment: null)
        {
            TypeNote = affinityNote ? SqliteAffinity.Note(row.Type) : null,
        };
    }

    /// <summary>One index of a table as the browser's catalog model carries it.</summary>
    /// <param name="row">The index as the pragmas report it.</param>
    /// <param name="columnRows">The table's columns.</param>
    /// <param name="columnCollations">
    /// The declared collation of the table's columns that are known (<see cref="SqliteCatalogQueries.ReadColumnCollations" />), keyed ignoring ASCII case; a column it has no entry for is
    /// judged as indexed in its own collation. <see langword="null" /> for none.
    /// </param>
    internal static CatalogIndex Index(SqliteIndexRow row, IReadOnlyList<SqliteColumnRow> columnRows, IReadOnlyDictionary<string, string>? columnCollations = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(columnRows);

        string definition = row.Sql ?? SqliteCatalogQueries.KeyDefinition(row.Origin == "pk" ? "PRIMARY KEY" : "UNIQUE", row.KeyColumns);

        return new CatalogIndex(
            row.Name,
            definition,
            IsPrimary: row.Origin == "pk",
            IsUnique: row.Unique,
            IsValid: true,
            HasPredicate: row.Partial,
            HasExpressions: row.KeyColumns.Any(static x => x is null),
            row.KeyColumns,
            NotNullColumns: CatalogSpelling(row.NotNullColumns, columnRows),
            KeyInColumnCollation: InColumnCollation(row, columnCollations));
    }

    /// <summary>
    /// Per key column, whether the index holds it in the column's own collation: <see langword="true" /> for an expression, for a column whose declared collation is unknown and where the
    /// index's collations were not read, otherwise whether the two are the same name, ignoring ASCII case.
    /// </summary>
    private static bool[] InColumnCollation(SqliteIndexRow row, IReadOnlyDictionary<string, string>? columnCollations)
    {
        bool[] inOwn = new bool[row.KeyColumns.Count];

        for (int j = 0; j < inOwn.Length; j++)
        {
            inOwn[j] = row.KeyColumns[j] is not { } column
                || columnCollations is null
                || row.KeyCollations.Count != row.KeyColumns.Count
                || !columnCollations.TryGetValue(column, out string? declared)
                || string.Equals(row.KeyCollations[j], declared, StringComparison.OrdinalIgnoreCase);
        }

        return inOwn;
    }

    /// <summary>
    /// The columns a partial index's predicate tests, each as the table's own column list spells it (SQLite compares names ignoring ASCII case, so the predicate may write
    /// another case); <see langword="null" /> when there are none or any name has no column.
    /// </summary>
    private static List<string>? CatalogSpelling(IReadOnlyList<string>? tested, IReadOnlyList<SqliteColumnRow> columnRows)
    {
        if (tested is not { Count: > 0 })
        {
            return null;
        }

        List<string> spelled = [];

        foreach (string name in tested)
        {
            SqliteColumnRow? column = columnRows.FirstOrDefault(x => x.Hidden != 1 && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));

            if (column is null)
            {
                return null;
            }

            spelled.Add(column.Name);
        }

        return spelled;
    }
}
