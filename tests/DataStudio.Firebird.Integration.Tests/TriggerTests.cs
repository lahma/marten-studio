using System.Globalization;

using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>
/// The application's database triggers (D58): the studio asks for them to be off, a login that may not ask gets them fired, and the reader says which happened.
/// </summary>
public abstract class TriggerTests(FirebirdServer server)
{
    private const string Read = "select count(*) from t";

    [FirebirdFact]
    public async Task An_on_connect_trigger_writes_nothing_for_the_owner_and_fires_for_a_login_that_may_not_switch_it_off()
    {
        TestDatabase database = await CreateAsync(
            "onconnect",
            "create trigger trg_connect on connect as begin insert into hits values (current_user); end");
        FirebirdDatabase owner = new("owner", database.Owner, null);
        FirebirdDatabase sysdba = new("sysdba", database.Sysdba, null);
        FirebirdDatabase reader = new("reader", database.Reader, null);
        FirebirdReader studio = ProbeDatabase.Reader();
        long before = await HitsAsync(database);

        (await CountAsync(studio, owner)).Should().Be(1);
        (await CountAsync(studio, sysdba)).Should().Be(1);
        (await HitsAsync(database)).Should().Be(before);
        studio.TriggerStateOf(owner).Should().Be(FirebirdTriggerState.Off);
        studio.TriggerStateOf(sysdba).Should().Be(FirebirdTriggerState.Off);

        (await CountAsync(studio, reader)).Should().Be(1);
        (await CountAsync(studio, reader)).Should().Be(1);
        studio.TriggerStateOf(reader).Should().Be(FirebirdTriggerState.Fire);
        (await HitsAsync(database)).Should().Be(before + 2, "the trigger fires once for each of that login's reads");
        studio.TriggerStateOf(owner).Should().Be(FirebirdTriggerState.Off, "one login's refusal says nothing of another's");
    }

    [FirebirdFact]
    public async Task An_on_transaction_start_trigger_that_writes_leaves_the_owner_reading_and_tells_the_other_login_why_it_cannot()
    {
        TestDatabase database = await CreateAsync(
            "ontransaction",
            "create trigger trg_start on transaction start as begin insert into hits values (current_user); end");
        FirebirdDatabase owner = new("owner", database.Owner, null);
        FirebirdDatabase reader = new("reader", database.Reader, null);
        FirebirdReader studio = ProbeDatabase.Reader();
        long before = await HitsAsync(database);

        (await CountAsync(studio, owner)).Should().Be(1);
        (await HitsAsync(database)).Should().Be(before);

        await FluentActions.Awaiting(() => CountAsync(studio, reader))
            .Should().ThrowAsync<FirebirdTriggerBlockedException>().WithMessage(FirebirdWords.TransactionTriggerFailed);
        (await HitsAsync(database)).Should().Be(before);
    }

    private async Task<TestDatabase> CreateAsync(string name, string trigger)
    {
        TestDatabase database = await server.CreateDatabaseAsync(name);

        // The trigger last, so that it does not fire for what makes the database.
        foreach (string sql in new[]
                 {
                     "create table t (id int)",
                     "create table hits (who varchar(63))",
                     "insert into t values (1)",
                     "grant select on t to user studio_ro",
                     "grant insert on hits to user studio_ro",
                     trigger,
                 })
        {
            await FirebirdServer.ExecuteAsync(database.Owner, sql);
        }

        return database;
    }

    private static Task<long> CountAsync(FirebirdReader reader, FirebirdDatabase database) =>
        reader.ReadAsync(
            database,
            static async (session, token) => Convert.ToInt64(await session.CreateCommand(Read).ExecuteScalarAsync(token), CultureInfo.InvariantCulture),
            CancellationToken.None);

    /// <summary>The rows the trigger wrote, read with the triggers off.</summary>
    private static async Task<long> HitsAsync(TestDatabase database) =>
        Convert.ToInt64(await FirebirdServer.ScalarAsync(database.Observer, "select count(*) from hits"), CultureInfo.InvariantCulture);
}

/// <summary>The triggers on the default server.</summary>
[Collection(FirebirdCollections.Default)]
public sealed class DefaultTriggerTests(DefaultFirebird server) : TriggerTests(server);

/// <summary>The triggers on Firebird 4.</summary>
[Collection(FirebirdCollections.V4)]
public sealed class Firebird4TriggerTests(Firebird4 server) : TriggerTests(server);

/// <summary>The triggers on Firebird 3.</summary>
[Collection(FirebirdCollections.V3)]
public sealed class Firebird3TriggerTests(Firebird3 server) : TriggerTests(server);
