using DataStudio.Database.Services;
using DataStudio.Postgres.Tests.Components;
using DataStudio.Services;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Postgres.Tests.Database;

/// <summary>
/// The database kit's audit of the reads of activity: an entry for how a read went, another only once it goes another way, and each database and each read on its own.
/// </summary>
public class DatabaseActivityAuditTests
{
    private static readonly StudioScope Orders = new("default", "orders", null);

    [Fact]
    public async Task An_entry_is_written_when_the_outcome_changes_and_the_caller_is_told()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        DatabaseActivityAudit audit = new(context.Services.GetRequiredService<StudioActionLog>());

        bool Read(StudioActionOutcome outcome) => audit.Record(Orders, "Read", "sessions", outcome, "As the page says it.");

        Read(StudioActionOutcome.Failed).Should().BeTrue();
        Read(StudioActionOutcome.Failed).Should().BeFalse("the page polls");
        Read(StudioActionOutcome.Succeeded).Should().BeTrue();
        Read(StudioActionOutcome.Succeeded).Should().BeFalse();
        Read(StudioActionOutcome.Failed).Should().BeTrue("a read that worked has stopped working");

        IReadOnlyList<StudioActionLogEntry> entries = Ring(context);

        entries.Select(static x => x.Outcome).Should().Equal(StudioActionOutcome.Failed, StudioActionOutcome.Succeeded, StudioActionOutcome.Failed);
        entries.Should().OnlyContain(static x => x.Action == "Read" && x.Target == "sessions" && x.Message == "As the page says it."
            && x.Capability == nameof(StudioCapability.ViewDatabaseActivity) && x.DatabaseScope()!.DatabaseId == "orders");
    }

    [Fact]
    public async Task Another_store_database_target_or_read_is_an_entry_of_its_own()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        DatabaseActivityAudit audit = new(context.Services.GetRequiredService<StudioActionLog>());

        bool Read(StudioScope whole, string target, string? read = null) => audit.Record(whole, "Read", target, StudioActionOutcome.Succeeded, "Read.", read);

        Read(Orders, "sessions").Should().BeTrue();
        Read(Orders with { StoreKey = "billing" }, "sessions").Should().BeTrue();
        Read(Orders with { DatabaseId = "archive" }, "sessions").Should().BeTrue();
        Read(Orders, "the pool's peak").Should().BeTrue();
        Read(Orders, "the plan of statement 7", "plan 7").Should().BeTrue();
        Read(Orders, "the plan of statement 7, of connection 12", "plan 7").Should().BeFalse("it is the same read, whose target says more now");

        Ring(context).Should().HaveCount(5);
    }

    private static IReadOnlyList<StudioActionLogEntry> Ring(PostgresComponentContext context) =>
        context.Services.GetRequiredService<StudioActionLogService>().GetLatest();
}
