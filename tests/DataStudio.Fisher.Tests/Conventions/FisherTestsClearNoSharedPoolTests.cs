using System.Text.RegularExpressions;

using DataStudio.Fisher.Tests.Support;
using DataStudio.Marten.Tests.Conventions;

using Microsoft.Data.Sqlite;

namespace DataStudio.Fisher.Tests.Conventions;

/// <summary>
/// No test of this project clears every SQLite pool of the process (P402-T). The call closes the pooled connections of every other test's files too, in the middle of their proofs: a store whose last
/// connection closes checkpoints and deletes its <c>-wal</c>, so a parallel test's before-and-after proof sees a file go or a database's bytes change (the flake of
/// <c>FisherFileProof.Of</c> hitting <c>store.db-wal</c> between the folder's listing and its length). The tests' stores and files are opened unpooled, so no pool holds a file; a test that must release
/// one pool calls <c>SqliteConnection.ClearPool</c> on a connection with the identical connection string. There is no exemption: this file spells the name in two parts so that it does not name it.
/// </summary>
public class FisherTestsClearNoSharedPoolTests
{
    private static readonly Regex Call = new(@"\bClear" + "AllPools" + @"\s*\(", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex LineComment = new("//.*$", RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex BlockComment = new(@"/\*.*?\*/", RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.CultureInvariant);

    [Fact]
    public void No_test_source_of_the_project_clears_every_pool_of_the_process()
    {
        string root = RepositoryRoot.Combine("tests", "DataStudio.Fisher.Tests");
        string[] files =
        [
            .. Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(static x => !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    && !x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
        ];

        files.Should().HaveCountGreaterThan(50, "scanning nothing would pass for the wrong reason");

        string[] offenders = [.. files.Where(static x => Calls(File.ReadAllText(x))).Select(x => Path.GetRelativePath(root, x).Replace('\\', '/'))];

        offenders.Should().BeEmpty("clearing every pool of the process closes the pooled connections of other tests' files in the middle of their proofs; open the test's files unpooled (UnpooledSqlite), "
            + "or release one pool with SqliteConnection.ClearPool on a connection with the identical string. Offenders: " + string.Join(", ", offenders));
    }

    [Fact]
    public void The_scan_finds_the_call_and_ignores_a_comment_that_names_it()
    {
        Calls("SqliteConnection.Clear" + "AllPools();").Should().BeTrue();
        Calls("Microsoft.Data.Sqlite.SqliteConnection.Clear" + "AllPools ( );").Should().BeTrue();
        Calls("// SqliteConnection.Clear" + "AllPools();").Should().BeFalse();
        Calls("/* SqliteConnection.Clear" + "AllPools(); */").Should().BeFalse();
        Calls("SqliteConnection.ClearPool(connection);").Should().BeFalse("the one pool of one connection string is allowed");
    }

    [Fact]
    public void The_connection_string_the_tests_hand_out_has_no_pool()
    {
        SqliteConnectionStringBuilder built = new(UnpooledSqlite.For(Path.Combine(Path.GetTempPath(), "x.db")));

        built.Pooling.Should().BeFalse();
        built.DataSource.Should().EndWith("x.db");
        new TempFiles().ConnectionStringFor("y.db").Should().Contain("Pooling=False");
    }

    private static bool Calls(string source) => Call.IsMatch(LineComment.Replace(BlockComment.Replace(source, string.Empty), string.Empty));
}
