using System.Text.Json;

using Fisher;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Events;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Services.Events;

using StreamState = DataStudio.StoreKit.Services.Events.StreamState;

namespace DataStudio.Fisher.Tests.Services.Events;

/// <summary>
/// Time travel, the stepper and the compaction dialog's reads over a real Fisher file: the events read with the module's own SQL, built into events with the store's own public pieces, and folded with
/// Fisher's own aggregator - no session opened.
/// </summary>
public class FisherAggregateServiceTests
{
    private static readonly string LedgerType = typeof(StepLedger).FullName!;

    private static StudioScope Scope(string? tenant = null) => new("default", "store.db", tenant);

    private static ServiceProvider Host(FisherStepFile file, FisherStepFile.Mode mode = FisherStepFile.Mode.Plain) =>
        FisherHost.Build(null, services => services.AddFisher(o => FisherStepFile.Configure(o, file.FilePath, mode)));

    private static FisherAggregateService ServiceOf(IServiceScope scope) =>
        new(scope.ServiceProvider.GetRequiredService<FisherScope>(), scope.ServiceProvider.GetRequiredService<FisherReadSession>(), scope.ServiceProvider.GetRequiredService<IDatabaseSettings>());

    private static async Task<(FisherStepFile File, ServiceProvider Host, IServiceScope Scope, FisherAggregateService Service)> OpenAsync(
        FisherStepFile.Mode mode = FisherStepFile.Mode.Plain, FisherStepFile.Mode? readAs = null)
    {
        FisherStepFile file = await FisherStepFile.CreateAsync(mode);
        await file.StopStoreAsync();
        ServiceProvider host = Host(file, readAs ?? mode);
        IServiceScope scope = host.CreateScope();

        return (file, host, scope, ServiceOf(scope));
    }

    private static string Property(string? json, string name)
    {
        json.Should().NotBeNull();
        using JsonDocument document = JsonDocument.Parse(json!);

        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value.ToString();
            }
        }

        return "<absent>";
    }

    [Fact]
    public async Task The_ledger_is_offered_as_a_single_stream_projection_with_its_name()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            IReadOnlyList<AggregateTypeCandidate> candidates = await service.ListAggregateCandidatesAsync(Scope(), TestContext.Current.CancellationToken);

            AggregateTypeCandidate ledger = candidates.Should().ContainSingle(x => x.Type == typeof(StepLedger) && x.Source == AggregateCandidateSource.SingleStreamProjection).Subject;
            ledger.FullName.Should().Be(LedgerType);
            ledger.ProjectionName.Should().NotBeNullOrEmpty();
        }
    }

    [Fact]
    public async Task Time_travel_folds_a_stream_to_a_version_and_to_the_end_with_the_streams_id_on_it()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            AggregateSnapshot whole = await service.AggregateAtVersionAsync(Scope(), "ledger-1", LedgerType, 0, TestContext.Current.CancellationToken);
            AggregateSnapshot atTwo = await service.AggregateAtVersionAsync(Scope(), "ledger-1", LedgerType, 2, TestContext.Current.CancellationToken);

            whole.Found.Should().BeTrue();
            Property(whole.Json, "Balance").Should().Be("22");
            Property(whole.Json, "Owner").Should().Be("ada");
            Property(whole.Json, "Id").Should().Be("ledger-1");
            atTwo.Found.Should().BeTrue();
            Property(atTwo.Json, "Balance").Should().Be("10");
        }
    }

    [Fact]
    public async Task Time_travel_says_why_there_is_no_aggregate()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            CancellationToken token = TestContext.Current.CancellationToken;

            (await service.AggregateAtVersionAsync(Scope(), "ledger-1", LedgerType, 99, token)).Should().Match<AggregateSnapshot>(x => !x.Found && x.Reason == AggregateMissingReason.VersionPastEnd && x.StreamVersion == 4);
            (await service.AggregateAtVersionAsync(Scope(), "nobody", LedgerType, 0, token)).Reason.Should().Be(AggregateMissingReason.StreamMissing);
            (await service.AggregateAtVersionAsync(Scope(), "ledger-archived", LedgerType, 0, token)).Reason.Should().Be(AggregateMissingReason.StreamArchived);
            (await service.AggregateAtVersionAsync(Scope(), "ledger-closed", LedgerType, 0, token)).Should().Match<AggregateSnapshot>(x => !x.Found && x.Reason == AggregateMissingReason.NoAggregate && x.StreamVersion == 3);
            (await service.AggregateAtVersionAsync(Scope(), "ledger-closed", LedgerType, 2, token)).Found.Should().BeTrue();
        }
    }

    [Fact]
    public async Task Time_travel_refuses_a_type_the_store_does_not_offer_and_an_id_it_cannot_address_and_never_resolves_the_text()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            CancellationToken token = TestContext.Current.CancellationToken;

            AggregateSnapshot unknown = await service.AggregateAtVersionAsync(Scope(), "ledger-1", "System.IO.File, System.Runtime", 0, token);
            AggregateSnapshot empty = await service.AggregateAtVersionAsync(Scope(), string.Empty, LedgerType, 0, token);

            unknown.Error!.Message.Should().Contain("is not one of this store's aggregate types");
            empty.Error!.Message.Should().Be(FisherWords.ReplayStreamIdNotUsable(isGuid: false));
        }
    }

    [Fact]
    public async Task A_projection_that_throws_is_a_failure_with_what_it_threw()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            AggregateSnapshot snapshot = await service.AggregateAtVersionAsync(Scope(), "ledger-bad", LedgerType, 0, TestContext.Current.CancellationToken);

            snapshot.Found.Should().BeFalse();
            snapshot.Error!.Message.Should().Contain("InvalidOperationException").And.Contain("negative deposit");
        }
    }

    [Fact]
    public async Task The_stepper_shows_the_aggregate_after_each_event_and_what_changed()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            StreamStepWindow window = await service.StepAsync(Scope(), "ledger-1", LedgerType, 1, TestContext.Current.CancellationToken);

            window.Error.Should().BeNull();
            window.Steps.Should().HaveCount(4);
            window.Mode.Should().Be(AggregateStepMode.EventByEvent);
            window.HasMore.Should().BeFalse();
            window.HasEarlier.Should().BeFalse();
            window.Steps.Select(static x => x.Version).Should().Equal(1, 2, 3, 4);
            window.Steps.Select(x => Property(x.StateJson, "Balance")).Should().Equal("0", "10", "15", "22");
            window.Steps[1].EventTypeName.Should().Be("step_deposited");
            window.Steps[1].EventJson.Should().Contain("10");
            window.Steps[1].Changes.Should().Be(1);
            window.StateBeforeJson.Should().BeNull();
        }
    }

    [Fact]
    public async Task The_stepper_pages_a_long_stream_twenty_events_at_a_time()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            CancellationToken token = TestContext.Current.CancellationToken;

            StreamStepWindow first = await service.StepAsync(Scope(), "ledger-long", LedgerType, 1, token);
            StreamStepWindow second = await service.StepAsync(Scope(), "ledger-long", LedgerType, 25, token);

            first.Steps.Should().HaveCount(20);
            first.HasMore.Should().BeTrue();
            second.Steps.Select(static x => x.Version).Should().Equal(21, 22, 23, 24, 25);
            second.HasMore.Should().BeFalse();
            second.HasEarlier.Should().BeTrue();
            Property(second.StateBeforeJson, "Balance").Should().Be("19");
            Property(second.Steps[^1].StateJson, "Balance").Should().Be("24");
        }
    }

    [Fact]
    public async Task The_stepper_stops_at_the_event_that_threw_and_a_window_past_the_end_is_the_last_one()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            CancellationToken token = TestContext.Current.CancellationToken;

            StreamStepWindow bad = await service.StepAsync(Scope(), "ledger-bad", LedgerType, 1, token);
            StreamStepWindow past = await service.StepAsync(Scope(), "ledger-1", LedgerType, 500, token);

            bad.StoppedAt.Should().Be(3);
            bad.Steps.Should().HaveCount(3);
            bad.Steps[^1].Failure.Should().NotBeNull();
            bad.Steps[^1].Failure!.Message.Should().Be("negative deposit");
            past.Steps.Select(static x => x.Version).Should().Equal(1, 2, 3, 4);
        }
    }

    [Fact]
    public async Task A_stream_that_is_not_there_or_is_archived_or_closed_is_a_reason_not_an_empty_window()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            CancellationToken token = TestContext.Current.CancellationToken;

            (await service.StepAsync(Scope(), "nobody", LedgerType, 1, token)).Missing.Should().Be(AggregateMissingReason.StreamMissing);
            (await service.StepAsync(Scope(), "ledger-archived", LedgerType, 1, token)).Missing.Should().Be(AggregateMissingReason.StreamArchived);

            StreamStepWindow closed = await service.StepAsync(Scope(), "ledger-closed", LedgerType, 1, token);
            closed.Steps.Select(static x => x.Version).Should().Equal(1, 2, 3);
            closed.Steps[^1].StateJson.Should().BeNull("the closing event deleted the aggregate");
        }
    }

    [Fact]
    public async Task The_search_finds_the_next_event_that_changed_a_value_or_threw()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            CancellationToken token = TestContext.Current.CancellationToken;

            StepSearch next = await service.FindNextChangeAsync(Scope(), "ledger-1", LedgerType, 2, "balance", token);
            StepSearch none = await service.FindNextChangeAsync(Scope(), "ledger-1", LedgerType, 1, "owner", token);
            StepSearch failed = await service.FindNextChangeAsync(Scope(), "ledger-bad", LedgerType, 2, "owner", token);
            StepSearch blank = await service.FindNextChangeAsync(Scope(), "ledger-1", LedgerType, 0, "  ", token);

            next.FoundVersion.Should().Be(3);
            none.FoundVersion.Should().BeNull();
            none.ScannedThrough.Should().Be(4);
            failed.FoundVersion.Should().Be(3);
            failed.FoundFailure.Should().BeTrue();
            blank.Refusal.Should().Be(FisherWords.StepSearchNeedsAPath);
        }
    }

    [Fact]
    public async Task The_stepper_names_the_dead_letters_that_name_its_events()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            StreamStepWindow before = await service.StepAsync(Scope(), "ledger-1", LedgerType, 1, TestContext.Current.CancellationToken);
            long sequence = before.Steps[2].Sequence;

            await using (Microsoft.Data.Sqlite.SqliteConnection connection = new("Data Source=" + file.FilePath + ";Pooling=False"))
            {
                await connection.OpenAsync(TestContext.Current.CancellationToken);
                await using Microsoft.Data.Sqlite.SqliteCommand insert = connection.CreateCommand();
                insert.CommandText =
                    "insert into fi_dead_letters (id, projection_name, shard_name, event_sequence, tenant_id, exception_type, exception_message, timestamp) "
                    + "values ('" + Guid.NewGuid().ToString("D") + "', 'ledger', 'All', " + sequence.ToString(System.Globalization.CultureInfo.InvariantCulture) + ", '*DEFAULT*', 'System.Exception', 'boom', '2026-12-01T00:00:00.000Z')";
                await insert.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
            }

            StreamStepWindow after = await service.StepAsync(Scope(), "ledger-1", LedgerType, 1, TestContext.Current.CancellationToken);

            after.DeadLetterNote.Should().BeNull();
            after.Steps[2].DeadLetters.Should().ContainSingle().Which.ExceptionMessage.Should().Be("boom");
            after.Steps[1].DeadLetters.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task A_projection_that_asks_for_a_session_is_folded_without_one_and_the_step_shows_what_it_threw()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            StreamStepWindow window = await service.StepAsync(Scope(), "ledger-1", typeof(StepSessionLedger).FullName!, 1, TestContext.Current.CancellationToken);

            window.Error.Should().BeNull();
            window.Steps[0].Failure.Should().BeNull();
            window.Steps[1].Failure.Should().NotBeNull("Data Studio opens no session, so the projection's own code gets none");
            window.Steps[1].Failure!.ExceptionType.Should().Be("System.NullReferenceException");
            window.StoppedAt.Should().Be(2);
        }
    }

    [Fact]
    public async Task A_binary_event_folds_when_its_serializer_is_registered_and_is_refused_by_name_when_it_is_not()
    {
        FisherStepFile file = await FisherStepFile.CreateAsync();
        await using (file)
        {
            await file.StopStoreAsync();

            using (ServiceProvider plain = Host(file))
            using (IServiceScope scope = plain.CreateScope())
            {
                AggregateSnapshot folded = await ServiceOf(scope).AggregateAtVersionAsync(Scope(), "ledger-binary", LedgerType, 0, TestContext.Current.CancellationToken);

                Property(folded.Json, "Note").Should().Be("stamped");
            }

            using (ServiceProvider without = Host(file, FisherStepFile.Mode.NoBinarySerializer))
            using (IServiceScope scope = without.CreateScope())
            {
                AggregateSnapshot refused = await ServiceOf(scope).AggregateAtVersionAsync(Scope(), "ledger-binary", LedgerType, 0, TestContext.Current.CancellationToken);

                refused.Found.Should().BeFalse();
                refused.Error!.Message.Should().Contain("binary body").And.Contain("step_stamped");
            }
        }
    }

    [Fact]
    public async Task An_event_the_store_upcasts_is_refused_not_folded_as_it_was_stored()
    {
        FisherStepFile file = await FisherStepFile.CreateAsync();
        await using (file)
        {
            await file.StopStoreAsync();
            using ServiceProvider host = Host(file, FisherStepFile.Mode.Upcasting);
            using IServiceScope scope = host.CreateScope();

            StreamStepWindow window = await ServiceOf(scope).StepAsync(Scope(), "ledger-1", LedgerType, 1, TestContext.Current.CancellationToken);

            window.Error.Should().NotBeNull();
            window.Error!.Message.Should().Contain("upcasts").And.Contain("step_deposited");
        }
    }

    [Fact]
    public async Task An_event_type_the_store_does_not_map_is_refused_and_never_registered_on_the_store()
    {
        FisherStepFile file = await FisherStepFile.CreateAsync();
        await using (file)
        {
            await file.StopStoreAsync();
            using ServiceProvider host = Host(file, FisherStepFile.Mode.Unmapped);
            using IServiceScope scope = host.CreateScope();
            FisherAggregateService service = ServiceOf(scope);
            string tally = typeof(StepTally).FullName!;

            AggregateSnapshot snapshot = await service.AggregateAtVersionAsync(Scope(), "ledger-1", tally, 0, TestContext.Current.CancellationToken);

            snapshot.Found.Should().BeFalse();
            snapshot.Error!.Message.Should().Contain("is not mapped in this process");

            IDocumentStore store = scope.ServiceProvider.GetRequiredService<FisherStoreRegistry>().TryResolve(
                scope.ServiceProvider.GetRequiredService<FisherStoreRegistry>().Find("default")!, scope.ServiceProvider, out IDocumentStore? resolved).IsAvailable ? resolved! : throw new InvalidOperationException();
            store.Options.EventGraph.AllKnownEventTypes().Select(static x => x.EventType).Should().NotContain(typeof(StepDeposited), "the studio never registers a type on the application's store");
        }
    }

    [Fact]
    public async Task An_event_type_only_the_aggregate_handles_is_refused_by_time_travel_and_registered_then_folded_by_the_stepper()
    {
        FisherStepFile file = await FisherStepFile.CreateAsync();
        await using (file)
        {
            await file.StopStoreAsync();
            using ServiceProvider host = Host(file, FisherStepFile.Mode.UnmappedButHandled);
            using IServiceScope scope = host.CreateScope();
            FisherAggregateService service = ServiceOf(scope);
            string tally = typeof(StepDepositTally).FullName!;
            FisherStoreRegistry registry = scope.ServiceProvider.GetRequiredService<FisherStoreRegistry>();
            IDocumentStore store = registry.TryResolve(registry.Find("default")!, scope.ServiceProvider, out IDocumentStore? resolved).IsAvailable ? resolved! : throw new InvalidOperationException();
            CancellationToken token = TestContext.Current.CancellationToken;

            store.Options.EventGraph.AllKnownEventTypes().Select(static x => x.EventType).Should().NotContain(typeof(StepDeposited));

            // Time travel reads its events first, so it refuses a type the store has not mapped, and registers nothing.
            AggregateSnapshot snapshot = await service.AggregateAtVersionAsync(Scope(), "ledger-1", tally, 0, token);

            snapshot.Error!.Message.Should().Contain("is not mapped in this process");
            store.Options.EventGraph.AllKnownEventTypes().Select(static x => x.EventType).Should().NotContain(typeof(StepDeposited));

            // The stepper asks the aggregator for its shape before it reads an event, and Fisher's aggregator registers the event types the aggregate handles - in this process only, as the
            // application's own aggregation of the stream does - so the type is mapped by the time its event is read. The studio's own reading registers nothing: the aggregate's types are.
            StreamStepWindow window = await service.StepAsync(Scope(), "ledger-1", tally, 1, token);

            window.Error.Should().BeNull();
            window.Steps.Should().NotBeEmpty();
            store.Options.EventGraph.AllKnownEventTypes().Select(static x => x.EventType).Should().Contain(typeof(StepDeposited), "Fisher's aggregator registered what the aggregate handles");
        }
    }

    [Fact]
    public async Task A_conjoined_store_asks_for_a_tenant_and_folds_only_that_tenants_stream()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync(FisherStepFile.Mode.Tenanted);
        await using (file) using (host) using (scope)
        {
            CancellationToken token = TestContext.Current.CancellationToken;

            AggregateSnapshot noTenant = await service.AggregateAtVersionAsync(Scope(), "ledger-1", LedgerType, 0, token);
            AggregateSnapshot acme = await service.AggregateAtVersionAsync(Scope(FisherStepFile.Acme), "ledger-1", LedgerType, 0, token);
            AggregateSnapshot globex = await service.AggregateAtVersionAsync(Scope(FisherStepFile.Globex), "ledger-1", LedgerType, 0, token);
            StreamStepWindow stepNoTenant = await service.StepAsync(Scope(), "ledger-1", LedgerType, 1, token);
            StreamStepWindow stepGlobex = await service.StepAsync(Scope(FisherStepFile.Globex), "ledger-1", LedgerType, 1, token);

            noTenant.Reason.Should().Be(AggregateMissingReason.TenantRequired);
            noTenant.Error.Should().BeNull("the question is which tenant, not a failure");
            Property(acme.Json, "Balance").Should().Be("22");
            Property(globex.Json, "Balance").Should().Be("2200");
            stepNoTenant.Missing.Should().Be(AggregateMissingReason.TenantRequired);
            stepGlobex.Steps.Should().HaveCount(4);
            stepGlobex.Steps.Should().OnlyContain(static x => x.TenantId == FisherStepFile.Globex);
        }
    }

    [Fact]
    public async Task Reading_a_stream_to_fold_it_changes_no_byte_of_the_file()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            CancellationToken token = TestContext.Current.CancellationToken;
            await service.ListAggregateCandidatesAsync(Scope(), token);
            FisherFileProof before = FisherFileProof.Of(file.Folder);

            await service.AggregateAtVersionAsync(Scope(), "ledger-1", LedgerType, 0, token);
            await service.StepAsync(Scope(), "ledger-long", LedgerType, 1, token);
            await service.FindNextChangeAsync(Scope(), "ledger-1", LedgerType, 0, "balance", token);

            FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
        }
    }

    [Fact]
    public async Task A_missing_file_is_never_opened_by_a_replay()
    {
        FisherStepFile file = await FisherStepFile.CreateAsync();
        await using (file)
        {
            await file.StopStoreAsync();
            string missing = Path.Combine(file.Folder, "gone.db");
            using ServiceProvider host = FisherHost.Build(null, services => services.AddFisher(o => FisherStepFile.Configure(o, missing)));
            using IServiceScope scope = host.CreateScope();

            AggregateSnapshot snapshot = await ServiceOf(scope).AggregateAtVersionAsync(new StudioScope("default", "gone.db", null), "ledger-1", LedgerType, 0, TestContext.Current.CancellationToken);

            snapshot.Found.Should().BeFalse();
            snapshot.Error.Should().NotBeNull();
            File.Exists(missing).Should().BeFalse();
        }
    }

    private static StreamState StateOf(string id, string? type, long version, bool archived = false, string? tenant = null, long compacted = 0) =>
        new(id, true, type, version, null, null, archived, tenant) { CompactedVersion = compacted };

    [Fact]
    public async Task Compaction_is_offered_for_a_registered_aggregate_and_says_what_it_would_fold()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            string alias = file.Store.Options.EventGraph.AggregateAliasFor(typeof(StepLedger));

            CompactionPlan plan = await service.DescribeCompactionAsync(Scope(), StateOf("ledger-1", alias, 4), TestContext.Current.CancellationToken);

            plan.IsOffered.Should().BeTrue();
            plan.AggregateName.Should().Be("StepLedger");
            plan.EventsToFold.Should().Be(4);
            plan.Version.Should().Be(4);
            plan.SkippedEventsStay.Should().BeFalse("Fisher records no skipped events");
            plan.TagRowsFoldWithEvents.Should().BeTrue("Fisher deletes a compacted event's tag rows before the events");
            plan.TagTablesMayRefuse.Should().BeFalse("a tag table's foreign key never refuses a Fisher compaction");
        }
    }

    [Fact]
    public async Task Compaction_is_not_offered_for_an_archived_stream_an_unregistered_type_or_a_single_event()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            CancellationToken token = TestContext.Current.CancellationToken;
            string alias = file.Store.Options.EventGraph.AggregateAliasFor(typeof(StepLedger));

            (await service.DescribeCompactionAsync(Scope(), StateOf("ledger-archived", alias, 2, archived: true), token)).Reason.Should().Be(CompactionUnavailableReason.Archived);
            (await service.DescribeCompactionAsync(Scope(), StateOf("x", "order", 5), token)).Reason.Should().Be(CompactionUnavailableReason.AggregateNotRegistered);
            (await service.DescribeCompactionAsync(Scope(), StateOf("x", null, 5), token)).Reason.Should().Be(CompactionUnavailableReason.Untyped);
            (await service.DescribeCompactionAsync(Scope(), StateOf("x", alias, 1), token)).Reason.Should().Be(CompactionUnavailableReason.NothingToFold);
        }
    }

    [Fact]
    public async Task The_fold_check_says_whether_the_events_fold_to_an_aggregate_or_to_nothing_or_could_not_be_checked()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync();
        await using (file) using (host) using (scope)
        {
            CancellationToken token = TestContext.Current.CancellationToken;
            string alias = file.Store.Options.EventGraph.AggregateAliasFor(typeof(StepLedger));

            (await service.CheckCompactionFoldAsync(Scope(), StateOf("ledger-1", alias, 4), 4, token)).Outcome.Should().Be(CompactionFoldOutcome.Folds);
            (await service.CheckCompactionFoldAsync(Scope(), StateOf("ledger-closed", alias, 3), 3, token)).Outcome.Should().Be(CompactionFoldOutcome.FoldsToNothing);
            (await service.CheckCompactionFoldAsync(Scope(), StateOf("ledger-closed", alias, 3), 2, token)).Outcome.Should().Be(CompactionFoldOutcome.Folds);

            CompactionFold bad = await service.CheckCompactionFoldAsync(Scope(), StateOf("ledger-bad", alias, 4), 4, token);
            bad.Outcome.Should().Be(CompactionFoldOutcome.NotChecked);
            bad.Reason.Should().Contain("System.InvalidOperationException");

            CompactionFold notOffered = await service.CheckCompactionFoldAsync(Scope(), StateOf("ledger-archived", alias, 2, archived: true), 2, token);
            notOffered.Outcome.Should().Be(CompactionFoldOutcome.NotChecked);
        }
    }

    [Fact]
    public async Task The_fold_check_of_a_conjoined_stream_with_no_tenant_names_the_tenant_to_choose()
    {
        (FisherStepFile file, ServiceProvider host, IServiceScope scope, FisherAggregateService service) = await OpenAsync(FisherStepFile.Mode.Tenanted);
        await using (file) using (host) using (scope)
        {
            CancellationToken token = TestContext.Current.CancellationToken;
            string alias = file.Store.Options.EventGraph.AggregateAliasFor(typeof(StepLedger));

            CompactionFold noTenant = await service.CheckCompactionFoldAsync(Scope(), StateOf("ledger-1", alias, 4, tenant: FisherStepFile.Acme), 4, token);
            CompactionFold acme = await service.CheckCompactionFoldAsync(Scope(FisherStepFile.Acme), StateOf("ledger-1", alias, 4, tenant: FisherStepFile.Acme), 4, token);

            noTenant.Outcome.Should().Be(CompactionFoldOutcome.NotChecked);
            noTenant.Reason.Should().Contain(FisherStepFile.Acme);
            acme.Outcome.Should().Be(CompactionFoldOutcome.Folds);
        }
    }
}
