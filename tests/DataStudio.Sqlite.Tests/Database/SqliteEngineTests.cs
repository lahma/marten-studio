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
    [InlineData(5, "database is locked", "The database is busy")]
    [InlineData(6, "database table is locked", "The table is locked")]
    [InlineData(9, "interrupted", "The read timed out")]
    [InlineData(23, "not authorized", "The studio's read guard refused the statement")]
    [InlineData(18, "string or blob too big", "A value is too large to read")]
    [InlineData(11, "database disk image is malformed", "The database file is damaged")]
    [InlineData(26, "file is not a database", "The database file is damaged")]
    [InlineData(14, "unable to open database file", "The database file could not be opened")]
    [InlineData(1, "no such table: t", "The table changed under this page")]
    [InlineData(1, "no such column: zz", "The table changed under this page")]
    [InlineData(1, "no such module: fts9", "The virtual table's module is not built into this SQLite")]
    [InlineData(1, "near \"x\": syntax error", "The read failed")]
    [InlineData(10, "disk I/O error", "The read failed")]
    public void A_failed_reads_headline_is_said_from_the_result_code_the_row_source_described(int code, string message, string title)
    {
        using Microsoft.Extensions.DependencyInjection.ServiceProvider host = Support.SqliteHost.Build();
        SqliteRowSource source = new(Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<DataStudio.Database.Services.Settings.IDatabaseSettings>(host));

        TableRowError described = source.Describe(new SqliteException(message, code), null);

        Engine.FailureTitle(described, rowSecurity: false).Should().Be(title);
        described.Sentence.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void A_timeout_of_the_reader_that_is_no_result_code_is_a_timeout_and_an_unknown_failure_is_a_plain_failure()
    {
        using Microsoft.Extensions.DependencyInjection.ServiceProvider host = Support.SqliteHost.Build();
        SqliteRowSource source = new(Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<DataStudio.Database.Services.Settings.IDatabaseSettings>(host));

        Engine.FailureTitle(source.Describe(new TimeoutException(), null), rowSecurity: false).Should().Be("The read timed out");
        Engine.FailureTitle(source.Describe(new InvalidCastException(), null), rowSecurity: false).Should().Be("The read failed");
    }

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
    public void An_indexs_key_collations_are_read_from_the_pragma_beside_its_columns()
    {
        using Support.BrowserDatabase file = new();
        using SqliteConnection connection = new(Support.TestDatabase.HostString(file.Path));
        connection.Open();

        Support.TestDatabase.Execute(connection, "CREATE TABLE collated (id INTEGER PRIMARY KEY, a TEXT COLLATE NOCASE, b TEXT, c INTEGER)");
        Support.TestDatabase.Execute(connection, "CREATE INDEX ix_collated ON collated (a, b COLLATE RTRIM, c, lower(b))");

        SqliteIndexRow row = SqliteCatalogQueries.ReadIndexes(connection, "collated", withText: false).Single(static x => x.Name == "ix_collated");

        row.KeyColumns.Should().Equal("a", "b", "c", null);
        row.KeyCollations.Should().Equal("NOCASE", "RTRIM", "BINARY", "BINARY");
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
        Engine.DescribeCatalogFailure(new InvalidOperationException("Data Source=C:\\secret\\x.db;Password=hush"), null)
            .Should().Be("InvalidOperationException was thrown", "the words of anything but SQLite and the studio can hold a connection string");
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

    [Theory]
    [InlineData("CREATE INDEX ix ON c (parent_id) WHERE parent_id IS NOT NULL", "parent_id")]
    [InlineData("CREATE INDEX ix ON c (parent_id) WHERE \"parent_id\" NOTNULL", "parent_id")]
    [InlineData("CREATE INDEX ix ON c (parent_id) WHERE (parent_id IS NOT NULL)", "parent_id")]
    [InlineData("CREATE INDEX ix ON c (parent_id) WHERE parent_id NOT NULL", "parent_id")]
    [InlineData("create unique index if not exists main.ix on c (parent_id, b) where parent_id is not null and b notnull", "parent_id,b")]
    [InlineData("CREATE INDEX ix ON c (a, b) WHERE (a IS NOT NULL AND (b IS NOT NULL)) AND a IS NOT NULL", "a,b")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE [A] IS NOT NULL AND `a` NOTNULL -- a note", "A")]
    [InlineData("CREATE INDEX ix ON c (\"odd ( name\") WHERE \"odd ( name\" IS NOT NULL", "odd ( name")]
    [InlineData("CREATE INDEX ix ON c (a COLLATE NOCASE, lower(b)) WHERE a IS NOT NULL", "a")]
    public void A_partial_indexs_IS_NOT_NULL_terms_are_read_from_its_text(string sql, string expected) =>
        SqliteDdl.NotNullPredicateColumns(sql).Should().Equal(expected.Split(','));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("CREATE INDEX ix ON c (a)")]
    [InlineData("CREATE TABLE t (a)")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE a IS NOT NULL OR x = 1")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE a IS NOT NULL AND x = 1")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE NOT (a IS NULL)")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE NOT a IS NULL")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE a IS NULL")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE c.a IS NOT NULL")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE lower(a) IS NOT NULL")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE a > 0")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE a = 0")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE a IS NOT NULL x")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE a IS NOT NULL;")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE (a IS NOT NULL")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE a IS NOT NULL)")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE a IS NOT NULL AND")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE NOT NULL")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE a IS NOT")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE ()")]
    [InlineData("CREATE INDEX ix ON c (a")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE flag")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE 'a' IS NOT NULL")]
    [InlineData("CREATE INDEX ix ON c (a) WHERE 'a' NOTNULL")]
    [InlineData("CREATE INDEX ix ON c (a, b) WHERE a IS NOT NULL AND 'b' NOT NULL")]
    public void Any_other_predicate_or_text_is_none(string? sql) => SqliteDdl.NotNullPredicateColumns(sql).Should().BeNull();

    [Fact]
    public void Predicate_groups_nested_beyond_the_bound_are_none()
    {
        string deep = "CREATE INDEX ix ON c (a) WHERE " + new string('(', 100) + "a IS NOT NULL" + new string(')', 100);

        SqliteDdl.NotNullPredicateColumns(deep).Should().BeNull();
    }

    [Fact]
    public void Autoincrement_is_a_word_of_the_text_and_not_one_inside_a_string_or_a_comment()
    {
        SqliteDdl.IsAutoincrement("CREATE TABLE t (id INTEGER PRIMARY KEY AUTOINCREMENT)").Should().BeTrue();
        SqliteDdl.IsAutoincrement("CREATE TABLE t (id INTEGER PRIMARY KEY)").Should().BeFalse();
        SqliteDdl.IsAutoincrement("CREATE TABLE t (id INTEGER PRIMARY KEY, note TEXT DEFAULT 'AUTOINCREMENT') -- AUTOINCREMENT").Should().BeFalse();
        SqliteDdl.IsAutoincrement(null).Should().BeFalse();
    }
}

/// <summary>How a SQLite value travels as the text a key is carried in, with its storage class, and is bound back as that class (<see cref="SqliteValues" />).</summary>
public class SqliteValuesTests
{
    [Theory]
    [InlineData("i:5", typeof(long))]
    [InlineData("i:-5", typeof(long))]
    [InlineData("i:9223372036854775807", typeof(long))]
    [InlineData("r:2.5", typeof(double))]
    [InlineData("r:5", typeof(double))]
    [InlineData("r:1E+300", typeof(double))]
    [InlineData("t:5", typeof(string))]
    [InlineData("t:", typeof(string))]
    [InlineData("t:x'00ff'", typeof(string))]
    [InlineData("t:i:5", typeof(string))]
    [InlineData("b:00FF10", typeof(byte[]))]
    [InlineData("b:", typeof(byte[]))]
    [InlineData("n:", typeof(DBNull))]
    public void A_key_is_bound_as_the_class_it_carries_never_as_what_its_value_looks_like(string key, Type expected)
    {
        SqliteValues.IsKey(key).Should().BeTrue();
        SqliteValues.Bind(key).Should().BeOfType(expected);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("x'00ff'")]
    [InlineData("")]
    [InlineData("i")]
    [InlineData("i:")]
    [InlineData("i:five")]
    [InlineData("i:9223372036854775808")]
    [InlineData("r:abc")]
    [InlineData("b:0")]
    [InlineData("b:0G")]
    [InlineData("n:x")]
    [InlineData("z:1")]
    public void A_value_that_is_no_key_is_refused_and_never_bound(string key)
    {
        SqliteValues.IsKey(key).Should().BeFalse();
        Action bind = () => SqliteValues.Bind(key);
        bind.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_key_is_written_from_a_value_and_read_back_as_the_same_value()
    {
        SqliteValues.Bind(SqliteValues.Integer(long.MinValue)).Should().Be(long.MinValue);
        SqliteValues.Bind(SqliteValues.Real(0.1 + 0.2)).Should().Be(0.1 + 0.2, "SQLite's own text keeps 15 digits; the key keeps them all");
        SqliteValues.Bind(SqliteValues.Real(5.0)).Should().Be(5.0);
        SqliteValues.Bind(SqliteValues.Real(-0.0)).Should().Be(-0.0);
        SqliteValues.Bind(SqliteValues.Text("it's \"x\"")).Should().Be("it's \"x\"");
        ((byte[]) SqliteValues.Bind(SqliteValues.Blob([0x00, 0xFF, 0x10]))).Should().Equal(0x00, 0xFF, 0x10);
        SqliteValues.Bind(SqliteValues.NullKey).Should().BeOfType<DBNull>();
    }

    [Theory]
    [InlineData("i:5", "5")]
    [InlineData("r:2.5", "2.5")]
    [InlineData("t:hello", "hello")]
    [InlineData("t:5", "5")]
    [InlineData("b:00FF", "x'00FF'")]
    [InlineData("n:", "NULL")]
    [InlineData("junk", "junk")]
    public void A_key_reads_to_a_visitor_as_its_value_without_its_class(string key, string shown) => SqliteValues.Present(key).Should().Be(shown);

    [Theory]
    [InlineData("5", false, typeof(long))]
    [InlineData("-5", false, typeof(long))]
    [InlineData("2.5", false, typeof(double))]
    [InlineData("1e5", false, typeof(double))]
    [InlineData("5", true, typeof(string))]
    [InlineData("2.5", true, typeof(string))]
    [InlineData("007", false, typeof(long))]
    [InlineData("hello", false, typeof(string))]
    [InlineData("NaN", false, typeof(string))]
    [InlineData("", false, typeof(string))]
    [InlineData("x'00FF'", false, typeof(byte[]))]
    [InlineData("x'00FF'", true, typeof(string))]
    public void A_filter_value_binds_by_what_the_grammar_parsed_a_quoted_value_is_a_text_and_an_unquoted_one_a_number_or_a_blob_where_it_reads_as_one(string value, bool quoted, Type expected) =>
        SqliteValues.BindFilter(value, quoted).Should().BeOfType(expected);

    [Fact]
    public void A_text_that_would_read_as_a_number_or_a_blob_in_a_filter_is_known()
    {
        SqliteValues.ReadsAsNumberOrBlob("5").Should().BeTrue();
        SqliteValues.ReadsAsNumberOrBlob("2.5").Should().BeTrue();
        SqliteValues.ReadsAsNumberOrBlob("x'00FF'").Should().BeTrue();
        SqliteValues.ReadsAsNumberOrBlob("hello").Should().BeFalse();
        SqliteValues.ReadsAsNumberOrBlob("").Should().BeFalse();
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
    public void A_partial_index_on_IS_NOT_NULL_of_the_keys_columns_covers_it_and_any_other_does_not()
    {
        // #177: the lookup's equality never matches a NULL, so SQLite uses the index (3.40.1: EXPLAIN DELETE opens it).
        CoveringIndexColumns onKey = new(["a"], true, true, ["A"]);

        ForeignKeyNameCoverage.IsCovered(["a"], [onKey]).Should().BeTrue("names compare ignoring case");
        ForeignKeyNameCoverage.IsServed(["a"], [onKey]).Should().BeTrue();
        ForeignKeyNameCoverage.IsCovered(["a", "b"], [new(["a", "b"], true, true, ["a", "b"])]).Should().BeTrue();
        ForeignKeyNameCoverage.IsCovered(["a", "b"], [new(["a", "b"], true, true, ["b"])]).Should().BeTrue("a predicate on some of the key's columns is implied by the lookup");
        ForeignKeyNameCoverage.IsCovered(["a"], [new(["a"], true, true, ["other"])]).Should().BeFalse("a column outside the key: the lookup says nothing of it");
        ForeignKeyNameCoverage.IsCovered(["a"], [new(["a"], true, true, ["a", "other"])]).Should().BeFalse();
        ForeignKeyNameCoverage.IsCovered(["a"], [new(["a"], true, true, [])]).Should().BeFalse();
        ForeignKeyNameCoverage.IsCovered(["a"], [new(["a"], true, true)]).Should().BeFalse("a predicate that was not understood");
        ForeignKeyNameCoverage.IsServed(["a", "b"], [new(["a"], true, true, ["b"])]).Should().BeTrue("it leads with one of the key's columns and is usable against the whole key");
        ForeignKeyNameCoverage.IsServed(["a", "b"], [new(["a"], true, true, ["z"])]).Should().BeFalse();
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
