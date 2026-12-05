using DataStudio.Fisher.Services;
using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Fisher.Tests.Conventions;

/// <summary>
/// Every sentence the Fisher module's words hold, in one baseline (D49), so that a change of wording is read as a diff - the words the shared studio says in this module's name
/// (<c>FisherText</c>, a <c>DatabaseText</c>) - and that none of them names another module's product or driver.
/// </summary>
public class FisherWordsTests
{
    private static readonly string[] OtherProducts = ["Postgres", "PostgreSQL", "Npgsql", "Marten", "Kafka", "Wolverine", "JasperFx", "Weasel"];

    [Fact]
    public Task The_Fisher_modules_words_are_pinned() =>
        Verify(Snapshot(), extension: "txt")
            .UseDirectory("../Verify")
            .UseFileName("WordsTests_DataStudioFisher");

    [Fact]
    public void No_sentence_names_another_modules_product_or_driver()
    {
        string snapshot = Snapshot();

        snapshot.Should().Contain("[OptionsTypeName]", "an empty snapshot would pass for the wrong reason");

        foreach (string product in OtherProducts)
        {
            snapshot.Should().NotContainEquivalentOf(product, "the Fisher module's words are its own (D49)");
        }
    }

    [Fact]
    public void Every_sentence_that_names_an_option_names_the_Fisher_options_and_none_the_SQLite_ones()
    {
        string snapshot = Snapshot();

        snapshot.Should().Contain("FisherOptions.Capabilities.BrowseDatabase").And.Contain("FisherOptions.StoreAuthorizationPolicy");
        snapshot.Should().NotContain("SqliteOptions").And.NotContain("SourceAuthorizationPolicy");
    }

    private static string Snapshot() =>
        WordsSnapshot.OfInstance(FisherText.Instance, new Dictionary<string, object?[][]>(StringComparer.Ordinal)
        {
            ["EveryCapabilityOff"] = [["FisherOptions.ReadOnly"], ["DataStudioOptions.ReadOnly"]],
            ["BrowseReadOnlyDenial"] = [["FisherOptions.ReadOnly"], ["DataStudioOptions.ReadOnly"]],
            ["DefinitionReadOnlyDenial"] = [["FisherOptions.ReadOnly"], ["DataStudioOptions.ReadOnly"]],
            ["ScopePolicyRefused"] = [[null]],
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
}
