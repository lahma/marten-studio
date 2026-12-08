using DataStudio.Database.Services.Health;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Diagnostics;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Sources;

using static DataStudio.Postgres.Tests.Diagnostics.DiagnosticsTestFacts;

namespace DataStudio.Postgres.Tests.Diagnostics;

/// <summary>
/// The snapshot's <c>indexes</c> section (packet 760-IX): the pure builder over the sweep's own index read - order, bound, the key and
/// <c>INCLUDE</c> split, every origin, a locked table, a hidden type, the two hooks the studio's download uses - and what a sweep that
/// kept no index read says.
/// </summary>
public class IndexInventoryTests
{
    private static readonly StudioTable Orders = new("public", "orders", StudioTableKind.Relational, StudioTableOwnership.Owned);
    private static readonly StudioTable Items = new("shop", "items", StudioTableKind.Relational, StudioTableOwnership.Owned);
    private static readonly StudioTable Secret = new("secret", "salaries", StudioTableKind.Relational, StudioTableOwnership.Other) { GatedSchemas = ["secret"] };

    private sealed class HiddenDocument;

    private static IndexFacts Index(
        StudioTable table,
        string name,
        long bytes,
        IndexOrigin origin = IndexOrigin.Declared,
        long? scans = 10,
        string[]? columns = null,
        int keys = 1,
        bool locked = false,
        string? definition = null) =>
        new(
            table,
            new HealthIndexRow
            {
                Schema = table.Schema,
                Table = table.Table,
                Name = name,
                AccessMethod = "btree",
                Definition = locked ? string.Empty : definition ?? "CREATE INDEX " + name + " ON " + table.Schema + "." + table.Table + " USING btree (id)",
                Columns = locked ? [] : columns ?? ["id"],
                KeyColumnCount = locked ? 0 : keys,
                Bytes = bytes,
                Scans = scans,
                LastScan = scans > 0 ? At.AddHours(-1) : null,
                IsUnique = origin == IndexOrigin.PrimaryKey,
                IsPrimaryKey = origin == IndexOrigin.PrimaryKey,
                IsPartial = name.EndsWith("_partial", StringComparison.Ordinal),
                TableLocked = locked,
            },
            origin);

    private static HealthIndexRead Read(params IndexFacts[] indexes) =>
        new([.. indexes.Where(static x => !x.Row.TableLocked)], new HashSet<string>(indexes.Where(static x => x.Row.TableLocked).Select(static x => x.Table.Key), StringComparer.Ordinal))
        {
            LockedIndexes = [.. indexes.Where(static x => x.Row.TableLocked)],
        };

    private static PostgresIndexesSection Build(HealthIndexRead read, params StudioTable[] tables) =>
        IndexInventory.Build(read, new FakeSet(tables), At, null).Section;

    [Fact]
    public void Tables_come_largest_first_by_their_indexes_together_whatever_the_sets_order_then_each_tables_indexes_largest_first_then_by_name()
    {
        // The set lists Items first; Orders' indexes weigh more together, so Orders comes first.
        PostgresIndexesSection section = Build(
            Read(
                Index(Items, "items_b", 100),
                Index(Orders, "orders_small", 10),
                Index(Orders, "orders_pkey", 5_000, IndexOrigin.PrimaryKey),
                Index(Items, "items_a", 100),
                Index(Orders, "orders_tie_b", 70),
                Index(Orders, "orders_tie_a", 70)),
            Items,
            Orders);

        section.Outcome.Should().Be(PostgresReadOutcome.Read);
        section.SizesAreEstimates.Should().BeTrue();
        section.Indexes.Select(static x => x.Name).Should().Equal("orders_pkey", "orders_tie_a", "orders_tie_b", "orders_small", "items_a", "items_b");
    }

    [Fact]
    public void Tables_whose_indexes_weigh_the_same_come_by_schema_then_table_name()
    {
        StudioTable zebra = new("a", "zebra", StudioTableKind.Relational, StudioTableOwnership.Owned);
        StudioTable apple = new("b", "apple", StudioTableKind.Relational, StudioTableOwnership.Owned);
        StudioTable mango = new("a", "mango", StudioTableKind.Relational, StudioTableOwnership.Owned);

        PostgresIndexesSection section = Build(
            Read(Index(apple, "ix", 50), Index(zebra, "ix", 30), Index(zebra, "iy", 20), Index(mango, "ix", 50)),
            apple,
            zebra,
            mango);

        section.Indexes.Select(static x => x.Schema + "." + x.Table + "." + x.Name).Should().Equal("a.mango.ix", "a.zebra.ix", "a.zebra.iy", "b.apple.ix");
    }

    [Fact]
    public void The_bound_drops_the_smallest_tables_indexes_even_when_the_set_lists_them_first()
    {
        // 1,000 small indexes on a table the set lists first, and a few large ones on a table it lists last: the large ones are kept.
        IndexFacts[] small = [.. Enumerable.Range(1, IndexInventory.MaxIndexes).Select(i => Index(Items, "small_" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture), 1))];
        IndexFacts[] large = [Index(Orders, "orders_pkey", 9_000, IndexOrigin.PrimaryKey), Index(Orders, "orders_big", 8_000)];

        PostgresIndexesSection section = Build(Read([.. small, .. large]), Items, Orders);

        section.Indexes.Should().HaveCount(IndexInventory.MaxIndexes);
        section.IndexesLeftOut.Should().Be(2);
        section.Indexes.Take(2).Select(static x => x.Name).Should().Equal("orders_pkey", "orders_big");
        section.Indexes.Select(static x => x.Name).Should().NotContain("small_1000", "the smallest table's last indexes are the ones cut");
    }

    [Fact]
    public void A_list_past_the_bound_is_cut_largest_first_and_the_rest_is_counted()
    {
        IndexFacts[] many = [.. Enumerable.Range(1, IndexInventory.MaxIndexes + 5).Select(i => Index(Orders, "ix_" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture), i))];

        PostgresIndexesSection section = Build(Read(many), Orders);

        section.Indexes.Should().HaveCount(IndexInventory.MaxIndexes);
        section.IndexesLeftOut.Should().Be(5);
        section.Indexes[0].Bytes.Should().Be(IndexInventory.MaxIndexes + 5, "the largest are kept");
        section.Indexes[^1].Bytes.Should().Be(6, "the five smallest are the ones left out");
        section.Reason.Should().Contain(IndexInventory.CappedNote);
        section.Outcome.Should().Be(PostgresReadOutcome.Read);
    }

    [Fact]
    public void The_columns_are_split_into_key_and_include_columns_where_the_key_ends()
    {
        PostgresIndex index = Build(
                Read(Index(Orders, "orders_covering", 1, columns: ["customer_id", "(lower(email))", "total"], keys: 2)),
                Orders)
            .Indexes.Single();

        index.KeyColumns.Should().Equal("customer_id", "(lower(email))");
        index.IncludeColumns.Should().Equal("total");
        index.Definition.Should().StartWith("CREATE INDEX orders_covering");
        index.AccessMethod.Should().Be("btree");
    }

    [Fact]
    public void An_index_that_says_no_key_count_is_all_key_columns()
    {
        PostgresIndex index = Build(Read(Index(Orders, "orders_odd", 1, columns: ["a", "b"], keys: 0)), Orders).Indexes.Single();

        index.KeyColumns.Should().Equal("a", "b");
        index.IncludeColumns.Should().BeEmpty();
    }

    [Fact]
    public void What_the_row_says_is_carried_over_one_to_one()
    {
        PostgresIndex index = Build(Read(Index(Orders, "orders_pkey", 8192, IndexOrigin.PrimaryKey, scans: 42), Index(Orders, "orders_x_partial", 1, scans: null)), Orders)
            .Indexes.Single(static x => x.Name == "orders_pkey");

        index.Schema.Should().Be("public");
        index.Table.Should().Be("orders");
        index.Bytes.Should().Be(8192);
        index.Scans.Should().Be(42);
        index.LastScan.Should().Be(At.AddHours(-1));
        index.IsUnique.Should().BeTrue();
        index.IsPrimaryKey.Should().BeTrue();
        index.IsPartial.Should().BeFalse();
        index.IsValid.Should().BeTrue();
        index.Origin.Should().Be(PostgresIndexOrigin.PrimaryKey);

        PostgresIndex other = Build(Read(Index(Orders, "orders_x_partial", 1, scans: null)), Orders).Indexes.Single();
        other.Scans.Should().BeNull("the collector has nothing");
        other.LastScan.Should().BeNull();
        other.IsPartial.Should().BeTrue();
    }

    [Fact]
    public void Every_internal_origin_has_one_public_name_and_value()
    {
        string[] internalNames = Enum.GetNames<IndexOrigin>();

        Enum.GetNames<PostgresIndexOrigin>().Should().Equal(internalNames, "the public members mirror the internal ones, in order");

        foreach (IndexOrigin origin in Enum.GetValues<IndexOrigin>())
        {
            IndexInventory.Origin(origin).ToString().Should().Be(origin.ToString());
            ((int) IndexInventory.Origin(origin)).Should().Be((int) origin, "a value is frozen once it ships");
        }
    }

    [Fact]
    public void An_index_on_a_locked_table_is_listed_without_a_definition_or_columns_and_the_table_is_counted()
    {
        PostgresIndexesSection section = Build(
            Read(Index(Orders, "orders_pkey", 100, IndexOrigin.PrimaryKey), Index(Items, "items_locked", 77, scans: 3, locked: true)),
            Orders,
            Items);

        section.Outcome.Should().Be(PostgresReadOutcome.Read);
        section.UndeparsedTables.Should().Be(1);
        section.Reason.Should().Contain(IndexInventory.UndeparsedNote);

        PostgresIndex locked = section.Indexes.Single(static x => x.Name == "items_locked");
        locked.Definition.Should().BeNull();
        locked.KeyColumns.Should().BeEmpty();
        locked.IncludeColumns.Should().BeEmpty();
        locked.Bytes.Should().Be(77, "the catalog's size needs no lock");
        locked.Scans.Should().Be(3);

        section.Indexes.Single(static x => x.Name == "orders_pkey").Definition.Should().NotBeNull();
    }

    [Fact]
    public void An_index_of_a_hidden_document_types_table_is_absent_and_not_counted_as_withheld()
    {
        StudioTable hidden = new("public", "mt_doc_hiddendocument", StudioTableKind.DocumentTable, StudioTableOwnership.Owned) { DocumentTypes = [typeof(HiddenDocument)] };

        IndexInventoryResult result = IndexInventory.Build(
            Read(Index(hidden, "mt_doc_hiddendocument_pkey", 10, IndexOrigin.PrimaryKey), Index(Orders, "orders_pkey", 5, IndexOrigin.PrimaryKey)),
            new FakeSet([hidden, Orders]),
            At,
            null,
            isDocumentTypeVisible: static type => type != typeof(HiddenDocument));

        result.Section.Indexes.Select(static x => x.Name).Should().Equal("orders_pkey");
        result.TablesWithheld.Should().Be(0, "a hidden type is not a table a gate kept out; it is not there");
    }

    [Fact]
    public void The_table_screen_leaves_a_table_out_and_counts_it_and_never_its_locked_note()
    {
        IndexInventoryResult result = IndexInventory.Build(
            Read(Index(Secret, "salaries_pkey", 10, IndexOrigin.PrimaryKey), Index(Secret, "salaries_locked", 10, locked: true), Index(Orders, "orders_pkey", 5, IndexOrigin.PrimaryKey)),
            new FakeSet([Secret, Orders]),
            At,
            null,
            mayName: static table => table.GatedSchemas.Count == 0);

        result.Section.Indexes.Select(static x => x.Name).Should().Equal("orders_pkey");
        result.TablesWithheld.Should().Be(1, "one table, whatever its number of indexes");
        result.Section.UndeparsedTables.Should().Be(0, "a table left out is not counted in what is said of the tables listed");
        result.Section.Reason.Should().BeNull();
    }

    [Fact]
    public void The_redaction_hook_masks_a_definition_and_each_column_and_not_the_names()
    {
        IndexInventoryResult result = IndexInventory.Build(
            Read(Index(Orders, "orders_ix", 1, columns: ["secret.f(x)", "y"], keys: 1, definition: "CREATE INDEX orders_ix ON public.orders (secret.f(x)) INCLUDE (y)")),
            new FakeSet([Orders]),
            At,
            null,
            redact: static text => text.Replace("secret", "[withheld]", StringComparison.Ordinal));

        PostgresIndex index = result.Section.Indexes.Single();
        index.Definition.Should().Be("CREATE INDEX orders_ix ON public.orders ([withheld].f(x)) INCLUDE (y)");
        index.KeyColumns.Should().Equal("[withheld].f(x)");
        index.IncludeColumns.Should().Equal("y");
        index.Name.Should().Be("orders_ix");
    }

    [Fact]
    public void What_the_judged_set_leaves_out_is_said_and_a_complete_set_says_nothing()
    {
        IndexInventoryResult capped = IndexInventory.Build(Read(Index(Orders, "orders_pkey", 5)), new FakeSet([Orders], "the 1 largest of 3 tables by estimated size"), At, At.AddDays(-2));

        capped.Section.Coverage.Should().Be("the 1 largest of 3 tables by estimated size");
        capped.Section.Reason.Should().Be("Judged: the 1 largest of 3 tables by estimated size.");
        capped.Section.StatisticsSince.Should().Be(At.AddDays(-2));

        PostgresIndexesSection complete = Build(Read(Index(Orders, "orders_pkey", 5)), Orders);
        complete.Coverage.Should().BeNull();
        complete.Reason.Should().BeNull();
        complete.StatisticsSince.Should().BeNull("it is not known");
    }

    [Fact]
    public void A_sweep_with_the_read_gives_the_section_with_the_table_reads_statistics_reset()
    {
        FakeSet set = new([Orders]);
        TableFacts table = new(Orders, new HealthTableRow { Schema = "public", Table = "orders", StatsReset = At.AddDays(-9) });

        HealthSweep sweep = Sweep() with
        {
            Shared = new Dictionary<string, object>
            {
                [HealthTables.SetKey] = set,
                [HealthTables.IndexesKey] = Read(Index(Orders, "orders_pkey", 5, IndexOrigin.PrimaryKey)),
                [HealthTables.TablesKey] = (IReadOnlyList<TableFacts>) [table],
            },
        };

        PostgresIndexesSection section = IndexInventory.FromSweep(sweep).Section;

        section.Outcome.Should().Be(PostgresReadOutcome.Read);
        section.MeasuredAt.Should().Be(sweep.MeasuredAt);
        section.StatisticsSince.Should().Be(At.AddDays(-9));
        section.Indexes.Should().ContainSingle().Which.Name.Should().Be("orders_pkey");
    }

    [Fact]
    public void A_sweep_that_kept_no_index_read_is_unavailable_with_the_studios_sentence()
    {
        PostgresIndexesSection section = IndexInventory.FromSweep(Sweep(Result(Info("T01", HealthArea.Tables)))).Section;

        section.Outcome.Should().Be(PostgresReadOutcome.Unavailable);
        section.Reason.Should().Be(IndexInventory.NotReadNote);
        section.Indexes.Should().BeEmpty();
        section.MeasuredAt.Should().Be(At);
    }

    [Fact]
    public void A_sweep_whose_index_checks_failed_says_the_read_failed()
    {
        PostgresIndexesSection section = IndexInventory.FromSweep(
                Sweep(
                    Result(Info("T01", HealthArea.Tables)),
                    Result(Info("T03", HealthArea.Tables), HealthCheckOutcome.Failed, new HealthCheckProblem("failed", null, null)),
                    Result(Info("T04", HealthArea.Tables), HealthCheckOutcome.Failed, new HealthCheckProblem("failed", null, null))))
            .Section;

        section.Outcome.Should().Be(PostgresReadOutcome.Failed);
        section.Reason.Should().Be(IndexInventory.ReadFailedNote);
    }

    [Fact]
    public void A_sweep_of_an_unreached_database_says_so_and_lists_nothing()
    {
        HealthCheckProblem refused = new("Connection refused.", null, null);

        PostgresIndexesSection section = IndexInventory.FromSweep(
                Sweep(Result(Info("T03", HealthArea.Tables), HealthCheckOutcome.Failed, refused), Result(Info("T04", HealthArea.Tables), HealthCheckOutcome.Failed, refused)))
            .Section;

        section.Outcome.Should().Be(PostgresReadOutcome.Failed);
        section.Reason.Should().StartWith("No check that reads the database could:");
        section.Indexes.Should().BeEmpty();
    }

    private sealed class FakeSet(IReadOnlyList<StudioTable> tables, string? coverage = null) : IStudioTableSet
    {
        public IReadOnlyList<StudioTable> Tables { get; } = tables;

        public string? Coverage { get; } = coverage;

        public StudioTable? Find(string schema, string table) => Tables.FirstOrDefault(x => x.Schema == schema && x.Table == table);

        public IndexOrigin OriginOf(HealthIndexRow index, StudioTable table) => IndexOrigin.Declared;
    }
}
