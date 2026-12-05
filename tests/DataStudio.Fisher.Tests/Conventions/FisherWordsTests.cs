using DataStudio.Fisher.Services;
using DataStudio.Marten.Tests.Conventions;
using DataStudio.Sqlite.Services.Sqlite;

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

    /// <summary>
    /// The four sentences the SQLite pages say with an option's name - the Connection and Storage refusals, the Measure note and its refusal - are spelled from the settings the pages run under, so a
    /// Fisher host reads <c>FisherOptions</c> and the name of its own store policy; the SQLite host's (<c>SqliteWords</c>, pinned by its own baseline) are unchanged.
    /// </summary>
    [Fact]
    public void The_four_sentences_that_name_an_option_say_the_Fisher_options()
    {
        const string Options = FisherText.OptionsName;
        const string Policy = FisherText.ScopePolicyOptionName;

        string[] sentences =
        [
            SqliteOptionWords.ConnectionNotAuthorized(Options, Policy),
            SqliteOptionWords.StorageNotAuthorized(Options, Policy),
            SqliteOptionWords.MeasureNote(Options),
            SqliteOptionWords.MeasureNotAuthorized(Options),
        ];

        sentences.Should().OnlyContain(static x => x.Contains("FisherOptions", StringComparison.Ordinal) && !x.Contains("Sqlite", StringComparison.OrdinalIgnoreCase));
        sentences[0].Should().Contain("(FisherOptions.StoreAuthorizationPolicy)");
        sentences[1].Should().Contain("(FisherOptions.StoreAuthorizationPolicy)");
        sentences[2].Should().Contain("FisherOptions.Capabilities.BrowseDatabase");
        sentences[3].Should().Contain("(FisherOptions.WriteAuthorizationPolicy)");

        // Said with the SQLite names they are SqliteWords' own, byte for byte.
        SqliteOptionWords.ConnectionNotAuthorized("SqliteOptions", "SourceAuthorizationPolicy").Should().Be(SqliteWords.ConnectionNotAuthorized);
        SqliteOptionWords.StorageNotAuthorized("SqliteOptions", "SourceAuthorizationPolicy").Should().Be(SqliteWords.StorageNotAuthorized);
        SqliteOptionWords.MeasureNote("SqliteOptions").Should().Be(SqliteWords.MeasureNote);
        SqliteOptionWords.MeasureNotAuthorized("SqliteOptions").Should().Be(SqliteWords.MeasureNotAuthorized);
    }

    /// <summary>Nothing of the SQLite module outside its words says those four with the SQLite names: a reader or a page that did would put them back in a Fisher host.</summary>
    [Fact]
    public void No_reader_or_page_of_the_sqlite_module_says_them_with_the_sqlite_names()
    {
        string[] files =
        [
            .. Directory.EnumerateFiles(RepositoryRoot.Combine("src", "DataStudio.Sqlite"), "*.*", SearchOption.AllDirectories)
                .Where(static x => (x.EndsWith(".cs", StringComparison.Ordinal) || x.EndsWith(".razor", StringComparison.Ordinal))
                    && !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    && !x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    && !x.EndsWith("SqliteText.cs", StringComparison.Ordinal)),
        ];

        files.Should().HaveCountGreaterThan(20, "scanning nothing would pass for the wrong reason");

        string[] offenders =
        [
            .. files.Where(static x => System.Text.RegularExpressions.Regex.IsMatch(
                File.ReadAllText(x),
                @"SqliteWords\.(ConnectionNotAuthorized|StorageNotAuthorized|MeasureNote|MeasureNotAuthorized)\b",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                TimeSpan.FromSeconds(5))),
        ];

        offenders.Should().BeEmpty(string.Join(", ", offenders));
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
        })
        + "\n# FisherWords (what the module says itself)\n\n" + WordsSnapshot.OfStatic(typeof(FisherWords));
}
