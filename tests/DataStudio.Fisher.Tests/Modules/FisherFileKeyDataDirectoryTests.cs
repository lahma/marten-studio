using DataStudio.Fisher.Services;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>The collection of tests that set the process's <c>DataDirectory</c>: they run alone, because every relative path of every other test would resolve against it meanwhile.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DataDirectoryIsolation
{
    public const string Name = "DataDirectory";
}

/// <summary>
/// Task gc8z: Microsoft.Data.Sqlite's <c>DataDirectory</c> rule (10.0.15, <c>SqliteConnectionInternal</c>) is part of what makes a path: where the host sets <c>AppDomain</c> data <c>DataDirectory</c>,
/// <c>|DataDirectory|x</c> and a plain path that is not rooted are under it, and a URI and <c>:memory:</c> never are.
/// </summary>
[Collection(DataDirectoryIsolation.Name)]
public class FisherFileKeyDataDirectoryTests
{
    private static bool Same(string left, string right) => FisherFileKey.Comparer.Equals(FisherFileKey.Of(left), FisherFileKey.Of(right));

    private static void With(string? directory, Action body)
    {
        object? before = AppDomain.CurrentDomain.GetData("DataDirectory");
        AppDomain.CurrentDomain.SetData("DataDirectory", directory);

        try
        {
            body();
        }
        finally
        {
            AppDomain.CurrentDomain.SetData("DataDirectory", before);
        }
    }

    [Fact]
    public void A_macro_and_a_relative_path_are_under_the_data_directory_and_a_rooted_path_is_not()
    {
        string directory = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "fisher-data-directory"));
        string absolute = Path.Combine(directory, "a.db");

        With(directory, () =>
        {
            Same("Data Source=|DataDirectory|a.db", "Data Source=" + absolute).Should().BeTrue("the macro is the directory");
            Same("Data Source=|datadirectory|a.db", "Data Source=" + absolute).Should().BeTrue("in any case");
            Same("Data Source=a.db", "Data Source=" + absolute).Should().BeTrue("a relative path is resolved under the directory, not the current one");
            Same("Data Source=sub/../a.db", "Data Source=" + absolute).Should().BeTrue();
            FisherFileKey.Of("Data Source=a.db").Should().Be(absolute);
            Same("Data Source=" + Path.Combine(Path.GetTempPath(), "elsewhere", "a.db"), "Data Source=" + absolute).Should().BeFalse("a rooted path is its own");
        });
    }

    [Fact]
    public void A_URI_and_a_memory_database_are_never_under_the_data_directory_so_a_file_and_the_same_name_as_a_URI_are_two_files()
    {
        string directory = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "fisher-data-directory"));

        With(directory, () =>
        {
            Same("Data Source=a.db", "Data Source=file:a.db").Should().BeFalse("SQLite opens a URI where it is, which is the current directory: another file than the plain a.db under the data directory");
            FisherFileKey.Of("Data Source=file:a.db").Should().Be(Path.GetFullPath("a.db"));
            FisherFileKey.Of("Data Source=:memory:").Should().Be("Data Source=:memory:");
        });
    }

    [Fact]
    public void With_no_data_directory_a_relative_path_is_under_the_current_directory()
    {
        With(null, () => FisherFileKey.Of("Data Source=a.db").Should().Be(Path.GetFullPath("a.db")));
        With(string.Empty, () => FisherFileKey.Of("Data Source=|DataDirectory|a.db").Should().Be(Path.GetFullPath("|DataDirectory|a.db")));
    }
}
