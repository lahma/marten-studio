using DataStudio.Database.Services;
using DataStudio.Marten.Services.Health.Checks;
using DataStudio.Marten.Services.Projections;
using DataStudio.Marten.Tests.Health;
using DataStudio.Services;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace DataStudio.Marten.Tests.Projections;

/// <summary>
/// The audit of D01's Explain (hard rule 5): each press of a visitor who may see the sessions is an entry of its own, whether it names them or fails, and a press of a
/// visitor below the activity gate is none. The store refuses every connection, so a read that is made throws; a read that answers is put into the shared cache first.
/// </summary>
public class HighWaterExplainAuditTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_press_whose_read_throws_is_a_failed_entry()
    {
        await using HealthHarness harness = Create();

        await FluentActions.Awaiting(() => PressAsync(harness)).Should().ThrowAsync<NpgsqlException>("the page puts the failure on screen");
        await FluentActions.Awaiting(() => PressAsync(harness)).Should().ThrowAsync<NpgsqlException>();

        IReadOnlyList<StudioActionLogEntry> ring = Ring(harness);
        ring.Should().HaveCount(2, "a press is asked for, never polled, so none is folded into the one before it");
        ring.Should().OnlyContain(static x => x.Outcome == StudioActionOutcome.Failed
            && x.Action == ProjectionDataService.ExplainAction
            && x.Target == ProjectionDataService.ExplainTarget
            && x.Capability == nameof(StudioCapability.ViewDatabaseActivity)
            && x.Message == "The Explain could not ask the database: the database could not be reached");
        ring[0].DatabaseScope().Should().BeEquivalentTo(harness.Scope, "the entry names the database as a whole");
    }

    [Fact]
    public async Task Each_press_that_finds_no_event_store_is_a_failed_entry()
    {
        await using HealthHarness harness = Create();
        await AnswerAsync(harness, Unavailable);

        (await PressAsync(harness)).Unavailable.Should().Be(Unavailable.Unavailable);
        await PressAsync(harness);

        Ring(harness).Select(static x => (x.Outcome, x.Action, x.Message)).Should().Equal(
            Enumerable.Repeat<(StudioActionOutcome, string, string?)>((StudioActionOutcome.Failed, ProjectionDataService.ExplainAction, Unavailable.Unavailable), 2));
    }

    [Fact]
    public async Task Each_press_that_names_a_session_is_an_entry_and_one_with_nothing_to_name_is_none()
    {
        await using HealthHarness harness = Create();
        await AnswerAsync(harness, Pinned(new HighWaterSuspect(4711, "app", "billing-api", null, Now.AddHours(-2), "active", null, null, null, true, true, null)));

        (await PressAsync(harness)).Sessions.Should().ContainSingle();
        await PressAsync(harness);

        Ring(harness).Select(static x => (x.Outcome, x.Target)).Should().Equal(
            (StudioActionOutcome.Succeeded, "high-water mark 41"), (StudioActionOutcome.Succeeded, "high-water mark 41"));

        await using HealthHarness nobody = Create();
        await AnswerAsync(nobody, Pinned());

        (await PressAsync(nobody)).IsPinned.Should().BeTrue();
        Ring(nobody).Should().BeEmpty("the read worked and named nobody");
    }

    /// <summary>Neither the capability alone nor the policy alone is the gate, and a press below it asks for counts, which the store policy allows.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task A_press_below_the_activity_gate_is_not_audited_whether_its_read_throws_or_answers(bool capability, bool policy)
    {
        await using HealthHarness throws = Create(capability);
        await using HealthHarness answers = Create(capability);
        throws.Policies.Allow(resource => policy || resource.Capability is null);
        answers.Policies.Allow(resource => policy || resource.Capability is null);
        await AnswerAsync(answers, Unavailable);

        await FluentActions.Awaiting(() => PressAsync(throws)).Should().ThrowAsync<NpgsqlException>();
        (await PressAsync(answers)).Unavailable.Should().NotBeNull();

        Ring(throws).Should().BeEmpty();
        Ring(answers).Should().BeEmpty();
    }

    [Fact]
    public async Task A_press_of_a_visitor_who_left_the_page_is_no_failure()
    {
        await using HealthHarness harness = Create();
        TaskCompletionSource<HighWaterExplainRead> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<HighWaterExplainRead> read = harness.Services.GetRequiredService<HighWaterExplainCache>().GetAsync(Key(harness), _ => pending.Task, Token);

        using CancellationTokenSource leaving = new();
        Task<HighWaterExplanation> press = PressAsync(harness, leaving.Token);
        await leaving.CancelAsync();

        await FluentActions.Awaiting(() => press).Should().ThrowAsync<OperationCanceledException>();
        Ring(harness).Should().BeEmpty();

        pending.SetResult(Unavailable);
        await read;
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 25, 9, 0, 0, TimeSpan.Zero);

    private static readonly HighWaterExplainRead Unavailable = new(EventStoreRelations.NoEventStoreReason, null, [], [], 0, []);

    /// <summary>A mark pinned at 41 for an hour, with a committed event waiting at 43 behind the number that is held.</summary>
    private static HighWaterExplainRead Pinned(params HighWaterSuspect[] sessions) =>
        new(null, new HighWaterReading(Now, 43, 41, Now.AddHours(-1), 41, Now.AddHours(-1), null, null, Now, 43), sessions, [], 0, []);

    private static HealthHarness Create(bool capability = true) =>
        HealthHarness.Create(studio: options => options.Capabilities = new MartenCapabilities { ViewDatabaseActivity = capability }, policies: true);

    private static string Key(HealthHarness harness) => harness.Scope.StoreKey + "|" + harness.Scope.DatabaseId;

    private static Task<HighWaterExplainRead> AnswerAsync(HealthHarness harness, HighWaterExplainRead read) =>
        harness.Services.GetRequiredService<HighWaterExplainCache>().GetAsync(Key(harness), _ => Task.FromResult(read), Token);

    private static Task<HighWaterExplanation> PressAsync(HealthHarness harness, CancellationToken? cancellationToken = null) =>
        harness.Circuit.GetRequiredService<IProjectionDataService>().ExplainHighWaterAsync(harness.Scope, cancellationToken ?? Token);

    private static IReadOnlyList<StudioActionLogEntry> Ring(HealthHarness harness) => harness.Services.GetRequiredService<StudioActionLogService>().GetLatest();
}
