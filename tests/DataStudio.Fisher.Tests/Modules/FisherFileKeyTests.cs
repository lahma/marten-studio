using DataStudio.Fisher.Services;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>Task gc8z: what makes two connection strings one physical file, which every comparison of files in the listing uses.</summary>
public class FisherFileKeyTests
{
    private static bool Same(string left, string right) => FisherFileKey.Comparer.Equals(FisherFileKey.Of(left), FisherFileKey.Of(right));

    [Fact]
    public void One_file_spelled_two_ways_is_one_key_and_a_relative_path_is_resolved_against_the_current_directory()
    {
        Same("Data Source=a.db", "Data Source=./a.db;Pooling=False").Should().BeTrue();
        Same("Data Source=a.db", "Data Source=sub/../a.db").Should().BeTrue();
        FisherFileKey.Of("Data Source=a.db").Should().Be(Path.GetFullPath("a.db"));
        Same("Data Source=a.db", "Data Source=b.db").Should().BeFalse();
    }

    [Fact]
    public void A_file_URI_of_the_same_path_is_the_same_key()
    {
        Same("Data Source=a.db", "Data Source=file:a.db").Should().BeTrue();
        Same("Data Source=a.db", "Data Source=file:a.db?mode=rwc").Should().BeTrue();
    }

    private static string Absolute(string name) => Path.GetFullPath(Path.Combine(Path.GetTempPath(), "fisher-key-" + name));

    /// <summary>The absolute path as a URI with an empty authority: <c>file:///C:/x/a.db</c> on Windows, <c>file:///tmp/x/a.db</c> elsewhere.</summary>
    private static string AuthorityUriOf(string absolute) => "file://" + (OperatingSystem.IsWindows() ? "/" : string.Empty) + absolute.Replace('\\', '/');

    [Fact]
    public void The_forms_of_a_file_URI_SQLite_resolves_to_one_path_are_one_key_with_the_path()
    {
        string absolute = Absolute("a b.db");
        string uri = AuthorityUriOf(absolute);

        Same("Data Source=" + absolute, "Data Source=" + uri).Should().BeTrue("an empty authority");
        Same("Data Source=" + absolute, "Data Source=" + uri.Replace("file://", "file://localhost", StringComparison.Ordinal)).Should().BeTrue("localhost is the same as no authority");
        Same("Data Source=" + absolute, "Data Source=" + uri.Replace(" ", "%20", StringComparison.Ordinal) + "?mode=ro#x").Should().BeTrue("percent-encoding is decoded, and the query and the fragment are not the path");
        Same("Data Source=" + absolute, "Data Source=file:" + absolute.Replace('\\', '/')).Should().Be(!absolute.StartsWith('/'), "no authority at all: a drive letter path is its own, an absolute Unix path is the same path");
        Same("Data Source=a b.db", "Data Source=file:a%20b.db").Should().BeTrue();
    }

    [Fact]
    public void An_authority_that_is_not_the_local_machine_is_no_file_and_is_its_own_key()
    {
        string other = "Data Source=file://server/share/a.db";

        FisherFileKey.NamesAFile(other).Should().BeFalse();
        FisherFileKey.Of(other).Should().Be(other, "a string that names no file is never merged with another");
    }

    [Fact]
    public void A_value_of_the_wrong_type_is_a_string_that_names_no_file_and_not_an_exception()
    {
        FisherFileKey.NamesAFile("Data Source=a.db;Pooling=maybe").Should().BeFalse();
        FisherFileKey.Of("Data Source=a.db;Pooling=maybe").Should().Be("Data Source=a.db;Pooling=maybe");
    }

    [Fact]
    public void A_path_that_cannot_be_resolved_falls_back_to_the_connection_string_and_is_never_merged()
    {
        // The one path every platform refuses to resolve is not the same everywhere: Windows refuses one longer than its limit, so the fallback is proved there.
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Path.GetFullPath refuses a path of 40,000 characters on Windows only.");

        string tooLong = "Data Source=" + new string('a', 40_000) + ".db";

        new DataStudio.Sqlite.Services.Sources.SqliteDatabase("k", tooLong, null).FilePath.Should().NotBeEmpty("the premise: the string parses and names a path, so it is the resolution that fails");
        FisherFileKey.NamesAFile(tooLong).Should().BeFalse();
        FisherFileKey.Of(tooLong).Should().Be(tooLong);
        Same(tooLong, tooLong + ";Pooling=False").Should().BeFalse("two strings that cannot be resolved are two keys even when they differ only in a keyword");
    }

    [Fact]
    public void On_a_file_system_that_ignores_case_the_same_path_in_another_case_is_one_key_and_elsewhere_it_is_two()
    {
        string upper = Path.Combine(Path.GetTempPath(), "X", "A.db");
        string lower = upper.ToLowerInvariant();

        Same("Data Source=" + upper, "Data Source=" + lower).Should().Be(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS());

        if (OperatingSystem.IsWindows())
        {
            Same(@"Data Source=C:\x\a.db", @"Data Source=c:\X\A.db").Should().BeTrue();
        }
    }

    [Fact]
    public void Two_memory_databases_of_different_names_are_two_keys_and_a_string_that_does_not_parse_is_its_own_key()
    {
        Same("Data Source=file:one?mode=memory&cache=shared", "Data Source=file:two?mode=memory&cache=shared").Should().BeFalse();
        Same("Data Source=file:one?mode=memory&cache=shared", "Data Source=file:one?mode=memory&cache=shared").Should().BeTrue();
        Same("Data Source=:memory:", "Data Source=a.db").Should().BeFalse();
        FisherFileKey.Of("this is not a connection string").Should().Be("this is not a connection string");
        Same("this is not a connection string", "another one that is not").Should().BeFalse();
    }
}
