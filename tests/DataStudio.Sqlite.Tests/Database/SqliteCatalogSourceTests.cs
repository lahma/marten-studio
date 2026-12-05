using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>
/// The SQLite module's catalog source on real files (<see cref="SqliteCatalogSource" />): every fact the browser shows of a table, a view and a trigger of <c>main</c>, in the kit's neutral
/// form, and the Postgres-shaped fields left neutral.
/// </summary>
public sealed class SqliteCatalogSourceTests : IDisposable
{
    private static readonly CancellationToken Token = CancellationToken.None;

    private readonly BrowserDatabase database = new(analyze: true);
    private readonly ServiceProvider host = SqliteHost.Build();

    private IDatabaseSettings Settings => host.GetRequiredService<IDatabaseSettings>();

    private SqliteCatalogSource Source => new(Settings);

    public void Dispose()
    {
        host.Dispose();
        database.Dispose();
    }

    private async Task<IReadOnlyList<CatalogRelation>> RelationsAsync(string filter = "", int cap = 1000) =>
        (await Source.ReadAsync(database.Database, ["main"], CatalogParts.Relations, filter, cap, Token)).Relations.Items;

    private async Task<CatalogRelation> RelationAsync(string name) => (await RelationsAsync()).Single(x => x.Name == name);

    private async Task<CatalogRelationDetail> DetailAsync(string name) =>
        await Source.ReadRelationAsync(database.Database, "main", name, Token) ?? throw new InvalidOperationException(name + " is not there");

    // ---------------------------------------------------------------------------------------------------
    // Schemas, lists and counts
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_database_has_one_schema_main_which_the_reading_role_may_use()
    {
        IReadOnlyList<CatalogSchema> schemas = await Source.ReadSchemasAsync(database.Database, Token);

        schemas.Should().ContainSingle().Which.Should().Be(new CatalogSchema("main", HasUsage: true, OwnedByExtension: false));
    }

    [Fact]
    public async Task Every_kind_of_table_a_view_and_the_tables_sqlite_keeps_for_itself_are_listed_in_name_order()
    {
        IReadOnlyList<CatalogRelation> relations = await RelationsAsync();

        relations.Select(static x => x.Name).Should().BeInAscendingOrder(StringComparer.OrdinalIgnoreCase);
        relations.Select(static x => x.Name).Should().Contain(
            ["blobs", "child_covered", "codes", "docs", "docs_config", "docs_content", "docs_data", "docs_docsize", "docs_idx", "g", "kinds", "loose", "o", "one_to_one", "pairs", "seq", "shadowed", "sqlite_sequence", "sqlite_stat1", "strict_t", "t", "untyped", "v_t"]);
        relations.Should().OnlyContain(static x => x.Schema == "main");
    }

    [Fact]
    public async Task A_relation_has_no_postgres_shaped_fact()
    {
        foreach (CatalogRelation relation in await RelationsAsync())
        {
            relation.Oid.Should().BeNull();
            relation.RowSecurity.Should().BeFalse();
            relation.Populated.Should().BeTrue();
            relation.Unlogged.Should().BeFalse();
            relation.PartitionCount.Should().Be(0);
            relation.ForeignServer.Should().BeNull();
            relation.Comment.Should().BeNull();
            relation.ForeignDescendant.Should().BeFalse();
            relation.DescendantSchemas.Should().BeNull();
            relation.SizeBytes.Should().BeNull("a size is unknown, never zero: it is measured on the Storage page when a visitor asks, and reading dbstat reads every page");
            relation.Kind.Should().BeOneOf(DatabaseObjectKind.Table, DatabaseObjectKind.View);
            relation.Storage.Should().NotBeNull();
        }
    }

    [Fact]
    public async Task A_table_is_a_table_and_what_sqlite_knows_of_how_it_is_stored_is_its_storage()
    {
        (await RelationAsync("o")).Storage.Should().Be(new RelationStorage(HasRowId: true, Strict: false, VirtualModule: null, ShadowOf: null, Internal: false));
        (await RelationAsync("pairs")).Storage!.HasRowId.Should().BeFalse("WITHOUT ROWID has a primary key and no row id");
        (await RelationAsync("strict_t")).Storage!.Strict.Should().BeTrue();
        (await RelationAsync("shadowed")).Storage!.HasRowId.Should().BeFalse("a column called rowid hides the row id from a read that says rowid");
        (await RelationAsync("v_t")).Kind.Should().Be(DatabaseObjectKind.View);
        (await RelationAsync("v_t")).Storage!.HasRowId.Should().BeFalse();
    }

    [Fact]
    public async Task A_virtual_table_names_its_module_and_its_shadow_tables_name_it_and_sqlites_own_tables_are_flagged()
    {
        CatalogRelation docs = await RelationAsync("docs");
        docs.Storage!.VirtualModule.Should().Be("fts5");
        docs.Storage.HasRowId.Should().BeFalse("a virtual table pages by offset");
        docs.Readable.Should().BeTrue("the library has the module");

        CatalogRelation content = await RelationAsync("docs_content");
        content.Storage!.ShadowOf.Should().Be("docs");
        content.Kind.Should().Be(DatabaseObjectKind.Table);
        content.Readable.Should().BeTrue("a shadow table is listed, flagged and readable (MAP-P204 section 7)");

        (await RelationAsync("sqlite_sequence")).Storage!.Internal.Should().BeTrue();
        (await RelationAsync("sqlite_stat1")).Storage!.Internal.Should().BeTrue();
        (await RelationAsync("o")).Storage!.Internal.Should().BeFalse();
    }

    [Fact]
    public void A_virtual_table_whose_module_the_library_lacks_is_listed_and_not_readable()
    {
        CatalogRelation relation = SqliteCatalogSource.Relation(
            new Internal.Sql.SqliteTableRow("ghosts", "virtual", false, false, "CREATE VIRTUAL TABLE ghosts USING no_such_module(x)", false, false, null),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "fts5" },
            []);

        relation.Readable.Should().BeFalse();
        relation.Storage!.VirtualModule.Should().Be("no_such_module");
    }

    [Fact]
    public async Task The_row_estimate_is_sqlite_stat1s_and_unknown_never_zero_before_analyze_has_run()
    {
        (await RelationAsync("t")).EstimatedRows.Should().Be(100);
        (await RelationAsync("loose")).EstimatedRows.Should().Be(3);
        (await RelationAsync("v_t")).EstimatedRows.Should().BeNull("a view has no row count of its own");
        (await RelationAsync("docs")).EstimatedRows.Should().BeNull();

        using BrowserDatabase fresh = new(analyze: false);
        CatalogRelation t = (await Source.ReadAsync(fresh.Database, ["main"], CatalogParts.Relations, string.Empty, 1000, Token)).Relations.Items.Single(static x => x.Name == "t");

        t.EstimatedRows.Should().BeNull("ANALYZE has never run, so the count is unknown and is not zero");
    }

    [Fact]
    public async Task A_list_is_cut_at_the_cap_and_says_so_and_a_name_filter_is_a_case_insensitive_substring()
    {
        CatalogList<CatalogRelation> cut = (await Source.ReadAsync(database.Database, ["main"], CatalogParts.Relations, string.Empty, 3, Token)).Relations;

        cut.Items.Should().HaveCount(3);
        cut.Truncated.Should().BeTrue();

        (await RelationsAsync("DOCS")).Select(static x => x.Name).Should().Equal("docs", "docs_config", "docs_content", "docs_data", "docs_docsize", "docs_idx");
        (await RelationsAsync("no such thing")).Should().BeEmpty();
    }

    [Fact]
    public async Task A_schema_that_is_not_main_reads_nothing()
    {
        CatalogSnapshot snapshot = await Source.ReadAsync(database.Database, ["temp"], CatalogParts.Relations | CatalogParts.Triggers, string.Empty, 100, Token);

        snapshot.Relations.Items.Should().BeEmpty();
        (await Source.ReadCountsAsync(database.Database, ["temp"], [], Token)).Should().BeEmpty();
        (await Source.ReadRelationAsync(database.Database, "temp", "o", Token)).Should().BeNull();
    }

    [Fact]
    public async Task The_parts_a_sqlite_database_does_not_have_come_back_empty()
    {
        CatalogSnapshot all = await Source.ReadAsync(database.Database, ["main"], CatalogParts.Listings | CatalogParts.ForeignKeys | CatalogParts.ViewDependencies, string.Empty, 1000, Token);

        all.Routines.Items.Should().BeEmpty();
        all.Sequences.Items.Should().BeEmpty();
        all.Types.Items.Should().BeEmpty();
        all.ViewDependencies.Items.Should().BeEmpty();
        all.ViewReferences.Items.Should().BeEmpty();
        all.Triggers.Items.Should().NotBeEmpty();
        all.ForeignKeys.Items.Should().NotBeEmpty();
        (await Source.ReadSequenceAsync(database.Database, "main", "seq", Token)).Should().BeNull("sqlite_sequence is a table, never an object of its own");
        (await Source.ReadSequenceValueAsync(database.Database, "main", "seq", Token)).Should().BeNull();
        (await Source.ReadRoutineDefinitionAsync(database.Database, "main", "f", string.Empty, Token)).Should().BeNull();
    }

    [Fact]
    public async Task The_counts_are_exact_per_kind_and_never_bounded_by_the_cap()
    {
        IReadOnlyList<CatalogObjectCount> counts = await Source.ReadCountsAsync(database.Database, ["main"], [], Token);

        int tables = (await RelationsAsync()).Count(static x => x.Kind == DatabaseObjectKind.Table);

        counts.Should().Contain(new CatalogObjectCount("tables", "main", tables));
        counts.Should().Contain(new CatalogObjectCount("views", "main", 1));
        counts.Should().Contain(new CatalogObjectCount("triggers", "main", 3));
        counts.Select(static x => x.Kind).Should().OnlyContain(static x => x == "tables" || x == "views" || x == "triggers", "SQLite has no functions, sequences or types");
    }

    // ---------------------------------------------------------------------------------------------------
    // Triggers
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_triggers_timing_event_and_row_level_are_read_from_its_text_and_it_calls_no_function()
    {
        IReadOnlyList<CatalogTrigger> triggers = (await Source.ReadAsync(database.Database, ["main"], CatalogParts.Triggers, string.Empty, 100, Token)).Triggers.Items;

        triggers.Select(static x => x.Name).Should().Equal("trg_t_ai", "trg_t_bu", "trg_v_ii");

        CatalogTrigger after = triggers.Single(static x => x.Name == "trg_t_ai");
        (after.Table, after.Timing, after.ForEachRow, after.Enabled, after.IsConstraintTrigger).Should().Be(("t", "AFTER", true, DatabaseTriggerState.Enabled, false));
        after.Events.Should().Equal("INSERT");
        after.FunctionName.Should().BeEmpty();
        after.FunctionSchema.Should().BeEmpty();

        triggers.Single(static x => x.Name == "trg_t_bu").Timing.Should().Be("BEFORE");
        triggers.Single(static x => x.Name == "trg_t_bu").Events.Should().Equal("UPDATE");
        CatalogTrigger instead = triggers.Single(static x => x.Name == "trg_v_ii");
        (instead.Table, instead.Timing).Should().Be(("v_t", "INSTEAD OF"));
    }

    [Fact]
    public async Task A_view_and_a_trigger_definition_is_the_text_sqlite_kept()
    {
        (await Source.ReadViewDefinitionAsync(database.Database, "main", "v_t", Token))!.Sql.Should().Contain("CREATE VIEW v_t");
        (await Source.ReadTriggerDefinitionAsync(database.Database, "main", "t", "trg_t_ai", Token))!.Sql.Should().Contain("AFTER INSERT ON t");
        (await Source.ReadViewDefinitionAsync(database.Database, "main", "nope", Token)).Should().BeNull();
        (await Source.ReadTriggerDefinitionAsync(database.Database, "main", "t", "nope", Token)).Should().BeNull();
    }

    // ---------------------------------------------------------------------------------------------------
    // One relation
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_relation_that_is_not_there_is_none()
    {
        (await Source.ReadRelationAsync(database.Database, "main", "nope", Token)).Should().BeNull();
        (await Source.ReadRelationAsync(database.Database, "main", "O", Token)).Should().BeNull("names are exact, as the list spells them");
    }

    [Fact]
    public async Task A_columns_facts_are_its_declared_type_not_null_default_identity_and_generation()
    {
        CatalogRelationDetail seq = await DetailAsync("seq");
        CatalogColumn id = seq.Columns.Single(static x => x.Name == "id");
        (id.Position, id.Type, id.NotNull, id.Identity).Should().Be((1, "INTEGER", true, DatabaseIdentityKind.ByDefault));
        seq.Columns.Single(static x => x.Name == "label").NotNull.Should().BeTrue();

        CatalogRelationDetail g = await DetailAsync("g");
        g.Columns.Single(static x => x.Name == "a").Generated.Should().Be(CatalogGeneratedKind.None);
        g.Columns.Single(static x => x.Name == "b").Generated.Should().Be(CatalogGeneratedKind.Virtual);
        g.Columns.Single(static x => x.Name == "c").Generated.Should().Be(CatalogGeneratedKind.Stored);

        CatalogRelationDetail untyped = await DetailAsync("untyped");
        untyped.Columns.Select(static x => x.Type).Should().OnlyContain(static x => x == string.Empty, "a column with no declared type is typed empty, which a page prints as any");

        (await DetailAsync("o")).Columns.Single(static x => x.Name == "id").Identity.Should().Be(DatabaseIdentityKind.None, "only AUTOINCREMENT is an identity");
        (await DetailAsync("t")).Columns.Should().OnlyContain(static x => x.Sortable && x.Comment == null && x.TypeExtension == null);
    }

    [Fact]
    public async Task A_virtual_tables_hidden_columns_are_not_shown()
    {
        (await DetailAsync("docs")).Columns.Select(static x => x.Name).Should().Equal("body");
    }

    [Fact]
    public async Task The_primary_key_of_a_table_with_a_row_id_is_an_index_the_browser_reads_its_row_key_from()
    {
        CatalogRelationDetail t = await DetailAsync("t");

        t.Constraints.Should().ContainSingle(static x => x.Kind == DatabaseConstraintKind.PrimaryKey).Which.Definition.Should().Be("PRIMARY KEY (\"id\")");
        CatalogIndex primary = t.Indexes.Single(static x => x.IsPrimary);
        primary.KeyColumns.Should().Equal("id");
        primary.Definition.Should().Contain("row id");
        DatabaseObjectAssembler.RowKey(t)!.Columns.Should().Equal("id");

        CatalogRelationDetail pairs = await DetailAsync("pairs");
        pairs.Indexes.Single(static x => x.IsPrimary).KeyColumns.Should().Equal("a", "b");
        pairs.Columns.Single(static x => x.Name == "a").NotNull.Should().BeTrue("a WITHOUT ROWID table's key is NOT NULL by definition");
        DatabaseObjectAssembler.RowKey(pairs)!.Columns.Should().Equal("a", "b");

        (await DetailAsync("loose")).Indexes.Should().NotContain(static x => x.IsPrimary);
        DatabaseObjectAssembler.RowKey(await DetailAsync("loose")).Should().BeNull("no key, so the row id is what a row is walked by");
    }

    [Fact]
    public async Task Indexes_say_what_a_person_wrote_whether_they_are_partial_and_whether_a_key_is_an_expression()
    {
        CatalogRelationDetail loose = await DetailAsync("loose");

        CatalogIndex partial = loose.Indexes.Single(static x => x.Name == "ux_partial");
        (partial.IsUnique, partial.HasPredicate, partial.HasExpressions, partial.IsValid, partial.AccessMethod).Should().Be((true, true, false, true, "btree"));
        partial.Definition.Should().Contain("CREATE UNIQUE INDEX ux_partial");

        CatalogIndex expression = loose.Indexes.Single(static x => x.Name == "ix_expr");
        expression.HasExpressions.Should().BeTrue();
        expression.KeyColumns.Should().ContainSingle().Which.Should().BeNull();

        (await DetailAsync("t")).Indexes.Single(static x => x.Name == "ix_t_x").Scans.Should().BeNull("SQLite keeps no scan counters");
    }

    [Fact]
    public async Task A_unique_constraint_is_a_constraint_and_an_index_of_the_name_sqlite_gave_it()
    {
        using BrowserDatabase own = new();
        using Microsoft.Data.Sqlite.SqliteConnection connection = new(TestDatabase.HostString(own.Path));
        connection.Open();
        TestDatabase.Execute(connection, "CREATE TABLE u (id INTEGER PRIMARY KEY, email TEXT NOT NULL UNIQUE, a TEXT, b TEXT, UNIQUE (a, b))");

        CatalogRelationDetail detail = (await Source.ReadRelationAsync(own.Database, "main", "u", Token))!;

        detail.Constraints.Where(static x => x.Kind == DatabaseConstraintKind.Unique).Select(static x => x.Definition).Should().BeEquivalentTo("UNIQUE (\"email\")", "UNIQUE (\"a\", \"b\")");
        detail.Indexes.Where(static x => x.IsUnique && !x.IsPrimary).Should().HaveCount(2);
        DatabaseObjectAssembler.RowKey(detail)!.Columns.Should().Equal("id");
    }

    [Fact]
    public async Task A_detail_holds_the_triggers_of_its_table_and_the_foreign_keys_of_both_its_ends()
    {
        CatalogRelationDetail t = await DetailAsync("t");
        t.Triggers.Select(static x => x.Name).Should().Equal("trg_t_ai", "trg_t_bu");

        t.ForeignKeys.Items.Should().ContainSingle().Which.Should().Match<CatalogForeignKey>(static x => x.Table == "t" && x.LinkedTable == "o");

        CatalogRelationDetail o = await DetailAsync("o");
        o.ForeignKeys.Items.Select(static x => x.Table).Should().BeEquivalentTo("t", "child_covered", "child_covered", "one_to_one");
        o.Dependencies.Items.Should().BeEmpty();
        o.References.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task A_foreign_key_has_a_synthetic_name_decoded_actions_a_far_end_resolved_to_the_primary_key_and_coverage_by_index()
    {
        CatalogRelationDetail child = await DetailAsync("child_covered");

        CatalogForeignKey covered = child.ForeignKeys.Items.Single(static x => x.Columns.SequenceEqual(["o"]));
        covered.Name.Should().StartWith("fk_child_covered_");
        covered.Validated.Should().BeTrue();
        covered.Period.Should().BeFalse();
        (covered.OnDelete, covered.OnUpdate).Should().Be(("no action", "no action"));
        covered.Covered.Should().BeTrue("ix_child_o leads with the key's column");
        covered.LinkedColumns.Should().Equal("id");

        CatalogForeignKey implicitKey = child.ForeignKeys.Items.Single(static x => x.Columns.SequenceEqual(["q"]));
        implicitKey.LinkedColumns.Should().Equal(["id"], "a key written with no referenced column points at the parent's primary key");
        implicitKey.Covered.Should().BeFalse("nothing indexes q");

        (await DetailAsync("one_to_one")).ForeignKeys.Items.Single(static x => x.Table == "one_to_one").Covered.Should().BeTrue("the table's own INTEGER PRIMARY KEY is the key and SQLite never lists it as an index");
        (await DetailAsync("t")).ForeignKeys.Items.Single().Covered.Should().BeFalse("t.owner has no index");
    }

    [Fact]
    public async Task Foreign_key_actions_are_the_neutral_words()
    {
        using BrowserDatabase own = new();
        using Microsoft.Data.Sqlite.SqliteConnection connection = new(TestDatabase.HostString(own.Path));
        connection.Open();
        TestDatabase.Execute(connection, "CREATE TABLE actions (a INTEGER REFERENCES o (id) ON DELETE CASCADE ON UPDATE SET NULL, b INTEGER REFERENCES o (id) ON DELETE SET DEFAULT ON UPDATE RESTRICT)");

        CatalogRelationDetail detail = (await Source.ReadRelationAsync(own.Database, "main", "actions", Token))!;

        detail.ForeignKeys.Items.Where(static x => x.Table == "actions").Select(static x => (x.OnDelete, x.OnUpdate)).Should()
            .BeEquivalentTo([("cascade", "set null"), ("set default", "restrict")]);
    }

    [Fact]
    public async Task The_physical_foreign_keys_are_every_key_of_the_database_with_both_primary_keys()
    {
        PhysicalForeignKeyRead read = await Source.ReadForeignKeysAsync(database.Database, ["main"], 1000, Token);

        read.Truncated.Should().BeFalse();
        PhysicalForeignKey tToO = read.Keys.Single(static x => x.Table == "t");
        (tToO.Schema, tToO.LinkedSchema, tToO.LinkedTable, tToO.Validated, tToO.Period).Should().Be(("main", "main", "o", true, false));
        tToO.Columns.Should().Equal("owner");
        tToO.LinkedColumns.Should().Equal("id");
        tToO.PrimaryKey.Should().Equal("id");
        tToO.LinkedPrimaryKey.Should().Equal("id");

        PhysicalForeignKeyRead cut = await Source.ReadForeignKeysAsync(database.Database, ["main"], 2, Token);
        (cut.Keys.Count, cut.Truncated).Should().Be((2, true));
        (await Source.ReadForeignKeysAsync(database.Database, ["temp"], 1000, Token)).Keys.Should().BeEmpty();
    }

    // ---------------------------------------------------------------------------------------------------
    // The library's floor
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Below_the_floor_every_catalog_read_fails_with_one_sentence_naming_the_version_and_the_floor()
    {
        SqliteCatalogSource old = new(Settings, null, static _ => "3.36.9");

        Func<Task>[] reads =
        [
            () => old.ReadSchemasAsync(database.Database, Token),
            () => old.ReadAsync(database.Database, ["main"], CatalogParts.Relations, string.Empty, 10, Token),
            () => old.ReadCountsAsync(database.Database, ["main"], [], Token),
            () => old.ReadRelationAsync(database.Database, "main", "o", Token),
            () => old.ReadForeignKeysAsync(database.Database, ["main"], 10, Token),
            () => old.ReadViewDefinitionAsync(database.Database, "main", "v_t", Token),
        ];

        foreach (Func<Task> read in reads)
        {
            SqliteCatalogUnsupportedException failure = (await Assert.ThrowsAsync<SqliteCatalogUnsupportedException>(read));
            failure.Message.Should().Contain("3.36.9").And.Contain("3.37.0");
            SqliteEngine.Instance.IsCatalogFailure(failure).Should().BeTrue("a page renders it rather than throws");
            SqliteEngine.Instance.DescribeCatalogFailure(failure, null).Should().Be(failure.Message);
        }

        (await new SqliteCatalogSource(Settings, null, static _ => "3.37.0").ReadSchemasAsync(database.Database, Token)).Should().ContainSingle("the floor itself reads");
    }

    // ---------------------------------------------------------------------------------------------------
    // What a read leaves behind
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Every_catalog_read_leaves_the_file_byte_identical_and_creates_no_journal_wal_or_shared_memory_file()
    {
        using BrowserDatabase own = new();
        string[] companions = [own.Path + "-wal", own.Path + "-shm", own.Path + "-journal"];
        FileInfo file = new(own.Path);
        (long length, DateTime written) = (file.Length, file.LastWriteTimeUtc);
        IReadOnlyDictionary<string, string> before = TestDatabase.Fingerprint(own.Path);
        companions.Should().OnlyContain(static x => !File.Exists(x));

        SqliteCatalogSource source = Source;
        await source.ReadSchemasAsync(own.Database, Token);
        await source.ReadAsync(own.Database, ["main"], CatalogParts.Listings | CatalogParts.ForeignKeys, string.Empty, 1000, Token);
        await source.ReadCountsAsync(own.Database, ["main"], [], Token);

        foreach (CatalogRelation relation in (await source.ReadAsync(own.Database, ["main"], CatalogParts.Relations, string.Empty, 1000, Token)).Relations.Items)
        {
            await source.ReadRelationAsync(own.Database, "main", relation.Name, Token);
        }

        await source.ReadForeignKeysAsync(own.Database, ["main"], 1000, Token);
        await source.ReadViewDefinitionAsync(own.Database, "main", "v_t", Token);
        await source.ReadTriggerDefinitionAsync(own.Database, "main", "t", "trg_t_ai", Token);

        file.Refresh();
        (file.Length, file.LastWriteTimeUtc).Should().Be((length, written));
        TestDatabase.Fingerprint(own.Path).Should().Equal(before);
        companions.Should().OnlyContain(static x => !File.Exists(x), "a read creates neither a journal, nor a WAL, nor a shared-memory file");
    }
}
