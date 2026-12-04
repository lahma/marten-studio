using Microsoft.Data.Sqlite;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>What SQLite says about itself to the kit (<see cref="SqliteEngine" />): its own schema, its names, its row id and what its failures say.</summary>
public class SqliteEngineTests
{
    private static readonly SqliteEngine Engine = SqliteEngine.Instance;

    private static CatalogRelation Table(DatabaseObjectKind kind = DatabaseObjectKind.Table, RelationStorage? storage = null) =>
        new(null, "main", "t", kind, null, 0, false, true, false, true, 0, null, null, true, Storage: storage);

    [Theory]
    [InlineData("temp", true)]
    [InlineData("TEMP", true)]
    [InlineData("main", false)]
    [InlineData("other", false)]
    public void The_engines_system_schema_is_the_descriptors_one_function(string schema, bool system)
    {
        Engine.IsSystemSchema(schema).Should().Be(system);
        SqliteDescriptor.Instance.IsSystemSchema!(schema).Should().Be(system, "one source of truth, so the two cannot disagree");
    }

    [Fact]
    public void There_is_no_reading_role_so_no_sentence_ever_names_one()
    {
        Engine.ReadIdentity.Should().BeEmpty("the kit passes a role only when the engine has an identity, so the role-named sentences are unreachable here");
    }

    [Fact]
    public void A_table_with_a_row_id_is_located_by_it_and_nothing_else_is()
    {
        RelationStorage withRowId = new(HasRowId: true, Strict: false, VirtualModule: null, ShadowOf: null, Internal: false);

        RowLocator locator = Engine.LocatorFor(Table(storage: withRowId))!;

        locator.Name.Should().Be("rowid");
        locator.Name.Should().Be(Engine.LocatorName, "one name for the locator, so a cell's key is the one the plan looks for");
        locator.Stable.Should().BeFalse();
        locator.Note.Should().Contain("VACUUM");

        Engine.LocatorFor(Table(storage: withRowId with { HasRowId = false })).Should().BeNull("WITHOUT ROWID, a virtual table and a table whose rowid is shadowed");
        Engine.LocatorFor(Table(DatabaseObjectKind.View, withRowId)).Should().BeNull();
        Engine.LocatorFor(Table(storage: null)).Should().BeNull();
    }

    [Theory]
    [InlineData("t", true)]
    [InlineData("with space", true)]
    [InlineData("it's", true)]
    [InlineData("a\"b", false)]
    [InlineData("a\0b", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_name_is_quotable_when_it_can_be_written_in_double_quotes_safely(string? name, bool quotable) =>
        Engine.IsQuotable(name).Should().Be(quotable);

    [Fact]
    public void A_failure_of_the_catalog_is_one_the_page_renders_and_a_cancellation_is_not()
    {
        Engine.IsCatalogFailure(new SqliteException("x", 1)).Should().BeTrue();
        Engine.IsCatalogFailure(new InvalidOperationException()).Should().BeTrue();
        Engine.IsCatalogFailure(new TimeoutException()).Should().BeTrue();
        Engine.IsCatalogFailure(new OperationCanceledException()).Should().BeFalse();
        Engine.IsCatalogFailure(new ArgumentException()).Should().BeFalse();
    }

    [Fact]
    public void A_failure_is_said_by_its_result_code_and_never_by_sqlites_own_words()
    {
        SqliteException refused = new("SQLite Error 14: 'unable to open database file C:\\secret\\dir\\x.db'.", 14, 14);

        string said = Engine.DescribeCatalogFailure(refused, new HashSet<string>());

        said.Should().Contain("SQLITE_CANTOPEN").And.NotContain("secret").And.NotContain("x.db");
        Engine.DescribeEngineFailure(refused).Should().Contain("SQLITE_CANTOPEN").And.NotContain("secret");
        Engine.DescribeEngineFailure(new InvalidOperationException("x")).Should().BeNull();

        Engine.DescribeCatalogFailure(new StudioSourceTimeoutException("stopped within 30 s", new OperationCanceledException()), null).Should().Be("stopped within 30 s");
        Engine.DescribeCatalogFailure(new InvalidOperationException("line one\nline two"), null).Should().NotContain("\n");
    }

    [Fact]
    public void A_failure_to_resolve_a_scope_is_a_refusal_with_its_code_or_a_database_that_could_not_be_opened()
    {
        Engine.ClassifyScopeFailure(new SqliteException("x", 5, 5)).Should().Be(new DatabaseEngineFailureInfo(DatabaseEngineFailure.Refused, "SQLITE_BUSY"));
        Engine.ClassifyScopeFailure(new SqliteException("x", 14, 14)).Kind.Should().Be(DatabaseEngineFailure.Unreachable);
        Engine.ClassifyScopeFailure(new SqliteException("x", 26, 26)).Kind.Should().Be(DatabaseEngineFailure.Unreachable);
        Engine.ClassifyScopeFailure(new InvalidOperationException()).Should().Be(DatabaseEngineFailureInfo.Other);
    }

    [Fact]
    public void A_message_is_masked_through_the_withheld_schemas_and_left_alone_when_there_are_none()
    {
        Engine.RedactMessage("no such table: main.t", new HashSet<string>()).Should().Be("no such table: main.t");
        Engine.RedactMessage(null, new HashSet<string> { "main" }).Should().BeNull();
        Engine.RedactMessage("no such table: secret.t", new HashSet<string> { "secret" }).Should().NotContain("secret");
    }

    [Fact]
    public void The_result_codes_have_their_names()
    {
        SqliteResultCodes.Name(5, 5).Should().Be("SQLITE_BUSY");
        SqliteResultCodes.Name(5, 261).Should().Be("SQLITE_BUSY_RECOVERY");
        SqliteResultCodes.Name(6, 6).Should().Be("SQLITE_LOCKED");
        SqliteResultCodes.Name(9, 9).Should().Be("SQLITE_INTERRUPT");
        SqliteResultCodes.Name(23, 23).Should().Be("SQLITE_AUTH");
        SqliteResultCodes.Name(404, 404).Should().Be("SQLITE_404");
    }
}

/// <summary>What the SQLite module reads of the text SQLite keeps of an object, and how a value travels as the text a key is carried in.</summary>
public class SqliteDdlTests
{
    [Theory]
    [InlineData("CREATE TRIGGER trg AFTER INSERT ON t BEGIN SELECT 1; END", "AFTER", "INSERT")]
    [InlineData("CREATE TRIGGER trg BEFORE UPDATE OF x, y ON t BEGIN SELECT 1; END", "BEFORE", "UPDATE")]
    [InlineData("create trigger trg instead of delete on v begin select 1; end", "INSTEAD OF", "DELETE")]
    [InlineData("CREATE TRIGGER trg DELETE ON t BEGIN SELECT 1; END", "BEFORE", "DELETE")]
    [InlineData("CREATE TEMP TRIGGER IF NOT EXISTS main.\"my trg\" AFTER UPDATE ON t BEGIN SELECT 1; END", "AFTER", "UPDATE")]
    [InlineData("CREATE /* a comment */ TRIGGER -- another\n [odd name] AFTER INSERT ON t BEGIN SELECT 1; END", "AFTER", "INSERT")]
    public void A_triggers_timing_and_event_are_read_from_its_header(string sql, string timing, string action)
    {
        SqliteTriggerHeader header = SqliteDdl.TriggerHeader(sql)!;

        header.Timing.Should().Be(timing);
        header.Events.Should().Equal(action);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("CREATE TABLE t (a)")]
    [InlineData("CREATE TRIGGER trg AFTER TRUNCATE ON t BEGIN SELECT 1; END")]
    public void Text_that_is_not_a_trigger_header_is_none(string? sql) => SqliteDdl.TriggerHeader(sql).Should().BeNull();

    [Theory]
    [InlineData("CREATE VIRTUAL TABLE docs USING fts5(body)", "fts5")]
    [InlineData("CREATE VIRTUAL TABLE IF NOT EXISTS \"docs\" USING FTS5 (body)", "FTS5")]
    [InlineData("create virtual table r using rtree(id, minx, maxx)", "rtree")]
    public void A_virtual_tables_module_is_the_word_after_using_as_it_was_written(string sql, string module) =>
        SqliteDdl.VirtualModule(sql).Should().Be(module);

    [Theory]
    [InlineData("CREATE TABLE t (a)")]
    [InlineData("CREATE VIRTUAL TABLE docs")]
    [InlineData(null)]
    public void Text_that_is_not_a_virtual_table_has_no_module(string? sql) => SqliteDdl.VirtualModule(sql).Should().BeNull();

    [Fact]
    public void Autoincrement_is_a_word_of_the_text_and_not_one_inside_a_string_or_a_comment()
    {
        SqliteDdl.IsAutoincrement("CREATE TABLE t (id INTEGER PRIMARY KEY AUTOINCREMENT)").Should().BeTrue();
        SqliteDdl.IsAutoincrement("CREATE TABLE t (id INTEGER PRIMARY KEY)").Should().BeFalse();
        SqliteDdl.IsAutoincrement("CREATE TABLE t (id INTEGER PRIMARY KEY, note TEXT DEFAULT 'AUTOINCREMENT') -- AUTOINCREMENT").Should().BeFalse();
        SqliteDdl.IsAutoincrement(null).Should().BeFalse();
    }
}

/// <summary>How a SQLite value travels as text and is bound back as what it was (<see cref="SqliteValues" />).</summary>
public class SqliteValuesTests
{
    [Theory]
    [InlineData("5", typeof(long))]
    [InlineData("-5", typeof(long))]
    [InlineData("9223372036854775807", typeof(long))]
    [InlineData("2.5", typeof(double))]
    [InlineData("-0.125", typeof(double))]
    [InlineData("007", typeof(string))]
    [InlineData("5.0", typeof(string))]
    [InlineData("1e5", typeof(string))]
    [InlineData("+5", typeof(string))]
    [InlineData("5 ", typeof(string))]
    [InlineData("9223372036854775808", typeof(string))]
    [InlineData("NaN", typeof(string))]
    [InlineData("", typeof(string))]
    [InlineData("hello", typeof(string))]
    [InlineData("x'00FF'", typeof(byte[]))]
    [InlineData("X'00ff'", typeof(byte[]))]
    [InlineData("x''", typeof(byte[]))]
    public void A_text_is_bound_as_the_number_the_blob_or_the_string_it_was_read_as(string text, Type expected) =>
        SqliteValues.Bind(text).Should().BeOfType(expected);

    [Fact]
    public void A_blobs_bytes_are_those_of_its_hex()
    {
        ((byte[]) SqliteValues.Bind("x'00FF10'")).Should().Equal(0x00, 0xFF, 0x10);
        SqliteValues.TryBlob("x'0'", out _).Should().BeFalse("an odd number of hex digits is no blob");
        SqliteValues.TryBlob("x'0G'", out _).Should().BeFalse();
    }
}

/// <summary>The name-based coverage rule of a foreign key, the core's twin of the Postgres engine's attribute-number one.</summary>
public class ForeignKeyNameCoverageTests
{
    private static CoveringIndexColumns Index(string?[] columns, bool valid = true, bool partial = false) => new(columns, valid, partial);

    [Fact]
    public void An_index_that_leads_with_every_column_in_any_order_covers_the_key()
    {
        ForeignKeyNameCoverage.IsCovered(["a", "b"], [Index(["a", "b"])]).Should().BeTrue();
        ForeignKeyNameCoverage.IsCovered(["a", "b"], [Index(["b", "a", "c"])]).Should().BeTrue();
        ForeignKeyNameCoverage.IsCovered(["A"], [Index(["a"])]).Should().BeTrue("SQLite compares names ignoring case");
        ForeignKeyNameCoverage.IsCovered([], []).Should().BeTrue("a key with no columns needs nothing");
    }

    [Fact]
    public void An_index_on_a_prefix_an_expression_a_partial_or_an_invalid_one_does_not_cover_it()
    {
        ForeignKeyNameCoverage.IsCovered(["a", "b"], [Index(["a"])]).Should().BeFalse();
        ForeignKeyNameCoverage.IsCovered(["a", "b"], [Index(["a", "c", "b"])]).Should().BeFalse();
        ForeignKeyNameCoverage.IsCovered(["a"], [Index([null, "a"])]).Should().BeFalse("an expression leads");
        ForeignKeyNameCoverage.IsCovered(["a"], [Index(["a"], partial: true)]).Should().BeFalse();
        ForeignKeyNameCoverage.IsCovered(["a"], [Index(["a"], valid: false)]).Should().BeFalse();
        ForeignKeyNameCoverage.IsCovered(["a"], []).Should().BeFalse();
    }

    [Fact]
    public void A_key_is_served_when_an_index_covers_it_or_leads_with_one_of_its_columns_and_not_otherwise()
    {
        ForeignKeyNameCoverage.IsServed(["a", "b"], [Index(["a", "b"])]).Should().BeTrue();
        ForeignKeyNameCoverage.IsServed(["a", "b"], [Index(["b", "z"])]).Should().BeTrue("it narrows the lookup, so the badge's no index covers would not be true of it");
        ForeignKeyNameCoverage.IsServed(["a", "b"], [Index(["z", "a"])]).Should().BeFalse();
        ForeignKeyNameCoverage.IsServed(["a"], [Index(["a"], partial: true)]).Should().BeFalse();
        ForeignKeyNameCoverage.IsServed(["a"], []).Should().BeFalse();
    }
}
