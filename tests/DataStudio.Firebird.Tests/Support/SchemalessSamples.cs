using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Tests.Support;

/// <summary>
/// A database with one object of every kind, answered at the kit's two seams (its catalog and its rows) as the module answers them: every record carries the one schema the kit is given
/// (<see cref="FirebirdSettings.Schema" />), so that a page that shows it has something to show.
/// </summary>
internal static class SchemalessSamples
{
    private const string Schema = FirebirdSettings.Schema;

    private static CatalogRelation Relation(string name, DatabaseObjectKind kind = DatabaseObjectKind.Table) => new(
        null, Schema, name, kind, null, null, false, true, false, true, 0, null, null, HasPrimaryKey: kind == DatabaseObjectKind.Table);

    private static readonly CatalogTrigger Trigger = new(Schema, "TICKET", "TR_TICKET", "BEFORE", ["INSERT"], true, DatabaseTriggerState.Enabled, string.Empty, string.Empty, false);

    private static readonly CatalogForeignKey ForeignKey = new(Schema, "TICKET", ["CUSTOMER_ID"], Schema, "CUSTOMER", ["ID"], "FK_TICKET_CUSTOMER", true, "CASCADE", "NO ACTION");

    private static readonly CatalogSequence Sequence = new(Schema, "GEN_TICKET", "BIGINT", 1, 1, 1, long.MaxValue, false, true, 41, Schema, "TICKET", "ID", null);

    private static readonly CatalogSnapshot Snapshot = new(
        new CatalogList<CatalogRelation>([Relation("TICKET"), Relation("CUSTOMER"), Relation("V_OPEN", DatabaseObjectKind.View)], false),
        new CatalogList<CatalogRoutine>(
            [new CatalogRoutine(Schema, "F_TOTAL", string.Empty, DatabaseObjectKind.Function, "BIGINT", "PSQL", CatalogVolatility.Volatile, false, [], null)],
            false),
        new CatalogList<CatalogTrigger>([Trigger], false),
        new CatalogList<CatalogSequence>([Sequence], false),
        new CatalogList<CatalogType>(
            [new CatalogType(Schema, "D_STATE", DatabaseObjectKind.DomainType, "VARCHAR(10)", true, null, [], ["CHECK (VALUE <> '')"], [], null, 1, null)],
            false),
        new CatalogList<CatalogForeignKey>([ForeignKey], false),
        new CatalogList<CatalogViewDependency>([new CatalogViewDependency(Schema, "V_OPEN", Schema, "TICKET", DatabaseObjectKind.Table, 1)], false))
    {
        Packages = new CatalogList<CatalogPackage>([new CatalogPackage(Schema, "PKG_A", true, null)], false),
        Exceptions = new CatalogList<CatalogException>([new CatalogException(Schema, "EX_CLOSED", 1, "closed", null)], false),
    };

    /// <summary>The catalog seam of the database kit, answering the records above.</summary>
    public sealed class Catalog : IDatabaseCatalogSource
    {
        public Task<IReadOnlyList<CatalogSchema>> ReadSchemasAsync(IStudioDatabase database, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CatalogSchema>>([new CatalogSchema(Schema, true, false)]);

        public Task<CatalogSnapshot> ReadAsync(
            IStudioDatabase database, IReadOnlyList<string> schemas, CatalogParts parts, string nameFilter, int cap, CancellationToken cancellationToken) =>
            Task.FromResult(Snapshot);

        public Task<IReadOnlyList<CatalogObjectCount>> ReadCountsAsync(
            IStudioDatabase database, IReadOnlyList<string> schemas, IReadOnlyList<string> hiddenTables, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CatalogObjectCount>>(
            [
                new("tables", Schema, 2), new("views", Schema, 1), new("functions", Schema, 1), new("triggers", Schema, 1),
                new("sequences", Schema, 1), new("types", Schema, 1), new("packages", Schema, 1), new("exceptions", Schema, 1),
            ]);

        public Task<CatalogRelationDetail?> ReadRelationAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken)
        {
            if (Snapshot.Relations.Items.FirstOrDefault(x => x.Name == name) is not { } relation)
            {
                return Task.FromResult<CatalogRelationDetail?>(null);
            }

            return Task.FromResult<CatalogRelationDetail?>(new CatalogRelationDetail(
                relation,
                [
                    new CatalogColumn("ID", 1, "BIGINT", true, null, DatabaseIdentityKind.None, CatalogGeneratedKind.None, true, null),
                    new CatalogColumn("CUSTOMER_ID", 2, "BIGINT", false, null, DatabaseIdentityKind.None, CatalogGeneratedKind.None, true, null),
                    new CatalogColumn("TOTAL", 3, "BIGINT", false, "(ID + 1)", DatabaseIdentityKind.None, CatalogGeneratedKind.Virtual, true, null),
                ],
                [new CatalogConstraint("PK_TICKET", DatabaseConstraintKind.PrimaryKey, "PRIMARY KEY (ID)")],
                [new CatalogIndex("PK_TICKET", "UNIQUE INDEX PK_TICKET ON TICKET (ID)", true, true, true, false, false, ["ID"])],
                [Trigger],
                new CatalogList<CatalogForeignKey>([ForeignKey], false),
                Snapshot.ViewDependencies));
        }

        public Task<CatalogSequence?> ReadSequenceAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
            Task.FromResult<CatalogSequence?>(Sequence);

        public Task<CatalogSequenceValue?> ReadSequenceValueAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
            Task.FromResult<CatalogSequenceValue?>(new CatalogSequenceValue(true, 41));

        public Task<CatalogDefinition?> ReadViewDefinitionAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
            Task.FromResult<CatalogDefinition?>(new CatalogDefinition("CREATE VIEW V_OPEN AS SELECT ID FROM TICKET") { Composed = true });

        public Task<CatalogDefinition?> ReadTableDefinitionAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
            Task.FromResult<CatalogDefinition?>(new CatalogDefinition("CREATE TABLE TICKET (ID BIGINT NOT NULL)") { Composed = true });

        public Task<PhysicalForeignKeyRead> ReadForeignKeysAsync(IStudioDatabase database, IReadOnlyList<string> schemas, int cap, CancellationToken cancellationToken) =>
            Task.FromResult(new PhysicalForeignKeyRead(
                [new PhysicalForeignKey(Schema, "TICKET", ["CUSTOMER_ID"], Schema, "CUSTOMER", ["ID"], "FK_TICKET_CUSTOMER", "CASCADE", "NO ACTION")],
                false));

        public Task<CatalogDefinition?> ReadRoutineDefinitionAsync(
            IStudioDatabase database, string schema, string name, string identityArguments, CancellationToken cancellationToken) =>
            Task.FromResult<CatalogDefinition?>(new CatalogDefinition("CREATE FUNCTION F_TOTAL RETURNS BIGINT AS BEGIN RETURN 1; END"));

        public Task<CatalogDefinition?> ReadTriggerDefinitionAsync(IStudioDatabase database, string schema, string table, string name, CancellationToken cancellationToken) =>
            Task.FromResult<CatalogDefinition?>(new CatalogDefinition("CREATE TRIGGER TR_TICKET FOR TICKET BEFORE INSERT AS BEGIN END"));

        public Task<CatalogDefinition?> ReadObjectDefinitionAsync(
            IStudioDatabase database, DatabaseObjectKind kind, string schema, string name, CancellationToken cancellationToken) =>
            Task.FromResult<CatalogDefinition?>(new CatalogDefinition("CREATE " + name));

        public Task<CatalogUses?> ReadUsesAsync(
            IStudioDatabase database, DatabaseObjectKind kind, string schema, string name, int cap, CancellationToken cancellationToken) =>
            Task.FromResult<CatalogUses?>(new CatalogUses(
                new CatalogList<CatalogDependency>([new CatalogDependency(DatabaseObjectKind.Table, Schema, "CUSTOMER", "ID")], false),
                new CatalogList<CatalogDependency>([new CatalogDependency(DatabaseObjectKind.View, Schema, "V_OPEN", null)], false)));
    }

    /// <summary>The row service of the database kit, answering one row of <c>TICKET</c>, what it points at and what points at it.</summary>
    public sealed class Rows : ITableRowService
    {
        private static readonly DatabaseRowKey RowKey = new(DatabaseRowKeySource.PrimaryKey, "PK_TICKET", ["ID"]);

        private static readonly IReadOnlyDictionary<string, string> Key = new Dictionary<string, string> { ["ID"] = "1" };

        private static readonly IReadOnlyList<TableRowColumn> Columns =
        [
            new("ID", 1, "BIGINT", false, true, true, SqlCellKind.Number, 0, [], IndexVerdictLevel.Green, "The primary key.", null),
            new("CUSTOMER_ID", 2, "BIGINT", true, true, true, SqlCellKind.Number, null, [new TableRowColumnReference("FK_TICKET_CUSTOMER", Schema, "CUSTOMER")],
                IndexVerdictLevel.Green, "Indexed.", null),
        ];

        private static readonly IReadOnlyList<SqlCell> Cells = [new("1", SqlCellKind.Number, false, 1), new("7", SqlCellKind.Number, false, 1)];

        public Task<TableRowPage> ListRowsAsync(StudioScope scope, string schema, string name, TableRowRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TableRowPage
            {
                Schema = schema,
                Name = name,
                Kind = DatabaseObjectKind.Table,
                RowKey = RowKey,
                Columns = Columns,
                AvailableColumns = Columns,
                Rows = [new TableRow(Key, null, Cells)],
                Paging = new TableRowPaging(TableRowPagingMode.Key, ["ID"], null, SortDirection.Ascending, 0, null),
                Sql = "select \"ID\", \"CUSTOMER_ID\" from \"TICKET\"",
            });

        public Task<TableRowDetail> GetRowAsync(
            StudioScope scope, string schema, string name, IReadOnlyDictionary<string, string> key, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TableRowDetail
            {
                Found = true,
                Schema = schema,
                Name = name,
                RowKey = RowKey,
                Key = Key,
                Columns = Columns,
                Cells = Cells,
                Sql = "select \"ID\" from \"TICKET\" where \"ID\" = @p0",
            });

        public Task<TableRowReferences> GetReferencesAsync(
            StudioScope scope, string schema, string name, IReadOnlyDictionary<string, string> key, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TableRowReferences
            {
                Found = true,
                Outbound =
                [
                    new RowOutboundReference(
                        "FK_TICKET_CUSTOMER", ["CUSTOMER_ID"], ["7"], Schema, "CUSTOMER", ["ID"], true, RowReferenceState.Present, true,
                        new Dictionary<string, string> { ["ID"] = "7" }, null, null, null, null, null),
                ],
                Inbound = [new RowInboundReference("FK_NOTE_TICKET", Schema, "NOTE", ["TICKET_ID"], ["ID"], ["1"], RowInboundState.Counted, 2, false, "TICKET_ID = 1", null, "CASCADE", null)],
            });

        public Task<TableRowCount> CountExactAsync(StudioScope scope, string schema, string name, string? filter = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TableRowCount { Count = DocumentCount.Exact(1) });

        public Task<TableCellValue> GetCellAsync(
            StudioScope scope, string schema, string name, IReadOnlyDictionary<string, string> key, string column, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TableCellValue { Found = true, Text = "1", FullLength = 1 });
    }
}
