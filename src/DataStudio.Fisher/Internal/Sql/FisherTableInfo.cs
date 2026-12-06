using Fisher;

using JasperFx.MultiTenancy;

using Weasel.Core;
using Weasel.Core.Migrations;

namespace DataStudio.Fisher.Internal.Sql;

/// <summary>One column Fisher declares for a table: its name and the type it is declared with.</summary>
/// <param name="Name">The column's name.</param>
/// <param name="Type">The declared type (<c>TEXT</c>, <c>INTEGER</c>, <c>BLOB</c>, ...).</param>
internal sealed record FisherDeclaredColumn(string Name, string Type);

/// <summary>One table Fisher declares for the store's options: what the store would create, which is not what a file has.</summary>
/// <param name="Name">The physical table name, schema prefix folded in.</param>
/// <param name="Columns">The declared columns, in declaration order.</param>
/// <param name="PrimaryKey">The names of the primary key's columns.</param>
internal sealed record FisherDeclaredTable(string Name, IReadOnlyList<FisherDeclaredColumn> Columns, IReadOnlyList<string> PrimaryKey);

/// <summary>
/// A table as the reads see it: the columns Fisher <em>declares</em> for it, intersected with the columns the file <em>has</em> (<c>pragma_table_xinfo</c>, which also lists a generated
/// column). A column the file lacks is never named, and a table the file lacks is "not created" - never a statement that fails with <c>no such table</c>.
/// </summary>
internal sealed class FisherTableInfo
{
    private readonly Dictionary<string, string> types;

    /// <summary>A table that is declared or absent.</summary>
    /// <param name="name">The physical table name.</param>
    /// <param name="declared">The declared columns, or <see langword="null" /> for a table the options do not declare.</param>
    /// <param name="primaryKey">The declared primary key.</param>
    /// <param name="actualColumns">The columns the file has, or <see langword="null" /> when it has no such table.</param>
    internal FisherTableInfo(string name, IReadOnlyList<FisherDeclaredColumn>? declared, IReadOnlyList<string> primaryKey, IReadOnlyList<string>? actualColumns)
    {
        Name = name;
        PrimaryKey = primaryKey;

        HashSet<string>? actual = actualColumns is null ? null : new HashSet<string>(actualColumns, StringComparer.OrdinalIgnoreCase);
        types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Declared order; a column the file has and the options do not declare is never named.
        List<string> columns = [];

        if (declared is not null && actual is not null)
        {
            foreach (FisherDeclaredColumn column in declared)
            {
                if (actual.Contains(column.Name) && types.TryAdd(column.Name, column.Type))
                {
                    columns.Add(column.Name);
                }
            }
        }

        Created = actual is not null;
        Columns = columns;
    }

    /// <summary>The physical table name.</summary>
    public string Name { get; }

    /// <summary>The table, quoted.</summary>
    public string Quoted => FisherSqlText.Quote(Name);

    /// <summary>Whether the file has the table. When it is <see langword="false" /> no statement is built over the table: the page says "not created".</summary>
    public bool Created { get; }

    /// <summary>The declared columns the file has, in declaration order.</summary>
    public IReadOnlyList<string> Columns { get; }

    /// <summary>The declared primary key's columns.</summary>
    public IReadOnlyList<string> PrimaryKey { get; }

    /// <summary>Whether the table is keyed by tenant: <c>tenant_id</c> is part of its primary key, which is what conjoined tenancy does to a stream, a document and a natural-key table.</summary>
    public bool IsTenantKeyed => PrimaryKey.Contains("tenant_id", StringComparer.OrdinalIgnoreCase) && Has("tenant_id");

    /// <summary>Whether the file's table has the column (and Fisher declares it).</summary>
    public bool Has(string column) => types.ContainsKey(column);

    /// <summary>Whether the file's table has every one of <paramref name="columns" />.</summary>
    public bool HasAll(params string[] columns) => Created && columns.All(Has);

    /// <summary>The declared type of a column the file has, or <see langword="null" />.</summary>
    public string? TypeOf(string column) => types.TryGetValue(column, out string? type) ? type : null;
}

/// <summary>
/// The tables of one Fisher store as a file has them: what the options declare (no connection: the store's own <c>BuildFeatureSchemas()</c>, which builds objects from options and opens
/// nothing) against what the file's <c>pragma_table_xinfo</c> says.
/// </summary>
internal sealed class FisherSchema
{
    private readonly Dictionary<string, FisherDeclaredTable> declared;
    private readonly Dictionary<string, IReadOnlyList<string>> actual;
    private readonly string prefix;

    private FisherSchema(IReadOnlyList<FisherDeclaredTable> declaredTables, string? databaseSchemaName, bool conjoinedEvents, IReadOnlyDictionary<string, IReadOnlyList<string>> actualColumns)
    {
        declared = new Dictionary<string, FisherDeclaredTable>(StringComparer.OrdinalIgnoreCase);

        foreach (FisherDeclaredTable table in declaredTables)
        {
            declared[table.Name] = table;
        }

        actual = new Dictionary<string, IReadOnlyList<string>>(actualColumns, StringComparer.OrdinalIgnoreCase);
        prefix = FisherSqlText.Prefix(databaseSchemaName);
        ConjoinedEvents = conjoinedEvents;
    }

    /// <summary>Whether the store's events are conjoined (<c>Events.TenancyStyle</c>): every predicate and join on the event tables then carries <c>tenant_id</c>.</summary>
    public bool ConjoinedEvents { get; }

    /// <summary>The prefix Fisher puts on its tables for the store's schema name (<c>fi_</c>, or <c>&lt;schema&gt;_fi_</c>).</summary>
    public string Prefix => prefix;

    /// <summary>The events table.</summary>
    public FisherTableInfo Events => Table(prefix + "events");

    /// <summary>The streams table.</summary>
    public FisherTableInfo Streams => Table(prefix + "streams");

    /// <summary>The projection progress table, which also holds the high-water mark.</summary>
    public FisherTableInfo Progression => Table(prefix + "event_progression");

    /// <summary>The dead-letter table.</summary>
    public FisherTableInfo DeadLetters => Table(prefix + "dead_letters");

    /// <summary>The list of identities an async projection parked (<c>fi_parked_identities</c>), which Fisher always declares.</summary>
    public FisherTableInfo ParkedIdentities => Table(prefix + "parked_identities");

    /// <summary>Every document table the options declare, created or not.</summary>
    public IReadOnlyList<FisherTableInfo> Documents => Family("doc_");

    /// <summary>Every tag table the options declare (one per registered tag type), created or not.</summary>
    public IReadOnlyList<FisherTableInfo> TagTables => Family("event_tag_");

    /// <summary>Every natural-key table the options declare (one per aggregate with a natural key), created or not.</summary>
    public IReadOnlyList<FisherTableInfo> NaturalKeyTables => Family("natural_key_");

    /// <summary>The document table of an alias, <c>&lt;prefix&gt;doc_&lt;alias&gt;</c>.</summary>
    public FisherTableInfo Document(string alias) => Table(prefix + "doc_" + alias);

    /// <summary>The tag table of a suffix, <c>&lt;prefix&gt;event_tag_&lt;suffix&gt;</c>.</summary>
    public FisherTableInfo TagTable(string suffix) => Table(prefix + "event_tag_" + suffix);

    /// <summary>The natural-key table of an alias, <c>&lt;prefix&gt;natural_key_&lt;alias&gt;</c>.</summary>
    public FisherTableInfo NaturalKeyTable(string alias) => Table(prefix + "natural_key_" + alias);

    /// <summary>A table by its physical name: declared columns against the file's.</summary>
    public FisherTableInfo Table(string name)
    {
        declared.TryGetValue(name, out FisherDeclaredTable? table);
        actual.TryGetValue(name, out IReadOnlyList<string>? columns);

        return new FisherTableInfo(name, table?.Columns, table?.PrimaryKey ?? [], columns);
    }

    private List<FisherTableInfo> Family(string family) =>
        [.. declared.Keys.Where(x => x.StartsWith(prefix + family, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).Select(Table)];

    /// <summary>
    /// What <paramref name="store" />'s options declare, with no connection and no file: <c>BuildFeatureSchemas()</c> builds the Weasel tables from the options and opens nothing.
    /// </summary>
    public static IReadOnlyList<FisherDeclaredTable> Declare(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        List<FisherDeclaredTable> tables = [];

        foreach (IFeatureSchema feature in store.Database.BuildFeatureSchemas())
        {
            foreach (ISchemaObject schemaObject in feature.Objects)
            {
                if (schemaObject is ITable table)
                {
                    tables.Add(new FisherDeclaredTable(
                        table.Identifier.Name,
                        [.. table.Columns.Select(static x => new FisherDeclaredColumn(x.Name, x.Type))],
                        [.. table.PrimaryKeyColumns]));
                }
            }
        }

        return tables;
    }

    /// <summary>Settles the declared tables against the columns a file has.</summary>
    /// <param name="store">The store whose options were declared.</param>
    /// <param name="actualColumns">The file's columns by table, from <see cref="ActualColumns" />.</param>
    public static FisherSchema From(IDocumentStore store, IReadOnlyDictionary<string, IReadOnlyList<string>> actualColumns)
    {
        ArgumentNullException.ThrowIfNull(store);

        return new FisherSchema(
            Declare(store),
            store.Options.DatabaseSchemaName,
            store.Options.Events.TenancyStyle == TenancyStyle.Conjoined,
            actualColumns);
    }

    /// <summary>Settles already-declared tables against the columns a file has (for a caller that caches the declaration).</summary>
    public static FisherSchema From(IReadOnlyList<FisherDeclaredTable> declaredTables, string? databaseSchemaName, bool conjoinedEvents, IReadOnlyDictionary<string, IReadOnlyList<string>> actualColumns) =>
        new(declaredTables, databaseSchemaName, conjoinedEvents, actualColumns);

    /// <summary>
    /// The statement that reads every column of every table the file has, with its generated columns (<c>pragma_table_xinfo</c>): one row of <c>(table_name, column_name)</c> a column, in
    /// column order. SQLite's own tables are left out.
    /// </summary>
    public static FisherStatement ActualColumnsStatement() =>
        new FisherStatementWriter()
            .Line("select m.name as table_name, x.name as column_name")
            .Line("from sqlite_master m, pragma_table_xinfo(m.name) x")
            .Line("where m.type = 'table' and m.name not like 'sqlite!_%' escape '!'")
            .Line("order by m.name, x.cid")
            .Build();

    /// <summary>Reads <see cref="ActualColumnsStatement" />'s rows into the file's columns by table name.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> ActualColumns(IEnumerable<KeyValuePair<string, string>> rows)
    {
        Dictionary<string, List<string>> columns = new(StringComparer.OrdinalIgnoreCase);

        foreach (KeyValuePair<string, string> row in rows)
        {
            if (!columns.TryGetValue(row.Key, out List<string>? list))
            {
                columns[row.Key] = list = [];
            }

            list.Add(row.Value);
        }

        return columns.ToDictionary(static x => x.Key, static x => (IReadOnlyList<string>) x.Value, StringComparer.OrdinalIgnoreCase);
    }
}
