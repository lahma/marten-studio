using Microsoft.Data.Sqlite;

using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Tests.Modules;

/// <summary>The application's connection string described keyword by keyword, and never shown: D33's rule for a SQLite host.</summary>
public class SqliteConnectionDescriptionTests
{
    private static SqliteConnectionDescription Describe(string connectionString) => SqliteConnectionDescription.Describe(new SqliteConnectionStringBuilder(connectionString));

    [Fact]
    public void Every_keyword_the_provider_knows_is_a_row_whether_the_host_set_it_or_not()
    {
        SqliteConnectionDescription description = Describe("Data Source=host.db");

        IEnumerable<string> provider = new SqliteConnectionStringBuilder().Keys.Cast<string>();

        description.Keywords.Select(static x => x.Keyword).Should().Equal(provider, "the list is the provider's own, so a keyword it adds is shown without a change here");
        description.Keywords.Count.Should().BeGreaterThanOrEqualTo(8);
    }

    [Fact]
    public void A_set_keyword_shows_its_value_and_an_unset_one_says_so_with_the_default()
    {
        SqliteConnectionDescription description = Describe("Data Source=host.db;Mode=ReadWrite;Foreign Keys=True;Default Timeout=7");

        SqliteKeywordRow Row(string keyword) => description.Keywords.Single(x => x.Keyword == keyword);

        Row("Data Source").Should().Be(new SqliteKeywordRow("Data Source", "host.db", true, "not set"));
        Row("Mode").Should().Be(new SqliteKeywordRow("Mode", "ReadWrite", true, "ReadWriteCreate"));
        Row("Foreign Keys").Value.Should().Be("True");
        Row("Default Timeout").Should().Be(new SqliteKeywordRow("Default Timeout", "7", true, "30"));

        SqliteKeywordRow cache = Row("Cache");
        cache.IsSet.Should().BeFalse();
        cache.Value.Should().Be("not set");
        cache.Default.Should().Be("Default");

        description.Mode.Should().Be("ReadWrite");
        Describe("Data Source=host.db").Mode.Should().Be("ReadWriteCreate", "the default, when the host wrote none");
    }

    [Fact]
    public void A_password_is_only_ever_set_or_not_set()
    {
        SqliteConnectionDescription with = Describe("Data Source=host.db;Password=hunter2");
        SqliteConnectionDescription without = Describe("Data Source=host.db");

        with.Keywords.Single(static x => x.Keyword == "Password").Should().Be(new SqliteKeywordRow("Password", "set", true, "not set"));
        without.Keywords.Single(static x => x.Keyword == "Password").Should().Be(new SqliteKeywordRow("Password", "not set", false, "not set"));

        string everything = string.Join('\n', with.Keywords.Select(static x => x.Keyword + "|" + x.Value + "|" + x.Default)) + with;
        everything.Should().NotContain("hunter2");
    }

    [Fact]
    public void A_uri_is_its_path_and_its_parameters_and_an_undocumented_parameter_is_listed_by_name_with_its_value_withheld()
    {
        SqliteConnectionDescription description = Describe("Data Source=file:app.db?mode=ro&cache=private&vfs=unix&psow=1&nolock=1&immutable=1&modeof=other.db&key=hunter2&hexkey=ABCD&textkey=secret%20phrase");

        description.IsUri.Should().BeTrue();
        description.Path.Should().Be("app.db");
        description.Keywords.Single(static x => x.Keyword == "Data Source").Value.Should().Be("app.db", "the path, never the URI with its parameters");

        description.UriParameters.Select(static x => (x.Name, x.Value)).Should().Equal(
            ("mode", "ro"),
            ("cache", "private"),
            ("vfs", "unix"),
            ("psow", "1"),
            ("nolock", "1"),
            ("immutable", "1"),
            ("modeof", "other.db"),
            ("key", null),
            ("hexkey", null),
            ("textkey", null));

        string everything = string.Join('\n', description.Keywords.Select(static x => x.Value)) + string.Join('\n', description.UriParameters.Select(static x => x.Value));
        everything.Should().NotContain("hunter2").And.NotContain("ABCD").And.NotContain("secret");
    }

    [Fact]
    public void A_plain_path_has_no_parameters()
    {
        SqliteConnectionDescription description = Describe("Data Source=host.db");

        description.IsUri.Should().BeFalse();
        description.UriParameters.Should().BeEmpty();
        description.InMemory.Should().BeFalse();
        description.SharedMemory.Should().BeFalse();
    }

    [Theory]
    [InlineData("Data Source=cache;Mode=Memory;Cache=Shared", "cache", true)]
    [InlineData("Data Source=file:cache?mode=memory&cache=shared", "cache", true)]
    [InlineData("Data Source=file::memory:?cache=shared", ":memory:", true)]
    [InlineData("Data Source=:memory:", ":memory:", false)]
    [InlineData("Data Source=cache;Mode=Memory", "cache", false)]
    public void A_memory_database_is_named_and_a_shared_one_is_marked(string connectionString, string name, bool shared)
    {
        SqliteConnectionDescription description = Describe(connectionString);

        description.InMemory.Should().BeTrue();
        description.Path.Should().Be(name);
        description.SharedMemory.Should().Be(shared);
    }
}
