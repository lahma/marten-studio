using DataStudio.Database.Services.Database;
using DataStudio.Marten.Tests.Support;

namespace DataStudio.Marten.Tests.Database;

/// <summary>Catalog rows for the row reader's unit tests, built the way the catalog reader builds them.</summary>
internal static class TableRowTestData
{
    /// <summary>What Postgres says of walking a relation: its own answer for a server of version 14 or 13 (it can range-scan by ctid from PG 14).</summary>
    public static RowWalkCapabilities Walk(bool tidRange) =>
        DataStudio.Postgres.Services.Database.PostgresRowSource.Walk(tidRange ? new Version(14, 0) : new Version(13, 0));

    /// <summary>The Postgres module's engine.</summary>
    public static DataStudio.Postgres.Services.Database.PostgresEngine Engine { get; } = DataStudio.Postgres.Services.Database.PostgresEngine.ForRole();

    /// <summary>The words the row reads speak in.</summary>
    public static DataStudio.Database.Services.Settings.DatabaseText Text => DataStudio.Marten.Services.MartenText.Instance;

    /// <summary>Whether Postgres judges a relation with no estimate large.</summary>
    public static bool Large(CatalogRelation relation) =>
        DataStudio.Postgres.Services.Database.PostgresRowSource.Judge(relation) == RowSizeJudgement.Large;

    /// <summary>The locator Postgres walks a relation of this kind by, or <see langword="null" />.</summary>
    public static RowLocator? LocatorFor(DatabaseObjectKind kind) =>
        Engine.LocatorFor(Relation(kind switch
        {
            DatabaseObjectKind.MaterializedView => "m",
            DatabaseObjectKind.View => "v",
            DatabaseObjectKind.PartitionedTable => "p",
            _ => "r",
        }));

    /// <summary>One column, as the gate hands it to a row reader.</summary>
    public static DatabaseColumnInfo Column(
        string name,
        string type = "text",
        int position = 1,
        bool sortable = true,
        bool nullable = true,
        bool quotable = true) =>
        new(name, position, type, nullable, null, DatabaseIdentityKind.None, false, sortable, null, quotable);

    /// <summary>A relation's own catalog row.</summary>
    public static CatalogRelation Relation(
        string kind = "r",
        long? estimatedRows = 100,
        long sizeBytes = 8192,
        bool rowSecurity = false,
        string schema = "legacy",
        string name = "things") =>
        new(1, schema, name, CatalogTestFacts.Relkind(kind), estimatedRows, sizeBytes, rowSecurity, true, false, true, 0, null, null, kind == "r");

    /// <summary>A relation's detail, with the indexes the verdict reads.</summary>
    public static CatalogRelationDetail Detail(CatalogRelation relation, params CatalogIndex[] indexes) =>
        new(relation, [], [], indexes, [], CatalogList<CatalogForeignKey>.Empty, CatalogList<CatalogViewDependency>.Empty);

    /// <summary>A valid, unconditional index over <paramref name="columns" />.</summary>
    public static CatalogIndex Index(string name, params string[] columns) =>
        new(name, "create index " + name, false, false, true, false, false, columns);

    /// <summary>The Quartz trigger table's key.</summary>
    public static DatabaseRowKey QuartzKey { get; } =
        new(DatabaseRowKeySource.PrimaryKey, "qrtz_triggers_pkey", ["sched_name", "trigger_name", "trigger_group"]);

    /// <summary>The Quartz trigger table's columns.</summary>
    public static IReadOnlyList<DatabaseColumnInfo> QuartzColumns { get; } =
    [
        Column("sched_name", position: 1, nullable: false),
        Column("trigger_name", position: 2, nullable: false),
        Column("trigger_group", position: 3, nullable: false),
        Column("next_fire_time", "bigint", position: 4),
        Column("job_data", "bytea", position: 5, sortable: true),
        Column("job_json", "json", position: 6, sortable: false),
    ];
}
