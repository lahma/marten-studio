using System.Reflection;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Tests.Guard;

/// <summary>
/// The studio's own reading and writing of a connection string (D58): every keyword it keeps as the host wrote it, everything else its own, read exactly as the provider
/// reads it, and no password in anything it says.
/// </summary>
public class FirebirdConnectionSettingsTests
{
    private const string Secret = "s3cret-Pa55";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private static readonly Type ProviderType = typeof(FbConnection).Assembly.GetType("FirebirdSql.Data.Common.ConnectionString", throwOnError: true)!;

    /// <summary>What the provider itself reads from <paramref name="text" />.</summary>
    private static object? Provider(string text, string property)
    {
        object parsed = Activator.CreateInstance(ProviderType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [text], null)!;

        return ProviderType.GetProperty(property, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(parsed);
    }

    [Theory]
    [InlineData("Data Source=db1;Port=3051;Database=/data/a.fdb;User=u;Password=p")]
    [InlineData("server=db1;database=/data/a.fdb;user id=u;pwd=p;password=p2")]
    [InlineData("DataSource=db1;Initial Catalog=alias;UID=u;User Password=p")]
    [InlineData("host=db1;port number=3052;database=alias;username=u;userpassword=p;role name=r;charset=WIN1252")]
    [InlineData("Database=db1:/data/a.fdb;User=u;Password=p")]
    [InlineData("Database=db1/3051:alias;User=u;Password=p")]
    [InlineData("Database=inet://db1:3051/alias;User=u;Password=p")]
    [InlineData("Database=inet://db1/alias;User=u;Password=p")]
    [InlineData("Database=inet:///alias;User=u;Password=p")]
    [InlineData("Database=inet://[::1]:3051/alias;User=u;Password=p")]
    [InlineData("Database=//db1:3051/alias;User=u;Password=p")]
    [InlineData("Database=//db1/alias;User=u;Password=p")]
    [InlineData("Database=db1:C:\\data\\a.fdb;User=u;Password=p")]
    [InlineData("Data Source=db1;Database=db2:/data/a.fdb;Port=3051")]
    [InlineData("Data Source=db1;Database=alias;Server=db3")]
    [InlineData("Data Source='db1';Database=\"/data/a;b.fdb\";User=u;Password='x;y'")]
    [InlineData("data source = db1 ; database = alias ; user = u ; password = p ")]
    [InlineData("Database=/data/a.fdb")]
    public void Reads_what_the_provider_reads(string text)
    {
        FirebirdConnectionSettings settings = FirebirdConnectionSettings.Parse(text);

        // The provider's defaults for what a string does not say are its own; the module's are the same but for the host and the port, which both default to 3050.
        settings.Database.Should().Be((string?) Provider(text, "Database") ?? string.Empty, text);
        settings.Port.Should().Be((int) Provider(text, "Port")!, text);
        settings.User.Should().Be((string?) Provider(text, "UserID") is { Length: > 0 } user ? user : null, text);

        if (settings.Host.Length > 0)
        {
            settings.Host.Should().Be((string?) Provider(text, "DataSource"), text);
        }
    }

    [Fact]
    public void Every_keyword_it_writes_is_read_back_by_the_provider()
    {
        string host = "Data Source=db1;Port=3051;Database=/data/a.fdb;User=appuser;Password=" + Secret
            + ";Role=readers;Charset=WIN1252;WireCrypt=Required;Compression=true;Pooling=true;NoDatabaseTriggers=false;Dialect=1"
            + ";Connection Timeout=60;Command Timeout=0;Application Name=The App;Enlist=true;IsolationLevel=Serializable";

        string written = FirebirdReadConnectionString.Create(host, Limit);

        Provider(written, "DataSource").Should().Be("db1");
        Provider(written, "Port").Should().Be(3051);
        Provider(written, "Database").Should().Be("/data/a.fdb");
        Provider(written, "UserID").Should().Be("appuser");
        Provider(written, "Password").Should().Be(Secret);
        Provider(written, "Role").Should().Be("readers");
        Provider(written, "Charset").Should().Be("UTF8");
        Provider(written, "WireCrypt").Should().Be(FbWireCrypt.Required);
        Provider(written, "Compression").Should().Be(true);
        Provider(written, "Dialect").Should().Be((short) 3);
        Provider(written, "NoGarbageCollect").Should().Be(true);
        Provider(written, "Pooling").Should().Be(false);
        Provider(written, "Enlist").Should().Be(false);
        Provider(written, "ConnectionTimeout").Should().Be(10);
        Provider(written, "CommandTimeout").Should().Be(30);
        Provider(written, "NoDatabaseTriggers").Should().Be(true);

        ProviderType.GetMethod("Validate")!.Invoke(
            Activator.CreateInstance(ProviderType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [written], null), null);
    }

    [Theory]
    [InlineData("Database=db1:alias;User=u;Password=p", null)]
    [InlineData("Database=db1:alias;User=u;Password=p;Charset=WIN1252", "WIN1252")]
    [InlineData("Database=db1:alias;User=u;Password=p;character set=NONE", "NONE")]
    [InlineData("Database=db1:alias;User=u;Password=p;charset=ISO8859_1;Character Set=WIN1250", "WIN1250")]
    public void The_studios_connections_are_utf8_whatever_the_host_names_and_what_it_names_is_kept_aside(string host, string? named)
    {
        FirebirdConnectionSettings settings = FirebirdConnectionSettings.Parse(host);

        settings.CharacterSet.Should().Be(named);
        Provider(FirebirdReadConnectionString.Create(settings, Limit), "Charset").Should().Be("UTF8");
    }

    [Fact]
    public void Each_connection_gets_an_application_name_of_its_own()
    {
        string written = FirebirdReadConnectionString.Create("Database=db1:alias;User=u;Password=p;Application Name=The App", Limit);

        (string first, string firstMark) = FirebirdReadConnectionString.Marked(written);
        (string second, string secondMark) = FirebirdReadConnectionString.Marked(written);

        firstMark.Should().MatchRegex("^Data Studio [0-9a-f]{16}$").And.NotBe(secondMark);
        Provider(first, "ApplicationName").Should().Be(firstMark);
        Provider(second, "ApplicationName").Should().Be(secondMark);
        first.Should().StartWith(written);
    }

    [Fact]
    public void The_triggers_stay_on_when_asked_and_the_limit_is_in_whole_seconds()
    {
        string written = FirebirdReadConnectionString.Create("Database=db1:alias;User=u;Password=p", TimeSpan.FromSeconds(1.2), databaseTriggersOff: false);

        Provider(written, "NoDatabaseTriggers").Should().Be(false);
        Provider(written, "ConnectionTimeout").Should().Be(2, "rounded up to whole seconds");
        Provider(written, "CommandTimeout").Should().Be(2);
    }

    [Theory]
    [InlineData("p;q")]
    [InlineData("p=q")]
    [InlineData("\"quoted")]
    [InlineData("'quoted")]
    [InlineData("a b")]
    public void A_password_that_needs_quoting_comes_back_whole(string password)
    {
        char quote = password.Contains('"', StringComparison.Ordinal) ? '\'' : '"';
        string written = FirebirdReadConnectionString.Create("Data Source=db1;Database=alias;Password=" + quote + password + quote, Limit);

        Provider(written, "Password").Should().Be(password);
    }

    [Fact]
    public void A_value_no_connection_string_can_carry_is_refused_without_a_value_in_the_message()
    {
        FirebirdConnectionSettings settings = FirebirdConnectionSettings.Parse("Data Source=db1;Database=alias;Password=" + Secret);

        FirebirdWords.ConnectionStringNotCarried.Should().NotContain(Secret);
        settings.ToString().Should().Be("FirebirdConnectionSettings").And.NotContain(Secret);
    }

    [Theory]
    [InlineData("ServerType=Embedded;Client Library=C:\\fb\\fbclient.dll;Database=a.fdb;User=SYSDBA;Password=x", "C:\\fb\\fbclient.dll")]
    [InlineData("servertype=1;clientlibrary='/opt/my engine/libfbclient.so';Database=a.fdb;User=SYSDBA;Password=x", "/opt/my engine/libfbclient.so")]
    public void The_studios_string_of_an_embedded_source_keeps_the_embedded_engine_and_its_client_library(string host, string library)
    {
        FirebirdConnectionSettings settings = FirebirdConnectionSettings.Parse(host);
        string written = FirebirdReadConnectionString.Create(settings, Limit);

        settings.ClientLibrary.Should().Be(library);
        Provider(written, "ServerType").Should().Be(FbServerType.Embedded);
        Provider(written, "ClientLibrary").Should().Be(library);
        Provider(written, "Database").Should().Be("a.fdb");
        Provider(written, "Charset").Should().Be("UTF8");
        Provider(written, "NoDatabaseTriggers").Should().Be(true);
        Provider(written, "Pooling").Should().Be(false);
    }

    [Fact]
    public void A_string_that_names_no_client_library_takes_the_providers()
    {
        FirebirdConnectionSettings settings = FirebirdConnectionSettings.Parse("ServerType=Embedded;Database=a.fdb");

        settings.ClientLibrary.Should().Be((string) Provider("Database=a.fdb", "ClientLibrary")!);
        FirebirdReadConnectionString.Create(settings, Limit).Should().NotContain("client library");
    }

    [Fact]
    public void A_servers_string_is_written_without_a_server_type_or_a_client_library()
    {
        string written = FirebirdReadConnectionString.Create("Data Source=db1;Database=alias;ServerType=Default;Client Library=C:\\fb\\fbclient.dll", Limit);

        written.Should().NotContainEquivalentOf("server type").And.NotContainEquivalentOf("client library");
    }

    /// <summary>A semicolon left out before a password: nothing is opened with the string, and the refusal quotes nothing of it.</summary>
    [Theory]
    [InlineData("Data Source=db1;Database=a;User=app Password={0}")]
    [InlineData("Data Source=db1;Database=a;User=app Pwd={0}")]
    [InlineData("Data Source=127.0.0.1 Password={0};Database=a;User=app")]
    [InlineData("Data Source=db1;Database=a Password = {0};User=app")]
    [InlineData("Data Source=db1;Database=a;User=app;Password=x;Wire Crypt=Required Crypt Key={0}")]
    [InlineData("Data Source=db1;Database=a;User=app;Port=3051 Password={0}")]
    [InlineData("Data Source=db1;Database=a;User=app;Pooling=true Password={0}")]
    [InlineData("Data Source=db1;Database=a;User=app;Application Name=shop Password={0}")]
    public void A_value_that_holds_a_password_of_its_own_is_not_kept_and_nothing_is_opened(string form)
    {
        FirebirdConnectionSettings settings = FirebirdConnectionSettings.Parse(form.Replace("{0}", Secret, StringComparison.Ordinal));

        settings.RunsTogether.Should().BeTrue();
        settings.Kept().Should().NotContain(static x => x.Value.Contains(Secret, StringComparison.Ordinal));
        (settings.Host + settings.Database + settings.User).Should().NotContain(Secret);

        foreach (Action open in (Action[]) [() => FirebirdReadConnectionString.Create(settings, Limit), () => FirebirdStatisticsRunner.ConnectionString(settings)])
        {
            open.Should().Throw<FirebirdOpenException>().WithMessage(FirebirdWords.ConnectionStringRunsTogether);
        }

        FirebirdConnectionSettings.Parse("Data Source=db1;Database=a;User=app;Password=x").WithLoginOf(settings).RunsTogether.Should().BeTrue();
    }

    [Theory]
    [InlineData("Data Source=db1;Database=a;User=app;Password=a password=b")]
    [InlineData("Data Source=db1;Database=/data/password/a.fdb;User=pwd;Password=x")]
    public void A_password_may_hold_anything_and_a_name_may_say_password(string text) =>
        FirebirdConnectionSettings.Parse(text).RunsTogether.Should().BeFalse();

    /// <summary>The provider takes the server off the path and opens the local file of that path, in this process.</summary>
    [Theory]
    [InlineData("Database=db2/3051:/data/a.fdb", true)]
    [InlineData("Database=db2:/data/a.fdb", true)]
    [InlineData(@"Database=db2:C:\data\a.fdb", true)]
    [InlineData("Database=inet://db2:3051//data/a.fdb", true)]
    [InlineData("Database=inet:///data/a.fdb", true)]
    [InlineData("Database=//db2/a.fdb", true)]
    [InlineData("Database=//[::1]:3051/a.fdb", true)]
    [InlineData("Data Source=db2;Database=/data/a.fdb", false)]
    [InlineData(@"Database=C:\data\a.fdb", false)]
    [InlineData(@"Database=\\files\data\a.fdb", false)]
    public void Nothing_is_opened_with_the_embedded_engine_where_the_database_names_a_server(string where, bool server)
    {
        FirebirdConnectionSettings settings = FirebirdConnectionSettings.Parse(where + ";ServerType=Embedded;User=app;Password=x");

        settings.IsEmbedded.Should().BeTrue();

        foreach (Action open in (Action[]) [() => FirebirdReadConnectionString.Create(settings, Limit), () => FirebirdStatisticsRunner.ConnectionString(settings)])
        {
            if (server)
            {
                open.Should().Throw<FirebirdOpenException>().WithMessage(FirebirdWords.EmbeddedNamesServer);
            }
            else
            {
                open.Should().NotThrow();
            }
        }
    }

    [Fact]
    public void The_statistics_service_is_asked_where_the_reads_go_with_their_login_and_their_wire()
    {
        string written = FirebirdStatisticsRunner.ConnectionString(FirebirdConnectionSettings.Parse(
            "Database=db2/3051:/a.fdb;User=app;Password=pw;Role=r;Wire Crypt=Required;Compression=true;Crypt Key=a2V5;Pooling=true;Application Name=The App"));

        Provider(written, "DataSource").Should().Be("db2");
        Provider(written, "Port").Should().Be(3051);
        Provider(written, "Database").Should().Be("/a.fdb");
        Provider(written, "UserID").Should().Be("app");
        Provider(written, "Password").Should().Be("pw");
        Provider(written, "WireCrypt").Should().Be(FbWireCrypt.Required);
        Provider(written, "Compression").Should().Be(true);
        written.Should().Contain("crypt key=a2V5").And.NotContain("pooling").And.NotContain("The App");
    }

    /// <summary>The engine checks no password, and its services refuse an empty one.</summary>
    [Theory]
    [InlineData("ServerType=Embedded;Client Library=C:\\fb\\fbclient.dll;Database=a.fdb;User=app", "embedded")]
    [InlineData("ServerType=Embedded;Client Library=C:\\fb\\fbclient.dll;Database=a.fdb;User=app;Password=pw", "pw")]
    public void The_statistics_service_of_an_embedded_source_is_the_same_engines(string host, string password)
    {
        string written = FirebirdStatisticsRunner.ConnectionString(FirebirdConnectionSettings.Parse(host));

        Provider(written, "ServerType").Should().Be(FbServerType.Embedded);
        Provider(written, "ClientLibrary").Should().Be("C:\\fb\\fbclient.dll");
        Provider(written, "Password").Should().Be(password);
    }

    [Fact]
    public void The_consoles_login_gives_its_user_password_and_role_and_nothing_else()
    {
        FirebirdConnectionSettings source = FirebirdConnectionSettings.Parse("Data Source=db1;Port=3051;Database=/a.fdb;User=app;Password=apppw;Role=writers;Charset=WIN1252");
        FirebirdConnectionSettings login = FirebirdConnectionSettings.Parse("Data Source=other;Database=/b.fdb;User=reader;Password=readerpw");

        FirebirdConnectionSettings combined = source.WithLoginOf(login);

        Dictionary<string, string> kept = combined.Kept().ToDictionary(static x => x.Key, static x => x.Value);
        kept["user id"].Should().Be("reader");
        kept["password"].Should().Be("readerpw");
        kept.Should().NotContainKey("role name", "a login that names no role gets none of the source's");
        kept["data source"].Should().Be("db1");
        kept["initial catalog"].Should().Be("/a.fdb");
        kept["port number"].Should().Be("3051");
        combined.CharacterSet.Should().Be("WIN1252");
    }

    [Theory]
    [InlineData("Data Source=db1;Database=a", "Data Source=DB1;Database=b", true)]
    [InlineData("Data Source=db1;Database=a", "Database=db1:b", true)]
    [InlineData("Data Source=db1;Database=a", "Data Source=db1;Port=3050;Database=b", true)]
    [InlineData("Data Source=db1;Database=a", "Data Source=db2;Database=a", false)]
    [InlineData("Data Source=db1;Database=a", "Data Source=db1;Port=3051;Database=a", false)]
    [InlineData("Data Source=db1;Database=a", "Data Source=db1;Database=db2:a", false)]
    [InlineData("ServerType=Embedded;Database=a", "ServerType=Embedded;Database=b", true)]
    [InlineData("ServerType=Embedded;Data Source=localhost;Database=a", "Data Source=localhost;Database=a", false)]
    public void The_same_server_is_the_same_host_and_port(string first, string second, bool same)
    {
        FirebirdConnectionSettings.Parse(first).IsSameServer(FirebirdConnectionSettings.Parse(second)).Should().Be(same);
    }

    [Theory]
    [InlineData("ServerType=Embedded;Database=a.fdb", true)]
    [InlineData("servertype=embedded;Database=a.fdb", true)]
    [InlineData("ServerType=Default;Database=a.fdb", false)]
    [InlineData("ServerType=0;Database=a.fdb", false)]
    [InlineData("ServerType=1;Database=a.fdb", true)]
    public void The_embedded_engine_is_recognised_as_the_provider_reads_it(string text, bool embedded)
    {
        FirebirdConnectionSettings.Parse(text).IsEmbedded.Should().Be(embedded);
        (Provider(text, "ServerType")!.ToString() == "Embedded").Should().Be(embedded);
    }
}
