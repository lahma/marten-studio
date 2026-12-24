using System.Collections;
using System.Data.Common;
using System.Reflection;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Tests.Support;

namespace DataStudio.Firebird.Tests.Sources;

/// <summary>
/// A database file opened without a server (<see cref="FirebirdOptions.AddDatabaseFile" />): the string it is read with, what a registration touches, and what a failure
/// to open says. No engine is here, so nothing is read from a file; the live suite's <c>EmbeddedTests</c> does that.
/// </summary>
public class FirebirdDatabaseFileTests
{
    private static readonly Type ProviderType = typeof(FbConnection).Assembly.GetType("FirebirdSql.Data.Common.ConnectionString", throwOnError: true)!;

    private static object? Provider(string text, string property)
    {
        object parsed = Activator.CreateInstance(ProviderType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [text], null)!;

        return ProviderType.GetProperty(property, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(parsed);
    }

    private static DbDataSource DataSourceOf(Action<FirebirdOptions> configure)
    {
        FirebirdOptions options = new();
        configure(options);
        using ServiceProvider services = new ServiceCollection().BuildServiceProvider();

        return options.DataSources.Should().ContainSingle().Subject.DataSource!(services);
    }

    [Theory]
    [InlineData("/data/shop.fdb")]
    [InlineData("C:\\copies\\shop.fdb")]
    [InlineData("C:\\my copies\\shop (old).fdb")]
    [InlineData("C:\\a;b\\shop.fdb")]
    [InlineData("C:\\a=b\\shop.fdb")]
    [InlineData("C:\\o'brien\\shop.fdb")]
    public void The_source_is_the_embedded_engine_over_the_file_as_written(string path)
    {
        string written = DataSourceOf(o => o.AddDatabaseFile("copy", path, "C:\\fb 5\\fbclient.dll")).ConnectionString;

        Provider(written, "ServerType").Should().Be(FbServerType.Embedded);
        Provider(written, "Database").Should().Be(path);
        Provider(written, "ClientLibrary").Should().Be("C:\\fb 5\\fbclient.dll");
        Provider(written, "UserID").Should().Be("SYSDBA");
        Provider(written, "Charset").Should().Be("UTF8");

        // A placeholder: the engine checks no password, and its statistics service refuses an empty one.
        ((string) Provider(written, "Password")!).Should().NotBeEmpty();

        // And what the studio reads it with says the same.
        FirebirdConnectionSettings settings = FirebirdConnectionSettings.Parse(written);
        settings.IsEmbedded.Should().BeTrue();
        settings.Database.Should().Be(path);
        settings.ClientLibrary.Should().Be("C:\\fb 5\\fbclient.dll");
    }

    [Fact]
    public void A_client_library_left_out_is_the_providers_default_name()
    {
        string written = DataSourceOf(o => o.AddDatabaseFile("copy", "/data/shop.fdb")).ConnectionString;

        FirebirdConnectionSettings.Parse(written).ClientLibrary.Should().Be((string) Provider("Database=a", "ClientLibrary")!);
    }

    [Fact]
    public void The_path_and_the_library_say_something_and_the_name_is_a_sources()
    {
        FirebirdOptions options = new();

        FluentActions.Invoking(() => options.AddDatabaseFile("copy", "  ")).Should().Throw<ArgumentException>().WithParameterName("path");
        FluentActions.Invoking(() => options.AddDatabaseFile("copy", null!)).Should().Throw<ArgumentNullException>().WithParameterName("path");
        FluentActions.Invoking(() => options.AddDatabaseFile("copy", "/data/a.fdb", " ")).Should().Throw<ArgumentException>().WithParameterName("clientLibrary");
        FluentActions.Invoking(() => options.AddDatabaseFile(" ", "/data/a.fdb")).Should().Throw<ArgumentException>().WithParameterName("name");
        options.DataSources.Should().BeEmpty();

        using ServiceProvider provider = FirebirdHost.Build(static o => o.AddDatabaseFile("Default", "/data/a.fdb"));
        FluentActions.Invoking(() => provider.GetRequiredService<IOptions<FirebirdOptions>>().Value)
            .Should().Throw<OptionsValidationException>().WithMessage("*cannot name a source 'default'*");
    }

    [Fact]
    public async Task Listing_a_file_opens_neither_it_nor_its_library_and_the_database_has_no_server()
    {
        using ServiceProvider host = FirebirdHost.Build(static o => o.AddDatabaseFile("copy", "/no/such/file.fdb", "/no/such/engine/fbclient"));
        using IServiceScope scope = host.CreateScope();
        StudioState state = scope.ServiceProvider.GetRequiredService<StudioState>();

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        state.ActiveScope!.StoreKey.Should().Be("copy");
        state.AvailableDatabases.Should().ContainSingle().Which.Server.Should().BeEmpty();
        AskedLibraries().Should().NotContain("/no/such/engine/fbclient");
    }

    /// <summary>The provider registers a call into every library it is asked for, to make when the process ends: for one that does not load, the process dies there.</summary>
    [Fact]
    public async Task A_library_that_does_not_load_is_said_and_the_provider_is_never_asked_for_it()
    {
        const string Library = "/no/such/engine/fbclient-never-asked";

        using ServiceProvider host = FirebirdHost.Build(o => o.AddDatabaseFile("copy", "/data/shop.fdb", Library));
        using IServiceScope scope = host.CreateScope();
        StudioState state = scope.ServiceProvider.GetRequiredService<StudioState>();
        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        FirebirdPageRead<FirebirdOverviewFacts> read = await scope.ServiceProvider.GetRequiredService<IFirebirdOverviewReader>()
            .ReadAsync(state.ActiveScope!, TestContext.Current.CancellationToken);

        read.Failure.Should().Be(FirebirdWords.OverviewUnreadable(FirebirdWords.ClientLibraryNotLoaded(Environment.Is64BitProcess)));
        AskedLibraries().Should().NotContain(Library);
    }

    [Theory]
    [InlineData(typeof(DllNotFoundException))]
    [InlineData(typeof(BadImageFormatException))]
    [InlineData(typeof(EntryPointNotFoundException))]
    public void A_library_the_provider_cannot_use_is_the_library_sentence(Type type)
    {
        Exception failure = (Exception) Activator.CreateInstance(type)!;

        FirebirdEmbedded.Explain(failure)!.Message.Should().Be(FirebirdWords.ClientLibraryNotLoaded(Environment.Is64BitProcess));
    }

    [Fact]
    public void Anything_else_keeps_its_own_words() => FirebirdEmbedded.Explain(new InvalidOperationException("x")).Should().BeNull();

    /// <summary>The status vectors the engines answer with: the code, then an argument's number or a code, then the code again with the sentence.</summary>
    [Theory]
    [InlineData(335544344, new[] { 335544344, 0, 0, 335544734, 2, 335544344 }, true, "NotThere")]
    [InlineData(335544344, new[] { 335544344, 0, 0, 335544734, 3, 335544344 }, true, "NotThere")]
    [InlineData(335544344, new[] { 335544344, 0, 0, 335544734, 2, 335544344 }, false, "NotThere")]
    [InlineData(335544344, new[] { 335544344, 0, 0, 335544734, 32, 335544344 }, true, "InUse")]
    [InlineData(335544344, new[] { 335544344, 0, 0, 335545107, 335544344 }, false, "InUse")]
    [InlineData(335544344, new[] { 335544344, 0, 0, 335544734, 5, 335544344 }, true, "NotWritable")]
    [InlineData(335544344, new[] { 335544344, 0, 0, 335544734, 13, 335544344 }, false, "NotWritable")]
    [InlineData(335544344, new[] { 335544344, 0, 0, 335544734, 32, 335544344 }, false, "NotRead")]
    [InlineData(335544344, new[] { 335544344, 0, 0, 335544736, 38, 335544344 }, true, "NotRead")]
    [InlineData(335544344, new[] { 335544344 }, true, "NotRead")]
    [InlineData(335544352, new[] { 335544352, 0, 0, 0, 335544352 }, true, "NotWritable")]
    [InlineData(335544323, new[] { 335544323, 0, 335544323 }, true, "NotADatabase")]
    [InlineData(335544373, new[] { 335544373, 0, 13, 335544382, 0, 335544373 }, false, "System")]
    public void A_failure_to_open_is_said_by_its_code(int code, int[] vector, bool windows, string expected)
    {
        string sentence = expected switch
        {
            "NotThere" => FirebirdWords.DatabaseFileNotThere,
            "InUse" => FirebirdWords.DatabaseFileInUse,
            "NotWritable" => FirebirdWords.DatabaseFileNotWritable,
            "NotRead" => FirebirdWords.DatabaseFileNotRead,
            "NotADatabase" => FirebirdWords.DatabaseFileNotADatabase,
            _ => FirebirdWords.EngineRefusedByTheSystem,
        };

        FirebirdEmbedded.Words(code, vector, windows).Should().Be(sentence);
    }

    [Fact]
    public void A_file_of_another_generation_says_both_versions_when_the_server_gives_them()
    {
        FirebirdEmbedded.Words(335544379, [335544379, 0, 13, 1, 12, 2, 335544379], windows: true)
            .Should().Be(FirebirdWords.DatabaseFileOfAnotherGeneration(13, 1, 12, 2)).And.Contain("13.1").And.Contain("12.2");

        FirebirdEmbedded.Words(335544379, [335544379], windows: true).Should().Be(FirebirdWords.DatabaseFileOfAnUnknownGeneration);
    }

    [Fact]
    public void Another_code_has_no_sentence_of_this() => FirebirdEmbedded.Words(335544321, [335544321], windows: true).Should().BeNull();

    /// <summary>The names the provider has been asked to load, from its own cache.</summary>
    private static IEnumerable<string> AskedLibraries()
    {
        Type factory = typeof(FbConnection).Assembly.GetType("FirebirdSql.Data.Client.Native.FbClientFactory", throwOnError: true)!;
        object cache = factory.GetField("cache", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

        return ((IDictionary) cache).Keys.Cast<string>();
    }
}
