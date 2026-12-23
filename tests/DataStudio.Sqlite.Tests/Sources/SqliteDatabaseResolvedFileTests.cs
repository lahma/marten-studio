using DataStudio.Sqlite.Services.Sources;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Sources;

/// <summary>The collection of tests that set the process's <c>DataDirectory</c>: they run alone, because every relative path of every other test would resolve against it meanwhile.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DataDirectoryIsolation
{
    public const string Name = "DataDirectory";
}

/// <summary>
/// Task fcdz: the file a connection string names is the one Microsoft.Data.Sqlite opens (10.0.15, <c>SqliteConnectionInternal</c>), <c>DataDirectory</c> included, and every check of the file on disk
/// reads <see cref="SqliteDatabase.ResolvedFilePath" />; <see cref="SqliteDatabase.FilePath" /> stays the host's configuration as written.
/// </summary>
[Collection(DataDirectoryIsolation.Name)]
public class SqliteDatabaseResolvedFileTests
{
    private static SqliteDatabase Of(string source) => new("x", source, null);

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

    private static string NewDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "datastudio-sqlite-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    [Fact]
    public void A_macro_and_a_relative_path_are_under_the_data_directory_and_a_rooted_path_is_its_own()
    {
        string directory = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "sqlite-data-directory"));
        string rooted = Path.Combine(Path.GetTempPath(), "elsewhere", "a.db");

        With(directory, () =>
        {
            Of("Data Source=|DataDirectory|a.db").ResolvedFilePath.Should().Be(Path.Combine(directory, "a.db"));
            Of("Data Source=|datadirectory|a.db").ResolvedFilePath.Should().Be(Path.Combine(directory, "a.db"), "in any case");
            Of("Data Source=a.db").ResolvedFilePath.Should().Be(Path.Combine(directory, "a.db"));
            Of("Data Source=sub/../a.db").ResolvedFilePath.Should().Be(Path.Combine(directory, "a.db"));
            Of("Data Source=" + rooted).ResolvedFilePath.Should().Be(Path.GetFullPath(rooted), "a rooted path is unchanged");
            Of("Data Source=|DataDirectory|a.db").FilePath.Should().Be("|DataDirectory|a.db", "the host's configuration stays as written");
            Of("Data Source=|DataDirectory|a.db").FileName.Should().Be("a.db");
        });
    }

    [Fact]
    public void Only_a_plain_file_with_nothing_at_its_path_is_absent()
    {
        using TempFolder folder = new();
        string there = TestDatabase.Create(folder);

        Of(TestDatabase.HostString(folder.File("missing.db"))).IsAbsent.Should().BeTrue();
        Of(TestDatabase.HostString(there)).IsAbsent.Should().BeFalse();
        Of("Data Source=" + folder.Path).IsAbsent.Should().BeFalse("a directory is there, and cannot be opened: that is SQLite's failure to report");
        Of("Data Source=:memory:").IsAbsent.Should().BeFalse();
        Of("Data Source=file:missing.db").IsAbsent.Should().BeFalse("a URI may say how to open a file, so it is left to SQLite");
    }

    [Fact]
    public void A_URI_is_never_under_the_data_directory_and_a_memory_database_and_an_unparseable_string_have_no_resolved_path()
    {
        string directory = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "sqlite-data-directory"));

        With(directory, () =>
        {
            Of("Data Source=file:a.db").ResolvedFilePath.Should().Be(Path.GetFullPath("a.db"), "SQLite opens a URI where it is: the current directory");
            Of("Data Source=file:|DataDirectory|a.db").IsUri.Should().BeTrue();
            Of("Data Source=:memory:").ResolvedFilePath.Should().BeEmpty();
            Of("Data Source=file:x?mode=memory").ResolvedFilePath.Should().BeEmpty();
            Of("Data Source=x;Mode=Memory").ResolvedFilePath.Should().BeEmpty();
            Of("Data Source=a.db;Pooling=maybe").ResolvedFilePath.Should().BeEmpty();
            Of("Data Source=a.db\0b").ResolvedFilePath.Should().BeEmpty("a path that cannot be resolved");
            Of("Data Source=:memory:").FileName.Should().BeEmpty();
            Of("Data Source=:memory:").FileExists.Should().BeFalse();
        });
    }

    [Fact]
    public void With_no_data_directory_a_relative_path_is_under_the_current_directory_and_the_macro_is_a_file_name()
    {
        With(null, () => Of("Data Source=a.db").ResolvedFilePath.Should().Be(Path.GetFullPath("a.db")));
        With(string.Empty, () => Of("Data Source=|DataDirectory|a.db").ResolvedFilePath.Should().Be(Path.GetFullPath("|DataDirectory|a.db")));
    }

    [Fact]
    public void A_file_named_by_the_macro_that_exists_exists_and_one_that_does_not_does_not()
    {
        string directory = NewDirectory();

        try
        {
            File.WriteAllBytes(Path.Combine(directory, "a.db"), []);

            With(directory, () =>
            {
                Of("Data Source=|DataDirectory|a.db").FileExists.Should().BeTrue();
                Of("Data Source=a.db").FileExists.Should().BeTrue();
                Of("Data Source=|DataDirectory|missing.db").FileExists.Should().BeFalse();
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
