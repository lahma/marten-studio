using DataStudio.Marten.Services;
using DataStudio.Postgres.Services.Postgres;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// Every sentence the Marten module's words hold, in one baseline (v2 step 6), so that a change of wording is read as a diff. The Postgres
/// module's sentences are pinned the same way in its own suite and Kafka's in its own; <c>WordsTests</c> is the one name all three share.
/// </summary>
public class WordsTests
{
    [Fact]
    public Task The_Marten_modules_words_are_pinned() =>
        Verify(
                WordsSnapshot.OfStudioText(MartenText.Instance, "MartenOptions.ReadOnly")
                + "\n# MartenColumnTypeText (what the module says of a store's columns)\n\n"
                + WordsSnapshot.OfStatic(typeof(MartenColumnTypeText)),
                extension: "txt")
            .UseDirectory("../Verify")
            .UseFileName("WordsTests_DataStudioMarten");

    /// <summary>The snapshot is the module's words and not a second copy of the Postgres ones.</summary>
    [Fact]
    public void The_snapshot_reads_the_modules_own_words()
    {
        string marten = WordsSnapshot.OfStudioText(MartenText.Instance, "MartenOptions.ReadOnly");
        string postgres = WordsSnapshot.OfStudioText(PostgresText.Instance, "PostgresOptions.ReadOnly");

        marten.Should().Contain("MartenOptions.Capabilities.BrowseDatabase").And.NotContain("PostgresOptions");
        postgres.Should().Contain("PostgresOptions.Capabilities.BrowseDatabase").And.NotContain("MartenOptions");
    }

    /// <summary>On Npgsql 11 a pool is named after its Application Name, so C01's "cannot tell" is true of pools of other databases too.</summary>
    [Fact]
    public void C01s_ambiguity_text_is_true_when_pools_of_other_databases_share_an_Application_Name()
    {
        MartenText.Instance.AmbiguousPoolNotChecked.Should()
            .Contain("reports under the name of Marten's pool - its connection string, or on Npgsql 11 its Application Name")
            .And.Contain("on Npgsql 11 a data source of another database with the same Application Name")
            .And.Contain("giving its connections an Application Name of their own, tells them apart", "the remedy is kept")
            .And.NotContain("uses this database's connection string");
    }
}
