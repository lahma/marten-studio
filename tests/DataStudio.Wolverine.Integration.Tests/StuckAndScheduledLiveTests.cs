using Bunit;

using DataStudio.Wolverine.Integration.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Wolverine;
using Wolverine.Postgresql;

using TestContext = Xunit.TestContext;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>
/// Stuck messages and Scheduled messages on a real PostgreSQL (D57), the rows put there through Wolverine's own inbox and outbox: inbox rows owned by a node that does not exist and older than the stale time, rows released by
/// their node, outbox rows no node owns (some written before the stale time and some after), and scheduled messages that are due and that are not. Each finding's count and list, the scheduled list with its filters and its
/// grouping, and the due count equal what was seeded, and the ids are the seeded ones. Host (a): one database, <c>Serverless</c> durability so that no agent claims, recovers or releases what a test seeds, and short stale times.
/// </summary>
public class StuckAndScheduledLiveTests(WolverineFixture fixture)
{
    private static readonly TimeSpan Stale = TimeSpan.FromMinutes(10);

    private static async Task BackdateAsync(string connection, string table, IEnumerable<Guid> ids)
    {
        string list = string.Join(",", ids.Select(static x => "'" + x.ToString("D") + "'"));

        await WolverineFixture.ExecuteAsync(connection, $"update wolverine.{table} set \"timestamp\" = now() - interval '1 hour' where id in ({list})", TestContext.Current.CancellationToken);
    }

    [WolverineFact]
    public async Task Each_finding_counts_and_lists_what_was_seeded_and_the_stale_times_decide_which_rows_are_stuck()
    {
        string connection = await fixture.CreateDatabaseAsync("wm7_stuck", TestContext.Current.CancellationToken);
        using IHost host = await LiveWolverine.StartAsync(options =>
        {
            options.PersistMessagesWithPostgresql(connection, "wolverine");
            options.Durability.InboxStaleTime = Stale;
            options.Durability.OutboxStaleTime = Stale;
        });

        try
        {
            WolverineStoreEntry store = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;
            SeedProbe probe = new(store);

            // Incoming: two held by a node that does not exist for longer than the stale time, two released by their node, and one held by a node a moment ago (not stuck).
            Guid[] heldLong = [await probe.IncomingAsync(123), await probe.IncomingAsync(123)];
            Guid[] released = [await probe.IncomingAsync(0), await probe.IncomingAsync(0)];
            Guid heldNow = await probe.IncomingAsync(123);
            await BackdateAsync(connection, "wolverine_incoming_envelopes", heldLong);

            // Outgoing: three owned by no node, two written before the stale time and one after, and one owned by a node (not stuck).
            Guid[] oldOutgoing = [await probe.OutgoingAsync(0), await probe.OutgoingAsync(0)];
            Guid freshOutgoing = await probe.OutgoingAsync(0);
            Guid owned = await probe.OutgoingAsync(123);
            await BackdateAsync(connection, "wolverine_outgoing_envelopes", oldOutgoing);

            // Scheduled: two due and one not.
            Guid[] due = [await probe.ScheduledAsync("Seeded.Reminder", TimeSpan.FromHours(-2)), await probe.ScheduledAsync("Seeded.Reminder", TimeSpan.FromHours(-1))];
            Guid later = await probe.ScheduledAsync("Seeded.Expiry", TimeSpan.FromHours(1));

            using WolverineShellContext context = LiveWolverine.Context(host);
            WolverineStuckReport report = await context.Services.GetRequiredService<WolverineStuckMessagesService>().ReadAsync(store, TestContext.Current.CancellationToken);

            (report.Settings.InboxStaleTime, report.Settings.OutboxStaleTime, report.Settings.RunsAgent).Should().Be((Stale, Stale, false), "Serverless runs no agent, and the stale times are the application's");
            report.Settings.ScheduledJobPollingTime.Should().NotBeNull("the poll interval is read from the application's durability settings");
            report.Findings.Select(static x => (x.Kind, x.Count)).Should().Equal(
                (WolverineStuckKind.IncomingNotHandled, 4),
                (WolverineStuckKind.OutgoingNotSent, 2),
                (WolverineStuckKind.ScheduledPastDue, 2));
            report.Findings[0].Rows.Select(static x => x.Id).Should().BeEquivalentTo([.. heldLong, .. released]);
            report.Findings[0].Rows.Select(static x => x.Id).Should().NotContain(heldNow);
            report.Findings[0].Rows.Select(static x => x.OwnerId).Should().BeEquivalentTo([123, 123, 0, 0]);
            report.Findings[1].Rows.Select(static x => x.Id).Should().BeEquivalentTo(oldOutgoing).And.NotContain([freshOutgoing, owned]);
            report.Findings[2].Rows.Select(static x => x.Id).Should().BeEquivalentTo(due).And.NotContain(later);
            report.Findings[2].Rows.Should().OnlyContain(static x => x.Time < DateTimeOffset.UtcNow);

            var page = LiveWolverine.RenderStuck(context);
            page.Find(".ms-fact-line").TextContent.Should().Contain("4").And.Contain("2");
            page.FindAll("details.ms-finding-row").Should().HaveCount(3);
            page.FindAll("details.ms-finding-row")[0].QuerySelectorAll("tbody tr").Should().HaveCount(4);
            page.Find(".ms-line-disclosure-text").TextContent.Should().Contain("runs no durability agent");
            page.Find(".ms-about").TextContent.Should().Contain("inbox stale time: 10 minutes");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task The_scheduled_list_its_filters_its_grouping_and_the_due_count_equal_what_was_seeded()
    {
        string connection = await fixture.CreateDatabaseAsync("wm7_scheduled", TestContext.Current.CancellationToken);
        using IHost host = await LiveWolverine.StartAsync(options => options.PersistMessagesWithPostgresql(connection, "wolverine"));

        try
        {
            WolverineStoreEntry store = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;
            SeedProbe probe = new(store);

            Guid reminderOne = await probe.ScheduledAsync("Seeded.Reminder", TimeSpan.FromHours(-2));
            Guid reminderTwo = await probe.ScheduledAsync("Seeded.Reminder", TimeSpan.FromHours(-1));
            Guid expiry = await probe.ScheduledAsync("Seeded.Expiry", TimeSpan.FromHours(1));
            Guid report = await probe.ScheduledAsync("Seeded.Report", TimeSpan.FromHours(5));

            using WolverineShellContext context = LiveWolverine.Context(host);
            WolverineScheduledMessagesService service = context.Services.GetRequiredService<WolverineScheduledMessagesService>();
            CancellationToken token = TestContext.Current.CancellationToken;

            WolverineScheduledPage all = (await service.ListAsync(store, new WolverineScheduledFilter(), token)).Value!;

            all.Total.Should().Be(4);
            all.DueNow.Should().Be(2, "the store implements the durability pass's inbox source");
            all.Rows.Select(static x => x.Id).Should().Equal([reminderOne, reminderTwo, expiry, report], "ordered by their due time");
            all.Rows.Select(static x => x.PastDue).Should().Equal(true, true, false, false);
            all.ShowsSource.Should().BeFalse();

            (await service.ListAsync(store, new WolverineScheduledFilter { From = DateTimeOffset.UtcNow, To = DateTimeOffset.UtcNow.AddHours(2) }, token)).Value!.Rows.Select(static x => x.Id).Should().Equal(expiry);

            WolverineScheduledGroups groups = (await service.GroupsAsync(store, token)).Value!;

            groups.Groups.Select(static x => (x.MessageType, x.Count)).Should().Equal(("Seeded.Reminder", 2), ("Seeded.Expiry", 1), ("Seeded.Report", 1));
            groups.DueNow.Should().Be(2);

            var page = LiveWolverine.RenderScheduled(context);
            page.FindAll("table.ms-table tbody tr").Should().HaveCount(4);
            page.Find(".ms-fact-line").TextContent.Should().Contain("4").And.Contain("2");
            page.FindAll(".ms-chip-warning").Should().HaveCount(2);
            LiveWolverine.RenderScheduled(context, "?type=Seeded.Reminder").FindAll("table.ms-table tbody tr").Should().HaveCount(4, "an old address's type is ignored: no message type is ever sent to Wolverine");
            LiveWolverine.RenderScheduled(context, "?group=type").FindAll("table.ms-table tbody tr").Should().HaveCount(3);
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// What a PostgreSQL store's own scheduled query returns of a message is what the opened row shows (D57): the id, and the saga id (read from the stored body) and the group id (its own column), which a message that has them is drawn with.
    /// The query selects no sent time and leaves "can be cancelled" at Wolverine's default, so the row shows neither: a sent time would read "Not recorded" for every row, and a default is not an answer.
    /// </summary>
    [Fact]
    public async Task A_scheduled_message_opens_to_its_id_and_the_saga_and_group_ids_the_store_returns_and_to_no_sent_time_or_cancellability()
    {
        string connection = await fixture.CreateDatabaseAsync("wm7_scheduled_open", TestContext.Current.CancellationToken);
        using IHost host = await LiveWolverine.StartAsync(options => options.PersistMessagesWithPostgresql(connection, "wolverine"));

        try
        {
            WolverineStoreEntry store = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;
            SeedProbe probe = new(store);

            Guid linked = await probe.ScheduledAsync("Seeded.Reminder", TimeSpan.FromHours(1), "saga-live-7", "booking/live-42");
            Guid plain = await probe.ScheduledAsync("Seeded.Expiry", TimeSpan.FromHours(2));

            using WolverineShellContext context = LiveWolverine.Context(host);
            var page = LiveWolverine.RenderScheduled(context);

            page.FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().Equal("Due", "Message type", "Address", "Attempts", "Details");
            page.FindAll("table.ms-table tbody button[aria-expanded]").Should().HaveCount(2);

            await page.InvokeAsync(() => page.FindAll("table.ms-table tbody button[aria-expanded]")[0].ClickAsync());
            await page.InvokeAsync(() => page.FindAll("table.ms-table tbody button[aria-expanded]")[1].ClickAsync());

            page.WaitForAssertion(() => page.FindAll("div[role=group]").Should().HaveCount(2));
            AngleSharp.Dom.IElement first = page.FindAll("div[role=group]")[0];
            AngleSharp.Dom.IElement second = page.FindAll("div[role=group]")[1];
            string[] firstFacts = [.. first.QuerySelectorAll(".ms-kv-row").Select(static x => x.QuerySelector(".ms-kv-key")!.TextContent.Trim() + ": " + x.QuerySelector(".ms-kv-value")!.TextContent.Trim())];

            firstFacts.Should().HaveCount(3);
            firstFacts[0].Should().StartWith("Envelope id: " + linked.ToString("D"));
            firstFacts[1].Should().Be("Saga id: saga-live-7");
            firstFacts[2].Should().Be("Group id: booking/live-42");
            second.QuerySelector("code")!.TextContent.Should().Be(plain.ToString("D"));
            second.TextContent.Should().Contain("Wolverine's query returns no saga id and no group id for this message.");

            foreach (AngleSharp.Dom.IElement opened in new[] { first, second })
            {
                opened.TextContent.Should().NotContain("Sent at").And.NotContain("Not recorded").And.NotContain("cancel", "Wolverine's own query leaves it at its default for a store's rows, so the page shows none");
            }

            page.Markup.Should().NotContain("Sent at");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Seeds one envelope at a time through Wolverine's own inbox and outbox.</summary>
    /// <param name="store">The store.</param>
    private sealed class SeedProbe(WolverineStoreEntry store)
    {
        public Task<Guid> IncomingAsync(int owner) => LiveWolverine.SeedEnvelopeAsync(store.MessageStore, EnvelopeStatus.Incoming, owner, "Seeded.Incoming");

        public Task<Guid> OutgoingAsync(int owner) => LiveWolverine.SeedEnvelopeAsync(store.MessageStore, EnvelopeStatus.Outgoing, owner, "Seeded.Outgoing");

        public Task<Guid> ScheduledAsync(string type, TimeSpan from, string? sagaId = null, string? groupId = null) => LiveWolverine.SeedEnvelopeAsync(store.MessageStore, EnvelopeStatus.Scheduled, 0, type, DateTimeOffset.UtcNow + from, sagaId, groupId);
    }
}
