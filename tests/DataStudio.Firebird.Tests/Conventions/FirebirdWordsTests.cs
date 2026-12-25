using DataStudio.Marten.Tests.Conventions;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Tests.Conventions;

/// <summary>
/// Every sentence the Firebird module's words hold, in one baseline (D49), so that a change of wording is read as a diff - the words the shared studio says in this module's name
/// (<c>FirebirdText</c>, a <c>DatabaseText</c>) and the sentences the module says itself (<c>FirebirdWords</c>) - and that none of them names another module's product or driver.
/// </summary>
public class FirebirdWordsTests
{
    private static readonly string[] OtherProducts = ["Postgres", "PostgreSQL", "Npgsql", "SQLite", "Marten", "Kafka", "Wolverine", "Fisher", "JasperFx", "Weasel"];

    [Fact]
    public void The_Firebird_modules_words_are_pinned() =>
        Baseline.Verify("Verify/WordsTests_DataStudioFirebird.txt", Snapshot());

    [Fact]
    public void No_sentence_names_another_modules_product_or_driver()
    {
        string snapshot = Snapshot();

        snapshot.Should().Contain("[OptionsTypeName]", "an empty snapshot would pass for the wrong reason");

        foreach (string product in OtherProducts)
        {
            snapshot.Should().NotContainEquivalentOf(product, "the Firebird module's words are its own (D49)");
        }
    }

    [Fact]
    public void The_code_a_failed_read_carries_is_the_SQLSTATE_and_the_explain_button_runs_nothing()
    {
        FirebirdText.Instance.FailureCodeTitle.Should().Be("SQLSTATE");
        FirebirdText.Instance.ExplainTitle.Should().Contain("Nothing runs");
    }

    private static string Snapshot()
    {
        string text = WordsSnapshot.OfInstance(FirebirdText.Instance, new Dictionary<string, object?[][]>(StringComparer.Ordinal)
        {
            ["EveryCapabilityOff"] = [["FirebirdOptions.ReadOnly"], ["DataStudioOptions.ReadOnly"]],
            ["BrowseReadOnlyDenial"] = [["FirebirdOptions.ReadOnly"], ["DataStudioOptions.ReadOnly"]],
            ["DefinitionReadOnlyDenial"] = [["FirebirdOptions.ReadOnly"], ["DataStudioOptions.ReadOnly"]],
            ["ActivityReadOnlyDenial"] = [["FirebirdOptions.ReadOnly"], ["DataStudioOptions.ReadOnly"]],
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
            ["PartitionedPagingNote"] = [["rdb$db_key"]],
        });

        return text + "\n# FirebirdWords (what the module says itself)\n\n" + WordsSnapshot.OfStatic(typeof(FirebirdWords));
    }
}
