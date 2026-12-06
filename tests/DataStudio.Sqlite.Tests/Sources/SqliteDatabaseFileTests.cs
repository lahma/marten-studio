using DataStudio.Sqlite.Services.Sources;

namespace DataStudio.Sqlite.Tests.Sources;

/// <summary>
/// The file a connection string names, as SQLite opens it (task gc8z): a <c>file:</c> URI is parsed by SQLite's own rules (https://www.sqlite.org/uri.html), so the module's own "is the file there" check and every
/// module built on it read the path SQLite would open, and a connection string with a value of the wrong type names no file instead of throwing.
/// </summary>
public class SqliteDatabaseFileTests
{
    private static SqliteDatabase Of(string source) => new("x", source, null);

    [Theory]
    [InlineData("Data Source=a.db", "a.db")]
    [InlineData("Data Source=./sub/a.db;Pooling=False", "./sub/a.db")]
    [InlineData("Data Source=file:a.db", "a.db")]
    [InlineData("Data Source=file:a.db?mode=rwc&cache=shared", "a.db")]
    [InlineData("Data Source=file:a.db#fragment", "a.db")]
    [InlineData("Data Source=file:a%20b.db", "a b.db")]
    [InlineData("Data Source=file:a%2Fb.db", "a/b.db")]
    [InlineData("Data Source=file:a%e2%82%acb.db", "a\u20acb.db")]
    [InlineData("Data Source=file:a%zzb.db", "a%zzb.db")]
    [InlineData("Data Source=file:a%2", "a%2")]
    [InlineData("Data Source=file:///data/a.db", "/data/a.db")]
    [InlineData("Data Source=file://localhost/data/a.db", "/data/a.db")]
    [InlineData("Data Source=file://LOCALHOST/data/a%20b.db?mode=ro", "/data/a b.db")]
    [InlineData("Data Source=file:/data/a.db", "/data/a.db")]
    public void A_file_URI_is_the_path_SQLite_opens_and_a_plain_path_is_as_written(string connectionString, string expected)
    {
        SqliteDatabase database = Of(connectionString);

        database.FilePath.Should().Be(expected);
        database.IsInMemory.Should().BeFalse();
    }

    [Fact]
    public void On_Windows_the_slash_before_a_drive_letter_is_not_part_of_the_path_and_elsewhere_it_is()
    {
        string expected = OperatingSystem.IsWindows() ? "C:/x/a.db" : "/C:/x/a.db";

        Of("Data Source=file:///C:/x/a.db").FilePath.Should().Be(expected);
        Of("Data Source=file:/C:/x/a.db").FilePath.Should().Be(expected);
        Of("Data Source=file://localhost/C:/x/a.db").FilePath.Should().Be(expected);

        // No leading slash, no authority: the path as written, on every system.
        Of("Data Source=file:C:/x/a.db").FilePath.Should().Be("C:/x/a.db");
    }

    [Theory]
    [InlineData("Data Source=file://server/share/a.db")]
    [InlineData("Data Source=file://someone.example/a.db")]
    public void An_authority_that_is_neither_empty_nor_localhost_names_no_file_as_SQLite_refuses_it(string connectionString)
    {
        Of(connectionString).FilePath.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Data Source=:memory:")]
    [InlineData("Data Source=file::memory:?cache=shared")]
    [InlineData("Data Source=file:x?mode=memory")]
    [InlineData("Data Source=x;Mode=Memory")]
    public void A_memory_database_is_still_a_memory_database(string connectionString)
    {
        Of(connectionString).IsInMemory.Should().BeTrue();
    }

    [Theory]
    [InlineData("Data Source=a.db", false)]
    [InlineData("Data Source=FILE:a.db", true)]
    [InlineData("Data Source=file:a.db", true)]
    public void A_database_says_whether_its_data_source_is_a_URI(string connectionString, bool uri)
    {
        Of(connectionString).IsUri.Should().Be(uri);
    }

    [Theory]
    [InlineData("Data Source=a.db;Pooling=maybe")]
    [InlineData("Data Source=a.db;Default Timeout=x")]
    [InlineData("Data Source=a.db;Foreign Keys=perhaps")]
    [InlineData("this is not a connection string")]
    public void A_connection_string_with_a_value_of_the_wrong_type_names_no_file_and_never_throws(string connectionString)
    {
        SqliteDatabase database = Of(connectionString);

        database.FilePath.Should().BeEmpty();
        database.IsInMemory.Should().BeFalse();
        database.IsUri.Should().BeFalse();
    }
}
