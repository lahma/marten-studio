using DataStudio.Marten.Tests.Conventions;
using DataStudio.Sqlite.Services.Sqlite;

using Microsoft.Data.Sqlite;

namespace DataStudio.Sqlite.Tests.Conventions;

/// <summary>
/// Every sentence the SQLite module's words hold, in one baseline (D49), so that a change of wording is read as a diff - the words the shared studio says in this module's name
/// (<c>SqliteText</c>, a <c>DatabaseText</c>) and the sentences the module says itself (<c>SqliteWords</c>) - and that none of them names another module's product or driver.
/// </summary>
public class SqliteWordsTests
{
    private static readonly string[] OtherProducts = ["Postgres", "PostgreSQL", "Npgsql", "Marten", "Kafka", "Wolverine", "Fisher", "JasperFx", "Weasel"];

    [Fact]
    public void The_SQLite_modules_words_are_pinned() =>
        Baseline.Verify("Verify/WordsTests_DataStudioSqlite.txt", Snapshot());

    [Fact]
    public void No_sentence_names_another_modules_product_or_driver()
    {
        string snapshot = Snapshot();

        snapshot.Should().Contain("[OptionsTypeName]", "an empty snapshot would pass for the wrong reason");

        foreach (string product in OtherProducts)
        {
            snapshot.Should().NotContainEquivalentOf(product, "the SQLite module's words are its own (D49)");
        }
    }

    [Fact]
    public void The_code_a_failed_read_carries_is_called_by_SQLites_own_words_and_the_explain_button_plans_with_EXPLAIN_QUERY_PLAN()
    {
        SqliteText.Instance.FailureCodeTitle.Should().Be("SQLite result code").And.NotContain("SQLSTATE");
        SqliteText.Instance.FailureCode(new SqliteException("no such table: salaries", 1)).Should().Be("SQLite error 1");
        SqliteText.Instance.ExplainTitle.Should().Contain("EXPLAIN QUERY PLAN").And.NotContain("FORMAT JSON");
    }

    private static string Snapshot()
    {
        string text = WordsSnapshot.OfInstance(SqliteText.Instance, new Dictionary<string, object?[][]>(StringComparer.Ordinal)
        {
            ["EveryCapabilityOff"] = [["SqliteOptions.ReadOnly"], ["DataStudioOptions.ReadOnly"]],
            ["BrowseReadOnlyDenial"] = [["SqliteOptions.ReadOnly"], ["DataStudioOptions.ReadOnly"]],
            ["DefinitionReadOnlyDenial"] = [["SqliteOptions.ReadOnly"], ["DataStudioOptions.ReadOnly"]],
            ["ScopePolicyRefused"] = [[null]],
            ["WritePolicyRefused"] = [["Example", null]],
            ["DefinitionWritePolicyDenialFor"] = [["ViewDefinitions"], ["BrowseDatabase"], ["ViewDefinitions and BrowseDatabase"]],
            ["CapabilityOption"] = [["Example"]],
            ["NoSelectPrivilegeForRole"] = [["example_role"]],
            ["SequenceNoPrivilegeForRole"] = [["example_role"]],
            ["ScopeReadRefused"] = [["14"]],
            ["RelationshipsReadRefusedWithheld"] = [["14"]],
            ["OptionName"] = [["Example"]],
            ["HostRefusedRead"] = [["14"]],
            ["HostRefusedReadCode"] = [["14"]],
            ["ForeignTableRowsDenial"] = [["fdw_server"], [null]],
            ["PartitionedPagingNote"] = [["rowid"]],
        });

        return text + "\n# SqliteWords (what the module says itself)\n\n" + WordsSnapshot.OfStatic(typeof(SqliteWords));
    }
}
