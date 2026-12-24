using System.Globalization;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>
/// The console's login (D58) against the server: which login runs, what a restricted one sees of the catalog the reach check reads, and what it may do with the
/// functions the check cannot judge.
/// </summary>
public abstract class ConsoleLoginTests(FirebirdServer server)
{
    private const string CurrentUser = "select current_user from rdb$database";

    [FirebirdFact]
    public async Task The_console_runs_as_the_data_sources_login_against_the_sources_own_database()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "login");
        using ServiceProvider services = new ServiceCollection().BuildServiceProvider();

        FirebirdDatabase unchanged = Login(null, services).Apply(probe.Source);

        // Only the user, password and role are taken: the database that data source names is another, which does not exist.
        string elsewhere = new FbConnectionStringBuilder(probe.Database.Reader) { Database = "/var/lib/firebird/data/nowhere.fdb" }.ConnectionString;
        FirebirdDatabase own = Login(elsewhere, services).Apply(probe.Source);

        unchanged.Should().BeSameAs(probe.Source);
        own.Target.Should().Be(probe.Source.Target);
        (await ScalarAsync(unchanged, CurrentUser)).Should().Be(FirebirdServer.Owner);
        (await ScalarAsync(own, CurrentUser)).Should().Be(FirebirdServer.Reader);
        (await ScalarAsync(probe.Source, CurrentUser)).Should().Be(FirebirdServer.Owner, "the browser never uses the console's login");
    }

    [FirebirdFact]
    public async Task A_console_data_source_that_names_another_server_is_refused_before_anything_is_sent_there()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "elsewhere");
        using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        FbConnectionStringBuilder other = new(probe.Database.Reader);
        other.Port = other.Port == 65000 ? 65001 : 65000;

        FluentActions.Invoking(() => Login(other.ConnectionString, services).Apply(probe.Source))
            .Should().Throw<FirebirdConsoleLoginException>().WithMessage(FirebirdWords.ConsoleDataSourceAnotherServer);
    }

    [FirebirdFact]
    public async Task A_restricted_login_reads_the_same_catalog_for_the_reach_check_as_the_owner()
    {
        // A console run reads the map as the login it runs under: a login that saw less of the catalog than the owner would be let past what the owner is refused.
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "catalog");
        using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        FirebirdDatabase own = Login(probe.Database.Reader, services).Apply(probe.Source);

        FirebirdReachRows asOwner = await ProbeDatabase.Reader().ReadAsync(probe.Source, FirebirdReachQueries.ReadRowsAsync, CancellationToken.None);
        FirebirdReachRows asReader = await ProbeDatabase.Reader().ReadAsync(own, FirebirdReachQueries.ReadRowsAsync, CancellationToken.None);

        asOwner.Dependencies.Should().NotBeEmpty();
        asOwner.Routines.Should().Contain(static x => x.Source != null);
        asReader.Should().BeEquivalentTo(asOwner);
    }

    [FirebirdFact]
    public async Task A_dynamic_SQL_function_is_refused_without_a_console_login_and_left_to_its_grants_with_one()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "dynamic");
        using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        FirebirdDatabase own = Login(probe.Database.Reader, services).Apply(probe.Source);
        await FirebirdServer.ExecuteAsync(probe.Database.Owner, "grant execute on function f_dyn to user studio_ro");
        const string Statement = "select f_dyn() from rdb$database";
        string before = await probe.StateAsync();

        (FirebirdCheckResult without, _) = await probe.RunCheckedAsync(Statement);
        without.Refusal.Should().Be(FirebirdRefusal.CannotJudge);

        // With a login of its own the check lets it through, and what the function may do is that login's business: it has no usage of the sequence.
        (FirebirdCheckResult with, string? error) = await probe.RunCheckedAsync(Statement, hasConsoleLogin: true, own);
        with.Allowed.Should().BeTrue();
        error.Should().NotBeNull();
        (await probe.StateAsync()).Should().Be(before);

        // Anti-vacuity: the same statement advances the sequence once the login may.
        await FirebirdServer.ExecuteAsync(probe.Database.Owner, "grant usage on sequence s1 to user studio_ro");
        (_, string? granted) = await probe.RunCheckedAsync(Statement, hasConsoleLogin: true, own);
        granted.Should().BeNull();
        (await probe.StateAsync()).Should().NotBe(before);
    }

    private static FirebirdConsoleLogin Login(string? connectionString, IServiceProvider services)
    {
        FirebirdOptions options = new();

        if (connectionString is not null)
        {
            options.ConsoleDataSource = _ => FirebirdClientFactory.Instance.CreateDataSource(connectionString);
        }

        return new FirebirdConsoleLogin(Options.Create(options), new FirebirdSourceRegistry(new ServiceCollection(), services));
    }

    private static Task<string> ScalarAsync(FirebirdDatabase database, string sql) =>
        ProbeDatabase.Reader().ReadAsync(
            database,
            async (session, token) => Convert.ToString(await session.CreateCommand(sql).ExecuteScalarAsync(token), CultureInfo.InvariantCulture)!.Trim(),
            CancellationToken.None);
}

/// <summary>The console's login on the default server.</summary>
[Collection(FirebirdCollections.Default)]
public sealed class DefaultConsoleLoginTests(DefaultFirebird server) : ConsoleLoginTests(server);

/// <summary>The console's login on Firebird 4.</summary>
[Collection(FirebirdCollections.V4)]
public sealed class Firebird4ConsoleLoginTests(Firebird4 server) : ConsoleLoginTests(server);

/// <summary>The console's login on Firebird 3.</summary>
[Collection(FirebirdCollections.V3)]
public sealed class Firebird3ConsoleLoginTests(Firebird3 server) : ConsoleLoginTests(server);
