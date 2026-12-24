using System.Reflection;

using DataStudio.Database.Components.Shared;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

using FirebirdSql.Data.FirebirdClient;

namespace DataStudio.Firebird.Tests;

/// <summary>The keyword list of the application's connection string: what it shows, what it never shows, and the provider's spellings of each keyword.</summary>
public class FirebirdConnectionDescriptionTests
{
    private const string Secret = "apppw-SENTINEL";

    private static IReadOnlyList<ConnectionKeywordRow> Describe(string connectionString) => FirebirdConnectionDescription.Describe(connectionString);

    private static ConnectionKeywordRow Row(IReadOnlyList<ConnectionKeywordRow> rows, string keyword) => rows.Single(x => x.Keyword == keyword);

    private static void NeverShown(IReadOnlyList<ConnectionKeywordRow> rows) =>
        rows.SelectMany(static x => new[] { x.Keyword, x.Value, x.Default }).Should().NotContain(x => x.Contains("SENTINEL", StringComparison.Ordinal));

    [Fact]
    public void A_value_is_shown_a_password_is_only_set_and_an_unset_keyword_says_its_default()
    {
        IReadOnlyList<ConnectionKeywordRow> rows = Describe("Server=db1;Database=/data/orders.fdb;UID=app;Password=" + Secret + ";Charset=WIN1252;Pooling=false");

        Row(rows, "Data Source").Value.Should().Be("db1");
        Row(rows, "Database").Value.Should().Be("/data/orders.fdb");
        Row(rows, "User ID").Value.Should().Be("app");
        Row(rows, "Password").Value.Should().Be("set");
        Row(rows, "Character Set").Value.Should().Be("WIN1252");
        Row(rows, "Pooling").Value.Should().Be("false");
        Row(rows, "Role").Value.Should().Be("not set");
        Row(rows, "Role").IsSet.Should().BeFalse();
        Row(rows, "Port").Default.Should().Be("3050");
        Row(rows, "Password").Default.Should().Be("not set");
        Row(rows, "Crypt Key").Value.Should().Be("not set");

        NeverShown(rows);
    }

    [Theory]
    [InlineData("User=app;Password={0}")]
    [InlineData("User=app;User Password={0}")]
    [InlineData("User=app;userpassword={0}")]
    [InlineData("User=app;Password=\"{0};x\"")]
    [InlineData("User=app;Password='{0}'")]
    [InlineData("Crypt Key={0};CryptKey={0}")]
    [InlineData("User=app;Password=\"{0}")]
    // A "==" in a key is a literal "=" to ADO.NET, which the provider does not read as one: the password then sat in a keyword's name.
    [InlineData("User=app;Password=={0}")]
    [InlineData("User=app;Passw{0}ord=x")]
    // A semicolon of the password's own with no quotes around it: the provider reads what follows as another keyword.
    [InlineData("User=app;Password=x;{0}=y")]
    // A semicolon left out runs the password into the value before it.
    [InlineData("User=app Password={0}")]
    [InlineData("User=app Pwd={0}")]
    [InlineData("Role=r Crypt Key={0}")]
    [InlineData("Data Source=127.0.0.1 Password={0}")]
    [InlineData("User=app;Compression=true Password={0}")]
    [InlineData("User=app;Compression=true Secret={0}")]
    [InlineData("Data Source=db1;Mystery Setting={0}")]
    // Two mistakes: the semicolon left out, and the "=" as well or the keyword misspelled.
    [InlineData("User=app Password:{0}")]
    [InlineData("User=app Password {0}")]
    [InlineData("User=app Pasword={0}")]
    [InlineData("Data Source=db1 Password:{0}")]
    [InlineData("Role=r Password {0}")]
    [InlineData("Database=/data/orders.fdb Password {0}")]
    [InlineData("Database=/data/orders.fdb pw {0}")]
    [InlineData("Database=/data/orders.fdb,password:{0}")]
    [InlineData("Database=//app:{0}@db1/orders")]
    // The end of an unquoted password that says another keyword.
    [InlineData("User=app;Password=x;Compression={0}")]
    [InlineData("User=app;Password=x;Port={0}")]
    [InlineData("User=app;Password=x;Wire Crypt={0}")]
    [InlineData("User=app;Password=x;Server Type={0}")]
    public void No_secret_is_shown_however_the_string_is_written(string form) =>
        NeverShown(FirebirdConnectionDescription.Describe(string.Format(System.Globalization.CultureInfo.InvariantCulture, form, Secret)));

    /// <summary>What a host writes for its servers, users and files is shown.</summary>
    [Theory]
    [InlineData("Data Source=db-1.example", "Data Source", "db-1.example")]
    [InlineData("Data Source=[::1]", "Data Source", "[::1]")]
    [InlineData("Data Source=fe80::1", "Data Source", "fe80::1")]
    [InlineData("User=DOMAIN\\app", "User ID", "DOMAIN\\app")]
    [InlineData("Role=RDB$ADMIN", "Role", "RDB$ADMIN")]
    [InlineData("Database=C:\\our data\\bypass.fdb", "Database", "C:\\our data\\bypass.fdb")]
    [InlineData("Application Name=Orders (web)", "Application Name", "Orders (web)")]
    [InlineData("Application Name=Passenger service", "Application Name", "Passenger service")]
    [InlineData("Database=C:\\Boarding passes\\a.fdb", "Database", "C:\\Boarding passes\\a.fdb")]
    [InlineData("Database=C:\\data\\orders@home.fdb", "Database", "C:\\data\\orders@home.fdb")]
    [InlineData("Compression=True", "Compression", "True")]
    [InlineData("ServerType=1", "Server Type", "1")]
    [InlineData("Wire Crypt=Required", "Wire Crypt", "Required")]
    [InlineData("Port=3051", "Port", "3051")]
    public void An_ordinary_value_is_shown_as_the_host_wrote_it(string connectionString, string keyword, string value) =>
        Row(Describe(connectionString), keyword).Value.Should().Be(value);

    [Fact]
    public void A_server_and_a_user_that_are_no_name_are_withheld_wherever_they_are_named()
    {
        FirebirdConnectionDescription.ShownName("app Password:" + Secret).Should().Be("withheld");
        FirebirdConnectionDescription.ShownName(null).Should().BeNull();
        new FirebirdDatabase("a", "Data Source=db1 Password " + Secret + ";Port=3051", null).Server.Should().Be("withheld:3051");
    }

    [Fact]
    public void Keywords_the_provider_does_not_know_share_one_row_that_names_none()
    {
        IReadOnlyList<ConnectionKeywordRow> rows = Describe("Data Source=db1;Mystery Setting=17;Other=18");

        rows.Should().HaveCount(FirebirdConnectionDescription.Keywords.Count + 1);
        rows[^1].Should().Be(new ConnectionKeywordRow(FirebirdWords.KeywordUnnamed, "withheld", true, "not set"));
        Describe("Data Source=db1").Should().NotContain(static x => x.Keyword == FirebirdWords.KeywordUnnamed);
    }

    /// <summary>The page says what the provider reads, not what ADO.NET would: they differ on a doubled "=", a quote inside quotes and a keyword with no value.</summary>
    [Theory]
    [InlineData("Password==pw;Database=/x;User=app", "Password", "set")]
    [InlineData("Password==pw;Database=/x;User=app", "Database", "/x")]
    [InlineData("Server=a;Data Source=b;Server=c", "Data Source", "c")]
    [InlineData("Role='a''b'", "Role", "a")]
    [InlineData("User=x;User=", "User ID", "x")]
    public void A_value_is_the_one_the_provider_reads(string connectionString, string keyword, string value) =>
        Row(Describe(connectionString), keyword).Value.Should().Be(value);

    /// <summary>The page knows every spelling the provider does, so that a setting the host wrote is never listed as not set.</summary>
    [Fact]
    public void Every_spelling_the_provider_takes_is_listed_under_one_keyword()
    {
        Type settings = typeof(FbConnection).Assembly.GetType("FirebirdSql.Data.Common.ConnectionString", throwOnError: true)!;
        System.Collections.IDictionary synonyms = (System.Collections.IDictionary) settings
            .GetField("Synonyms", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

        string[] providers = [.. synonyms.Keys.Cast<string>()];
        string[] ours = [.. FirebirdConnectionDescription.Keywords.SelectMany(static x => x.Spellings)];

        providers.Should().NotBeEmpty();
        providers.Where(x => !ours.Contains(x, StringComparer.OrdinalIgnoreCase)).Should().BeEmpty();
    }
}
