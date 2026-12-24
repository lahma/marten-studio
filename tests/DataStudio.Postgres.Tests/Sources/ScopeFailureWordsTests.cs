using System.Runtime.CompilerServices;

using DataStudio.Database.Services.Database;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using DataStudio.Database.Services;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Database.Services.Relationships;

namespace DataStudio.Postgres.Tests.Sources;

/// <summary>
/// H1, item 9 (the second-pass review of the database browser and Relationships against D27): resolving a scope can itself
/// query the database - a host's list of databases, a dynamic tenancy, tenant discovery - and Postgres' words about such a
/// read can name a schema this visitor's gate withholds. No gate has been read yet to mask them with, so they are withheld,
/// with only the SQLSTATE said, as the Schema screen withholds a failure's text it cannot check (D27); and the browser
/// answers with a value, never by throwing at the page.
/// </summary>
public class ScopeFailureWordsTests
{
    /// <summary>The schema Postgres names, which this visitor's gate would withhold.</summary>
    private const string Withheld = "tenant_directory";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_scope_that_fails_to_resolve_in_the_database_is_a_value_that_names_no_schema()
    {
        await using ServiceProvider provider = Services();
        await using AsyncServiceScope circuit = provider.CreateAsyncScope();

        StudioScope scope = new("tenants", "acme", null);

        IDatabaseObjectService objects = circuit.ServiceProvider.GetRequiredService<IDatabaseObjectService>();

        DatabaseBrowserOverview overview = await objects.GetOverviewAsync(scope, Token);
        overview.Refusal.Should().Be(DatabaseRefusal.Unavailable);
        overview.Reason.Should().Contain("42P01").And.NotContain(Withheld, "Postgres' words are withheld: no gate was read to mask them");

        DatabaseObjectDetail detail = await objects.GetObjectAsync(scope, "public", "orders", Token);
        detail.Refusal.Should().Be(DatabaseRefusal.Unavailable);
        detail.Reason.Should().Contain("42P01").And.NotContain(Withheld);

        RelationshipGraph graph = await circuit.ServiceProvider.GetRequiredService<IRelationshipDataService>().GetGraphAsync(scope, Token);
        graph.Error.Should().Contain("42P01").And.NotContain(Withheld, "the Relationships screen withholds them the same way");
    }

    /// <summary>The anti-vacuity half: the studio's own sentences, which name nothing the visitor did not type, are said as they are.</summary>
    [Fact]
    public void The_studios_own_sentences_are_said_as_they_are_and_Postgres_words_only_past_a_gate()
    {
        RelationshipReads.Describe(StudioSentence.NotFound("No data source is registered under 'x'."), gate: null, PostgresText.Instance, PostgresEngine.ForRole())
            .Should().Be("No data source is registered under 'x'.");

        DatabaseObjectService.ScopeReadFailure(Named(), PostgresEngine.ForRole(), PostgresText.Instance).Should().Contain("42P01").And.NotContain(Withheld);
        RelationshipReads.Describe(Named(), gate: null, PostgresText.Instance, PostgresEngine.ForRole()).Should().Contain("42P01").And.NotContain(Withheld);
    }

    /// <summary>
    /// H1b and D33: a host's <see cref="IPostgresDatabaseSource" /> that throws anything but a database's own refusal - an
    /// <see cref="InvalidOperationException" />, a <see cref="TimeoutException" /> - has its type said and never its words, which
    /// can hold a connection string.
    /// </summary>
    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(TimeoutException))]
    public async Task A_hosts_words_about_its_list_never_reach_the_page(Type type)
    {
        Exception thrown = (Exception) Activator.CreateInstance(type, HostWords)!;
        await using ServiceProvider provider = Services(() => thrown);
        await using AsyncServiceScope circuit = provider.CreateAsyncScope();

        StudioScope scope = new("tenants", "acme", null);
        IDatabaseObjectService objects = circuit.ServiceProvider.GetRequiredService<IDatabaseObjectService>();

        DatabaseBrowserOverview overview = await objects.GetOverviewAsync(scope, Token);
        overview.Refusal.Should().Be(DatabaseRefusal.Unavailable);
        ShouldSayTheTypeAlone(overview.Reason, type);

        DatabaseObjectDetail detail = await objects.GetObjectAsync(scope, "public", "orders", Token);
        ShouldSayTheTypeAlone(detail.Reason, type);

        RelationshipGraph graph = await circuit.ServiceProvider.GetRequiredService<IRelationshipDataService>().GetGraphAsync(scope, Token);
        ShouldSayTheTypeAlone(graph.Error, type);

        DatabaseObjectService.ScopeReadFailure(thrown, PostgresEngine.ForRole(), PostgresText.Instance).Should().Be(
            "The scope could not be resolved: " + type.Name + " was thrown");
    }

    /// <summary>
    /// RVH-FIX: a host's <see cref="KeyNotFoundException" />, which the resolver wraps like any other of its failures, is the host's
    /// once unwrapped - not the studio's refusal, whose KeyNotFoundException is said as it is. The page says the resolver's sentence, which names the source, as Tables does.
    /// </summary>
    [Fact]
    public void A_hosts_wrapped_KeyNotFoundException_reaches_Relationships_as_the_resolvers_sentence_with_its_type()
    {
        KeyNotFoundException host = new(HostWords);
        StudioStoreUnavailableException wrapped = new("tenants", "its databases could not be listed: " + StudioHostFailure.Words(host, PostgresText.Instance), "data source", host);

        RelationshipReads.Describe(wrapped, gate: null, PostgresText.Instance, PostgresEngine.ForRole())
            .Should().Be(wrapped.Message).And.Contain("tenants").And.Contain("KeyNotFoundException was thrown").And.NotContain("pg-secret-7");

        // The studio's own refusal, unwrapped, is still said as it is.
        RelationshipReads.Describe(StudioSentence.NotFound("No data source is registered under 'x'."), gate: null, PostgresText.Instance, PostgresEngine.ForRole())
            .Should().Be("No data source is registered under 'x'.");
    }

    /// <summary>What a host's list says when it fails: a secret a page must not carry.</summary>
    private const string HostWords = "the tenant directory is down: Host=10.0.0.7;Password=pg-secret-7";

    private static void ShouldSayTheTypeAlone(string? reason, Type type)
    {
        reason.Should().NotBeNull();
        reason.Should().Contain(type.Name + " was thrown").And.NotContain("pg-secret-7").And.NotContain("directory");
    }

    private static PostgresException Named() =>
        new("relation \"" + Withheld + ".databases\" does not exist", "ERROR", "ERROR", "42P01");

    private static ServiceProvider Services(Func<Exception>? failure = null)
    {
        TestAuthenticationStateProvider users = new();
        users.SignIn("operator");

        ServiceCollection services = new();
        services.AddLogging();
        services.AddDataStudio().AddPostgres(options => options.AddDatabaseSource("tenants", _ => new FailingSource(failure ?? Named)));
        services.AddScoped<AuthenticationStateProvider>(_ => users);

        return services.BuildServiceProvider();
    }

    /// <summary>A host's database source whose list fails - by default, a query that Postgres refuses, naming a schema.</summary>
    private sealed class FailingSource(Func<Exception> failure) : IPostgresDatabaseSource
    {
        public async IAsyncEnumerable<string> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            throw failure();
#pragma warning disable CS0162 // An iterator needs a yield to be one.
            yield break;
#pragma warning restore CS0162
        }

        public ValueTask<NpgsqlDataSource?> GetDataSourceAsync(string name, CancellationToken cancellationToken) =>
            ValueTask.FromResult<NpgsqlDataSource?>(null);
    }
}
