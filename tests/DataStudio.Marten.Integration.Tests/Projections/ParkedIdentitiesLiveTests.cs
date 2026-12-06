using DataStudio.Database.Services;
using DataStudio.Marten.Integration.Tests.Health;
using DataStudio.Postgres.Services.Health;
using ParkedIdentityQuery = DataStudio.StoreKit.Services.Projections.ParkedIdentityQuery;

using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;
using JasperFx.MultiTenancy;

using Marten;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Npgsql;

using static DataStudio.Marten.Integration.Tests.Health.DaemonSweeps;

namespace DataStudio.Marten.Integration.Tests.Projections;

/// <summary>An aggregate an async projection builds from <see cref="ParkingNoted" />, which throws on a poisoned one: the daemon parks that stream's identity.</summary>
public sealed class ParkingTally
{
    /// <summary>The stream.</summary>
    public Guid Id { get; set; }

    /// <summary>How many events it applied.</summary>
    public int Count { get; set; }

    /// <summary>Counts the event, or fails on a poisoned one.</summary>
    /// <param name="noted">The event.</param>
    public void Apply(ParkingNoted noted)
    {
        ArgumentNullException.ThrowIfNull(noted);

        if (noted.Poison)
        {
            throw new InvalidOperationException("ParkingTally cannot apply a poisoned event: " + noted.Note);
        }

        Count++;
    }
}

/// <summary>An event <see cref="ParkingTally" /> counts, or fails on.</summary>
/// <param name="Poison">Whether applying it throws.</param>
/// <param name="Note">What the failure says.</param>
public sealed record ParkingNoted(bool Poison, string Note = "");

/// <summary>
/// Task x6sz, live: Marten 10's parked identities, read-only - the daemon really parks an identity (Marten 10's default error policy), and the studio's service lists it, counts it per
/// tenant, finds it as D11 and, where the event schema has no table, says so and creates nothing.
/// </summary>
/// <remarks>The projection is a snapshot of one stream, because a parked identity is a stream's: an <c>EventProjection</c> has none and pauses its shard instead.</remarks>
public class ParkedIdentitiesLiveTests(PostgresFixture postgres)
{
    private const string Projection = "ParkingTally";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static void Park(StoreOptions options)
    {
        options.Events.AddEventType<ParkingNoted>();
        options.Projections.Snapshot<ParkingTally>(SnapshotLifecycle.Async);

        // Marten 10's defaults, said out loud: the failing identity is parked and the projection runs on.
        options.Projections.Errors.ApplyErrors = ProjectionErrorAction.Park;
        options.Projections.Errors.SerializationErrors = ProjectionErrorAction.Park;
    }

    private static void ParkConjoined(StoreOptions options)
    {
        Park(options);
        options.Events.TenancyStyle = TenancyStyle.Conjoined;
        options.Policies.AllDocumentsAreMultiTenanted();
    }

    private static async Task AppendAsync(IDocumentStore store, string? tenant, int poisoned)
    {
        await using IDocumentSession session = tenant is null ? store.LightweightSession() : store.LightweightSession(tenant);

        for (int i = 0; i < poisoned; i++)
        {
            session.Events.StartStream(Guid.NewGuid(), new ParkingNoted(false), new ParkingNoted(true, "stream " + (i + 1)));
        }

        await session.SaveChangesAsync(Token);
    }

    private static async Task<T> ReadAsync<T>(DaemonHealthHost host, Func<IParkedIdentityDataService, Task<T>> call)
    {
        await using AsyncServiceScope circuit = host.Services.CreateAsyncScope();
        return await call(circuit.ServiceProvider.GetRequiredService<IParkedIdentityDataService>());
    }

    private static async Task<ParkedCounts> WaitForParkedAsync(DaemonHealthHost host, StudioScope scope, long atLeast)
    {
        ParkedCounts counts = ParkedCounts.NotCreated;

        await ProjectionsFixture.WaitForAsync(
            async () =>
            {
                counts = await ReadAsync(host, service => service.GetCountsAsync(scope, Token));
                return counts.CountOf(Projection) >= atLeast;
            },
            atLeast + " identities of " + Projection + " to be parked",
            TimeSpan.FromSeconds(90),
            Token);

        return counts;
    }

    /// <summary>
    /// A failing identity under Marten 10's defaults: the daemon parks it, and the service counts it for its projection and shard and lists it with its exception type and message -
    /// the projection's shard still running, no dead letter written.
    /// </summary>
    [PostgresFact]
    [HealthFires("D11")]
    public async Task A_failing_identity_is_parked_counted_listed_and_found_by_D11()
    {
        await using DaemonHealthHost host = await DaemonHealthHost.StartAsync(postgres, "x6sz_parked", seed: false, store: Park);
        await host.WaitForDaemonAsync();

        await AppendAsync(host.Store, null, poisoned: 1);

        ParkedCounts counts = await WaitForParkedAsync(host, host.Scope, 1);

        counts.Availability.Should().Be(ParkedAvailability.Available);
        counts.Error.Should().BeNull();
        counts.Rows.Should().ContainSingle().Which.Should().Match<ParkedCount>(x => x.ProjectionName == Projection && x.Count == 1 && x.OldestParkedAt != null);
        counts.CountOf(Projection).Should().Be(1);
        counts.CountOf(Projection, counts.Rows[0].ShardKey).Should().Be(1);

        ParkedIdentityPage page = await ReadAsync(host, service => service.ListAsync(host.Scope, new ParkedIdentityQuery { ProjectionName = Projection }, Token));

        page.Availability.Should().Be(ParkedAvailability.Available);
        page.HasMore.Should().BeFalse();
        ParkedIdentityRow row = page.Rows.Should().ContainSingle().Subject;
        row.ProjectionName.Should().Be(Projection);
        row.ExceptionType.Should().Contain(nameof(InvalidOperationException));
        row.ExceptionMessage.Should().Contain("ParkingTally cannot apply a poisoned event: stream 1");
        row.Identity.Should().NotBeNullOrWhiteSpace();
        row.FirstFailingSequence.Should().BeGreaterThan(0);
        row.ParkedAt.Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(-10));

        // Another projection's name lists nothing, and the shard narrows the list.
        (await ReadAsync(host, service => service.ListAsync(host.Scope, new ParkedIdentityQuery { ProjectionName = "Other" }, Token))).Rows.Should().BeEmpty();
        (await ReadAsync(host, service => service.ListAsync(host.Scope, new ParkedIdentityQuery { ProjectionName = Projection, ShardKey = "nope" }, Token))).Rows.Should().BeEmpty();
        (await ReadAsync(host, service => service.ListAsync(host.Scope, new ParkedIdentityQuery { ProjectionName = Projection, ShardKey = row.ShardKey }, Token))).Rows.Should().ContainSingle();

        // The failure is a parked identity and not a dead letter, and the projection reads as running to everything else.
        await using (IQuerySession session = host.Store.QuerySession())
        {
            (await session.Query<DeadLetterEvent>().CountAsync(Token)).Should().Be(0);
        }

        HealthFinding finding = Findings(await host.SweepAsync(), "D11").Should().ContainSingle(x => x.Subject == Projection).Subject;
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Evidence.Should().Contain(x => x.Label == "Parked now" && x.Value == "1");
        finding.Link!.Route.Should().Be("marten/projections/parked");

        host.Logs.WarningsOrWorse.Should().BeEmpty();
    }

    /// <summary>
    /// An older version's leftover rows stay in <c>mt_parked_identities</c> until Marten ejects the version: they are not the projection's, so neither the counts, the list nor D11 hold them. And a place
    /// beyond the end says where the last page starts.
    /// </summary>
    [PostgresFact]
    public async Task An_older_versions_leftover_rows_are_not_counted_and_a_place_beyond_the_end_knows_the_last_page()
    {
        await using DaemonHealthHost host = await DaemonHealthHost.StartAsync(postgres, "x6sz_versions", seed: false, store: Park);
        await host.WaitForDaemonAsync();

        // The leftover first, and the wait on the list (which holds the current version only), so that the counts are read once, fresh, with both rows in the table: the counts are cached for a second.
        await using (NpgsqlConnection connection = await postgres.OpenAsync(Token))
        await using (NpgsqlCommand insert = new(
            "insert into \"" + host.EventSchema + "\".\"mt_parked_identities\" (projection_name, projection_version, shard_key, tenant_id, identity, identity_type, first_failing_seq, resume_after, failure_category, parked_at) "
            + "values (@name, 7, 'All', '*DEFAULT*', 'a-leftover', 'Guid', 1, 0, 'Apply', transaction_timestamp())",
            connection))
        {
            insert.Parameters.AddWithValue("name", Projection);
            await insert.ExecuteNonQueryAsync(Token);
        }

        await AppendAsync(host.Store, null, poisoned: 1);

        await ProjectionsFixture.WaitForAsync(
            async () => (await ReadAsync(host, service => service.ListAsync(host.Scope, new ParkedIdentityQuery { ProjectionName = Projection }, Token))).Rows.Count >= 1,
            "the poisoned stream's identity to be parked",
            TimeSpan.FromSeconds(90),
            Token);

        ParkedCounts counts = await ReadAsync(host, service => service.GetCountsAsync(host.Scope, Token));
        counts.CountOf(Projection).Should().Be(1, "version 7 is not the version the store registers");

        ParkedIdentityPage page = await ReadAsync(host, service => service.ListAsync(host.Scope, new ParkedIdentityQuery { ProjectionName = Projection }, Token));
        page.Rows.Should().ContainSingle().Which.Identity.Should().NotBe("a-leftover");

        Findings(await host.SweepAsync(), "D11").Should().ContainSingle(x => x.Subject == Projection)
            .Which.Evidence.Should().Contain(x => x.Label == "Parked now" && x.Value == "1");

        // A place at or beyond the end finds nothing, and knows where the last page starts.
        ParkedIdentityPage beyond = await ReadAsync(host, service => service.ListAsync(host.Scope, new ParkedIdentityQuery { ProjectionName = Projection, Offset = 100 }, Token));
        beyond.Rows.Should().BeEmpty();
        beyond.LastPageOffset.Should().Be(0);
        beyond.Total.Should().Be(1, "past the end of the one identity parked");

        // A projection the store does not register has no current version, so nothing of it is listed - though a row of that name is in the table (it would be listed, were the guard not there).
        await using (NpgsqlConnection connection = await postgres.OpenAsync(Token))
        await using (NpgsqlCommand insert = new(
            "insert into \"" + host.EventSchema + "\".\"mt_parked_identities\" (projection_name, projection_version, shard_key, tenant_id, identity, identity_type, first_failing_seq, resume_after, failure_category, parked_at) "
            + "values ('NotRegistered', 1, 'All', '*DEFAULT*', 'not-registered-row', 'Guid', 1, 0, 'Apply', transaction_timestamp())",
            connection))
        {
            await insert.ExecuteNonQueryAsync(Token);
        }

        ParkedIdentityPage notRegistered = await ReadAsync(host, service => service.ListAsync(host.Scope, new ParkedIdentityQuery { ProjectionName = "NotRegistered" }, Token));
        notRegistered.Rows.Should().BeEmpty();
        notRegistered.Availability.Should().Be(ParkedAvailability.UnknownProjection, "a name the store has no projection by is said so, never \"nothing parked\"");
        (await ReadAsync(host, service => service.ListAsync(host.Scope, new ParkedIdentityQuery { ProjectionName = "NoSuchProjection" }, Token))).Availability.Should().Be(ParkedAvailability.UnknownProjection);
    }

    /// <summary>
    /// The counts stop at their cap and say so: one group more than the cap is read to know, the cap's worth is kept, and <see cref="ParkedCounts.Truncated" /> is set - never a silent cut that would leave
    /// the projections after it with no badge.
    /// </summary>
    [PostgresFact]
    public async Task Counts_beyond_the_cap_are_cut_and_say_so()
    {
        await using DaemonHealthHost host = await DaemonHealthHost.StartAsync(postgres, "x6sz_cap", seed: false, mode: null, store: Park);

        await using (NpgsqlConnection connection = await postgres.OpenAsync(Token))
        await using (NpgsqlCommand insert = new(
            "insert into \"" + host.EventSchema + "\".\"mt_parked_identities\" (projection_name, projection_version, shard_key, tenant_id, identity, identity_type, first_failing_seq, resume_after, failure_category, parked_at) "
            + "select @name, 1, 'shard-' || g, '*DEFAULT*', 'identity-' || g, 'Guid', 1, 0, 'Apply', transaction_timestamp() from generate_series(1, @groups) g",
            connection))
        {
            insert.Parameters.AddWithValue("name", Projection);
            insert.Parameters.AddWithValue("groups", DataStudio.StoreKit.Services.Projections.ParkedIdentityLimits.MaxCountGroups + 1);
            await insert.ExecuteNonQueryAsync(Token);
        }

        ParkedCounts counts = await ReadAsync(host, service => service.GetCountsAsync(host.Scope, Token));

        counts.Truncated.Should().BeTrue();
        counts.Rows.Should().HaveCount(DataStudio.StoreKit.Services.Projections.ParkedIdentityLimits.MaxCountGroups);
    }

    /// <summary>The page size is clamped and one more row than the page answers "is there another page".</summary>
    [PostgresFact]
    public async Task The_list_pages_with_one_row_more_than_the_page()
    {
        await using DaemonHealthHost host = await DaemonHealthHost.StartAsync(postgres, "x6sz_paging", seed: false, store: Park);
        await host.WaitForDaemonAsync();

        await AppendAsync(host.Store, null, poisoned: 3);
        await WaitForParkedAsync(host, host.Scope, 3);

        ParkedIdentityPage first = await ReadAsync(host, service => service.ListAsync(host.Scope, new ParkedIdentityQuery { ProjectionName = Projection, PageSize = 2 }, Token));
        ParkedIdentityPage second = await ReadAsync(host, service => service.ListAsync(host.Scope, new ParkedIdentityQuery { ProjectionName = Projection, PageSize = 2, Offset = 2 }, Token));

        first.Rows.Should().HaveCount(2);
        first.HasMore.Should().BeTrue();
        second.Rows.Should().ContainSingle();
        second.HasMore.Should().BeFalse();
        first.Rows.Concat(second.Rows).Select(static x => x.Identity).Should().OnlyHaveUniqueItems();
        first.Rows.Select(static x => x.ParkedAt).Should().BeInDescendingOrder();
    }

    /// <summary>
    /// Two tenants in one conjoined database: a scope pinned to one sees only that tenant's identities, in the counts and in the list, and the scope that pins none sees all.
    /// </summary>
    [PostgresFact]
    public async Task A_tenant_pinned_scope_sees_only_its_own_tenants_identities()
    {
        await using DaemonHealthHost host = await DaemonHealthHost.StartAsync(postgres, "x6sz_tenants", seed: false, store: ParkConjoined);
        await host.WaitForDaemonAsync();

        await AppendAsync(host.Store, "acme", poisoned: 1);
        await AppendAsync(host.Store, "globex", poisoned: 2);

        ParkedCounts everyone = await WaitForParkedAsync(host, host.Scope, 3);
        everyone.CountOf(Projection).Should().Be(3, "an unpinned scope is the database's");

        StudioScope acme = host.Scope with { TenantId = "acme" };
        StudioScope globex = host.Scope with { TenantId = "globex" };

        (await ReadAsync(host, service => service.GetCountsAsync(acme, Token))).CountOf(Projection).Should().Be(1);
        (await ReadAsync(host, service => service.GetCountsAsync(globex, Token))).CountOf(Projection).Should().Be(2);

        ParkedIdentityPage acmes = await ReadAsync(host, service => service.ListAsync(acme, new ParkedIdentityQuery { ProjectionName = Projection }, Token));
        acmes.Rows.Should().ContainSingle().Which.TenantId.Should().Be("acme");

        ParkedIdentityPage globexes = await ReadAsync(host, service => service.ListAsync(globex, new ParkedIdentityQuery { ProjectionName = Projection }, Token));
        globexes.Rows.Should().HaveCount(2).And.OnlyContain(static x => x.TenantId == "globex");

        (await ReadAsync(host, service => service.ListAsync(host.Scope, new ParkedIdentityQuery { ProjectionName = Projection }, Token)))
            .Rows.Select(static x => x.TenantId).Should().BeEquivalentTo(["acme", "globex", "globex"]);
    }

    /// <summary>
    /// A database whose event schema has no <c>mt_parked_identities</c> (a 9.x database before the 10 migration): <see cref="ParkedAvailability.NotCreated" /> for counts and list, no
    /// finding from D11 and no warning in the log - and the whole run, sweep included, creates nothing: the catalog is the same after as before.
    /// </summary>
    [PostgresFact]
    [HealthQuiet("D11")]
    public async Task A_schema_with_no_parked_table_is_not_created_and_the_studio_creates_nothing()
    {
        const string schema = "x6sz_notcreated";

        await using DaemonHealthHost host = await DaemonHealthHost.StartAsync(postgres, schema, mode: null, seed: false, store: Park);

        await using (NpgsqlConnection connection = await postgres.OpenAsync(Token))
        await using (NpgsqlCommand drop = new("drop table \"" + host.EventSchema + "\".\"mt_parked_identities\"", connection))
        {
            await drop.ExecuteNonQueryAsync(Token);
        }

        IReadOnlySet<string> before = await HealthSweepProbe.SnapshotAsync(postgres, schema, host.EventSchema);

        ParkedCounts counts = await ReadAsync(host, service => service.GetCountsAsync(host.Scope, Token));
        ParkedIdentityPage page = await ReadAsync(host, service => service.ListAsync(host.Scope, new ParkedIdentityQuery { ProjectionName = Projection }, Token));
        HealthSweep sweep = await host.SweepAsync();

        counts.Availability.Should().Be(ParkedAvailability.NotCreated);
        counts.Error.Should().BeNull("an expected state is not a failure");
        page.Availability.Should().Be(ParkedAvailability.NotCreated);
        page.Error.Should().BeNull();
        Findings(sweep, "D11").Should().BeEmpty();
        Result(sweep, "D11").Outcome.Should().Be(HealthCheckOutcome.Checked);

        (await HealthSweepProbe.SnapshotAsync(postgres, schema, host.EventSchema)).Should().BeEquivalentTo(before, "a read creates nothing (hard rule 14)");
        host.Logs.Lines.Where(static x => x.Level >= LogLevel.Information).Should().BeEmpty("an expected state logs nothing above Debug");
    }
}
