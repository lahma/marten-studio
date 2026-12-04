using DataStudio.Sqlite.Internal.Sql;

namespace DataStudio.Sqlite.Tests.Guard;

/// <summary>D52's allowlist, as a pure decision: every action code and pragma the packet names, and the ones it does not.</summary>
public class SqliteAuthorizerTests
{
    // sqlite3.h action codes
    private const int CreateIndex = 1;
    private const int CreateTable = 2;
    private const int CreateTempTable = 4;
    private const int Delete = 9;
    private const int DropTable = 11;
    private const int Insert = 18;
    private const int Pragma = 19;
    private const int Read = 20;
    private const int Select = 21;
    private const int Transaction = 22;
    private const int Update = 23;
    private const int Attach = 24;
    private const int Detach = 25;
    private const int AlterTable = 26;
    private const int Reindex = 27;
    private const int Analyze = 28;
    private const int CreateVtable = 29;
    private const int DropVtable = 30;
    private const int Function = 31;
    private const int Savepoint = 32;
    private const int Recursive = 33;

    [Theory]
    [InlineData(Select)]
    [InlineData(Read)]
    [InlineData(Recursive)]
    [InlineData(Transaction)]
    [InlineData(Savepoint)]
    public void The_actions_of_a_read_are_allowed(int action) =>
        SqliteAuthorizer.Allows(action, "t", "x").Should().BeTrue();

    [Theory]
    [InlineData(CreateIndex)]
    [InlineData(CreateTable)]
    [InlineData(CreateTempTable)]
    [InlineData(Delete)]
    [InlineData(DropTable)]
    [InlineData(Insert)]
    [InlineData(Update)]
    [InlineData(Attach)]
    [InlineData(Detach)]
    [InlineData(AlterTable)]
    [InlineData(Reindex)]
    [InlineData(Analyze)]
    [InlineData(CreateVtable)]
    [InlineData(DropVtable)]
    [InlineData(0)]
    [InlineData(34)]
    [InlineData(999)]
    [InlineData(-1)]
    public void Every_other_action_and_every_code_it_does_not_know_is_denied(int action) =>
        SqliteAuthorizer.Allows(action, "t", null).Should().BeFalse();

    [Theory]
    [InlineData("upper", true)]
    [InlineData("json_extract", true)]
    [InlineData("load_extension", false)]
    [InlineData("LOAD_EXTENSION", false)]
    [InlineData("Fts3_Tokenizer", false)]
    public void A_function_is_allowed_except_the_two_that_load_code(string name, bool allowed) =>
        SqliteAuthorizer.Allows(Function, null, name).Should().Be(allowed);

    [Theory]
    [InlineData("table_info", "t", true)]
    [InlineData("TABLE_XINFO", "t", true)]
    [InlineData("table_list", null, true)]
    [InlineData("index_list", "t", true)]
    [InlineData("index_info", "i", true)]
    [InlineData("index_xinfo", "i", true)]
    [InlineData("foreign_key_list", "t", true)]
    [InlineData("foreign_key_check", null, true)]
    [InlineData("quick_check", null, true)]
    [InlineData("integrity_check", "10", true)]
    public void A_pragma_that_describes_an_object_is_allowed_with_or_without_an_argument(string name, string? argument, bool allowed) =>
        SqliteAuthorizer.Allows(Pragma, name, argument).Should().Be(allowed);

    [Theory]
    [InlineData("journal_mode")]
    [InlineData("page_count")]
    [InlineData("page_size")]
    [InlineData("freelist_count")]
    [InlineData("user_version")]
    [InlineData("USER_VERSION")]
    [InlineData("application_id")]
    [InlineData("schema_version")]
    [InlineData("data_version")]
    [InlineData("synchronous")]
    [InlineData("foreign_keys")]
    [InlineData("busy_timeout")]
    [InlineData("compile_options")]
    [InlineData("database_list")]
    [InlineData("wal_autocheckpoint")]
    [InlineData("query_only")]
    [InlineData("mmap_size")]
    [InlineData("auto_vacuum")]
    [InlineData("cache_size")]
    [InlineData("encoding")]
    [InlineData("temp_store")]
    [InlineData("max_page_count")]
    [InlineData("function_list")]
    [InlineData("module_list")]
    [InlineData("pragma_list")]
    [InlineData("collation_list")]
    [InlineData("recursive_triggers")]
    [InlineData("automatic_index")]
    [InlineData("secure_delete")]
    [InlineData("cell_size_check")]
    [InlineData("trusted_schema")]
    public void A_pragma_that_reads_a_setting_is_allowed_only_without_an_argument(string name)
    {
        SqliteAuthorizer.Allows(Pragma, name, null).Should().BeTrue();
        SqliteAuthorizer.Allows(Pragma, name, "0").Should().BeFalse("with an argument it assigns the setting");
    }

    [Theory]
    [InlineData("optimize", null)]
    [InlineData("incremental_vacuum", null)]
    [InlineData("wal_checkpoint", null)]
    [InlineData("wal_checkpoint", "truncate")]
    [InlineData("shrink_memory", null)]
    [InlineData("writable_schema", null)]
    [InlineData("key", null)]
    [InlineData("a_pragma_sqlite_adds_later", null)]
    [InlineData("", null)]
    public void Every_other_pragma_is_denied_even_with_no_argument_because_some_write_without_one(string name, string? argument) =>
        SqliteAuthorizer.Allows(Pragma, name, argument).Should().BeFalse();

    [Fact]
    public void A_pragma_with_no_name_is_denied() =>
        SqliteAuthorizer.Allows(Pragma, null, null).Should().BeFalse();

    [Fact]
    public void The_delegate_answers_ok_or_deny()
    {
        SqliteAuthorizer.Authorize(null, Select, null, null, "main", null).Should().Be(SqliteAuthorizer.Ok);
        SqliteAuthorizer.Authorize(null, Insert, "t", null, "main", null).Should().Be(SqliteAuthorizer.Deny);
    }
}
