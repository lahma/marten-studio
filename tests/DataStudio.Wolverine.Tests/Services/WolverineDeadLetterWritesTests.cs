using System.Reflection;
using System.Security.Claims;

using DataStudio.Services;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Wolverine.Persistence.Durability;
using Wolverine.Persistence.Durability.DeadLetterManagement;
using Wolverine.Runtime.Serialization;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>
/// The module's only writes (D57, hard rule 5): replay and discard of one dead letter, selected rows and a filtered set. Each step refuses before the next one runs (a fake whose every call is counted), what Wolverine is
/// asked (ids alone for one and for selected rows, the list's own filters and no header, tenant or ids for a set), the recount of a set, and the audit entry written on success, failure, refusal and "not run" with no body,
/// header or exception text. The WM-5 follow-ups that a write relies on are here as well: Wolverine's default tenant is no tenant, and a row is described only after the policy was asked about it.
/// </summary>
public class WolverineDeadLetterWritesTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";
    private const string Shared = "wolverinedb://postgresql/localhost/two/wolverine";
    private const string Red = "wolverinedb://postgresql/localhost/red/wolverine";

    private sealed record Rig(WolverineShellContext Context, FakeDeadLetters Letters, WolverineStoreEntry Entry, WolverineDeadLetterWrites Writes) : IDisposable
    {
        public void Dispose() => Context.Dispose();
    }

    private static Rig MakeRig(string uri = Main, MessageStoreRole role = MessageStoreRole.Main, string[]? tenants = null, Action<WolverineModuleOptions>? configure = null, bool capabilities = true)
    {
        IMessageStore store = FakeMessageStore.Make(uri, role, tenants ?? []);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(store);
        WolverineShellContext context = new(
            new FakeStoreParts { Main = store },
            options =>
            {
                if (capabilities)
                {
                    options.Capabilities = WolverineCapabilities.All();
                }

                configure?.Invoke(options);
            });
        WolverineStoreEntry entry = context.Services.GetRequiredService<WolverineStoreCatalog>().Stores().Stores.Should().ContainSingle().Which;

        return new Rig(context, letters, entry, context.Services.GetRequiredService<WolverineDeadLetterWrites>());
    }

    private static Action<WolverineModuleOptions> Policies(bool write = false) => options =>
    {
        options.StoreAuthorizationPolicy = "stores";

        if (write)
        {
            options.WriteAuthorizationPolicy = "write";
        }
    };

    private static WolverineDeadLetterFilter Filter(string query = "") => WolverineDeadLetterFilter.FromAddress("https://host/studio/wolverine/dead-letters" + query);

    private static StudioActionLogEntry[] Audit(Rig rig) => [.. rig.Context.Services.GetRequiredService<StudioActionLogService>().GetLatest()];

    private static string[] LogLines(Rig rig, int id) => [.. rig.Context.Log.Entries.Where(x => x.EventId.Id == id).Select(static x => x.Message)];

    private static Task<WolverineWriteResult> One(Rig rig, WolverineCapability capability, Guid id) =>
        rig.Writes.WriteAsync(WolverineWriteRequest.OfOne(capability, rig.Entry.Store, id), TestContext.Current.CancellationToken);

    private static Task<WolverineWriteResult> Selected(Rig rig, WolverineCapability capability, params Guid[] ids) =>
        rig.Writes.WriteAsync(WolverineWriteRequest.OfSelected(capability, rig.Entry.Store, ids), TestContext.Current.CancellationToken);

    private static Task<WolverineWriteResult> Matching(Rig rig, WolverineCapability capability, WolverineDeadLetterFilter filter, int confirmed) =>
        rig.Writes.WriteAsync(WolverineWriteRequest.OfMatching(capability, rig.Entry.Store, filter, confirmed), TestContext.Current.CancellationToken);

    // ---------------------------------------------------------------------------------------------------------------------------------- 1. the capability

    [Theory]
    [InlineData("not configured")]
    [InlineData("module read-only")]
    [InlineData("shell read-only")]
    public async Task A_capability_that_is_off_refuses_before_anything_else_is_read_asked_or_written_and_is_audited_as_9702(string why)
    {
        using Rig rig = MakeRig(configure: options =>
        {
            options.StoreAuthorizationPolicy = "stores";
            options.ReadOnly = why == "module read-only";
        }, capabilities: why != "not configured");
        rig.Context.ShellOptions.ReadOnly = why == "shell read-only";
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);

        WolverineWriteResult result = await One(rig, WolverineCapability.ReplayDeadLetters, letter.Id);

        result.Status.Should().Be(WolverineWriteStatus.NotAvailable);
        result.Sentence.Should().Be("Replaying dead letters is not available here.", "the visitor is told nothing of the option (D4, #74)");
        rig.Letters.Lookups.Should().BeEmpty("the capability is the first step: no dead letter was read");
        rig.Letters.Queries.Should().BeEmpty();
        rig.Context.Authorization.Calls.Should().BeEmpty("no policy was asked");
        rig.Letters.Writes.Should().BeEmpty();

        StudioActionLogEntry entry = Audit(rig).Should().ContainSingle().Which;
        (entry.Outcome, entry.Capability, entry.Action).Should().Be((StudioActionOutcome.Refused, "ReplayDeadLetters", "ReplayDeadLetters"));
        rig.Context.Log.Entries.Where(static x => x.EventId.Id == 9702).Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);
    }

    // ---------------------------------------------------------------------------------------------------------------------------------- 2. the store

    [Fact]
    public async Task A_store_the_catalog_does_not_hold_is_not_found_and_the_visitors_spelling_is_never_audited()
    {
        using Rig rig = MakeRig(configure: Policies());

        WolverineWriteResult result = await rig.Writes.WriteAsync(
            WolverineWriteRequest.OfSelected(WolverineCapability.DiscardDeadLetters, "wolverinedb://postgresql/localhost/evil/wolverine", [Guid.NewGuid()]),
            TestContext.Current.CancellationToken);

        result.Should().Be(new WolverineWriteResult(WolverineWriteStatus.NotFound, WolverineText.WriteNotFound));
        rig.Context.Authorization.Calls.Should().BeEmpty("no policy is asked about a store the catalog does not hold");
        rig.Letters.Lookups.Should().BeEmpty();
        rig.Letters.Writes.Should().BeEmpty();
        StudioActionLogEntry entry = Audit(rig).Should().ContainSingle().Which;
        entry.Scope.Value.Should().Be(new WolverineAuditScope(WolverineText.UnknownStore, null));
        rig.Context.Log.Entries.Where(static x => x.EventId.Id == 9703).Should().ContainSingle().Which.Message.Should().NotContain("evil");

        (await rig.Writes.WriteAsync(WolverineWriteRequest.OfSelected(WolverineCapability.DiscardDeadLetters, null, [Guid.NewGuid()]), TestContext.Current.CancellationToken))
            .Status.Should().Be(WolverineWriteStatus.NotFound);
    }

    // ---------------------------------------------------------------------------------------------------------------------------------- 3. the authorization

    [Theory]
    [InlineData("one")]
    [InlineData("selected")]
    [InlineData("filter")]
    public async Task A_store_policy_that_refuses_stops_the_write_before_the_recount_and_the_operation_and_is_audited_as_9703(string scope)
    {
        using Rig rig = MakeRig(configure: Policies());
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);
        rig.Context.Authorization.Allow(static _ => false);

        WolverineWriteResult result = scope switch
        {
            "one" => await One(rig, WolverineCapability.ReplayDeadLetters, letter.Id),
            "selected" => await Selected(rig, WolverineCapability.ReplayDeadLetters, letter.Id),
            _ => await Matching(rig, WolverineCapability.ReplayDeadLetters, Filter(), 1),
        };

        result.Should().Be(new WolverineWriteResult(WolverineWriteStatus.NotFound, WolverineText.WriteNotFound));
        rig.Letters.Queries.Should().BeEmpty("a set is not counted for a visitor who may not write it");
        rig.Letters.Writes.Should().BeEmpty();
        Audit(rig).Should().ContainSingle().Which.Message.Should().Be(WolverineText.RefusedEntry);
        rig.Context.Log.Entries.Where(static x => x.EventId.Id == 9703).Should().ContainSingle();
    }

    [Fact]
    public async Task A_write_policy_that_refuses_stops_the_write_and_is_asked_with_the_capability_named()
    {
        using Rig rig = MakeRig(configure: Policies(write: true));
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);
        rig.Context.Authorization.Allow((policy, _) => policy == "stores");

        WolverineWriteResult result = await Selected(rig, WolverineCapability.DiscardDeadLetters, letter.Id);

        result.Status.Should().Be(WolverineWriteStatus.NotFound);
        rig.Context.Authorization.Calls.Should().Contain(static x => x.Policy == "write" && x.Resource.Capability == "DiscardDeadLetters");
        rig.Letters.Writes.Should().BeEmpty();
        rig.Letters.Items.Should().ContainSingle("nothing was discarded");
        Audit(rig).Should().ContainSingle().Which.Capability.Should().Be("DiscardDeadLetters");
    }

    [Fact]
    public async Task The_write_question_is_the_whole_store_on_a_shared_store_the_dead_letters_own_tenant_for_one_and_the_tenant_on_a_store_that_is_exclusively_its()
    {
        // A shared store: the whole store, whatever the rows' tenants.
        using (Rig shared = MakeRig(Shared, MessageStoreRole.Main, ["t1", "t2"], Policies()))
        {
            DeadLetterEnvelope mine = FakeDeadLetters.Letter(tenant: "t1");
            shared.Letters.Items.Add(mine);

            (await Selected(shared, WolverineCapability.ReplayDeadLetters, mine.Id)).Status.Should().Be(WolverineWriteStatus.Done);
            shared.Context.Authorization.Calls.Select(static x => x.Resource).Should().Contain(new WolverineStoreResource(Shared, null, "ReplayDeadLetters")).And.OnlyContain(static x => x.TenantId == null);

            shared.Context.Authorization.ClearCalls();
            (await One(shared, WolverineCapability.DiscardDeadLetters, mine.Id)).Status.Should().Be(WolverineWriteStatus.Done);
            shared.Context.Authorization.Calls.Select(static x => x.Resource).Should().Contain(new WolverineStoreResource(Shared, "t1", "DiscardDeadLetters"), "one dead letter is asked with its envelope's own tenant");
        }

        // A store that is exclusively one tenant's database: that tenant, the question the list was opened with.
        using Rig red = MakeRig(Red, MessageStoreRole.Tenant, ["red"], Policies());
        DeadLetterEnvelope inRed = FakeDeadLetters.Letter();
        red.Letters.Items.Add(inRed);
        red.Context.Authorization.Allow(static resource => resource.TenantId == "red");

        (await Selected(red, WolverineCapability.ReplayDeadLetters, inRed.Id)).Status.Should().Be(WolverineWriteStatus.Done);
        red.Context.Authorization.Calls.Select(static x => x.Resource).Should().Contain(new WolverineStoreResource(Red, "red", "ReplayDeadLetters"));
        Audit(red).Should().ContainSingle().Which.Scope.Value.Should().Be(new WolverineAuditScope(Red, "red"));

        red.Context.Authorization.ClearCalls();
        (await One(red, WolverineCapability.ReplayDeadLetters, inRed.Id)).Status.Should().Be(WolverineWriteStatus.Done, "an untenanted dead letter in a tenant's own database is that tenant's");
    }

    [Fact]
    public async Task A_dead_letter_that_is_missing_reads_as_a_refusal_and_is_audited_the_same()
    {
        using Rig rig = MakeRig(configure: Policies());

        WolverineWriteResult missing = await One(rig, WolverineCapability.ReplayDeadLetters, Guid.NewGuid());
        WolverineWriteResult empty = await One(rig, WolverineCapability.ReplayDeadLetters, Guid.Empty);

        missing.Should().Be(new WolverineWriteResult(WolverineWriteStatus.NotFound, WolverineText.WriteNotFound));
        empty.Should().Be(missing);
        rig.Letters.Writes.Should().BeEmpty();
        rig.Context.Log.Entries.Count(static x => x.EventId.Id == 9703).Should().Be(2);
    }

    // ---------------------------------------------------------------------------------------------------------------------------------- 4. the recount

    [Fact]
    public async Task A_set_whose_count_changed_is_not_written_and_the_audit_says_so()
    {
        using Rig rig = MakeRig();
        rig.Letters.Items.AddRange([FakeDeadLetters.Letter(messageType: "T"), FakeDeadLetters.Letter(messageType: "T"), FakeDeadLetters.Letter(messageType: "T"), FakeDeadLetters.Letter(messageType: "U")]);

        WolverineWriteResult result = await Matching(rig, WolverineCapability.DiscardDeadLetters, Filter("?type=T"), confirmed: 2);

        result.Status.Should().Be(WolverineWriteStatus.CountChanged);
        result.CountNow.Should().Be(3);
        result.Sentence.Should().Be("The matching dead letters changed since you confirmed: 3 now, 2 confirmed. Review them and confirm again.");
        rig.Letters.Writes.Should().BeEmpty();
        rig.Letters.Items.Should().HaveCount(4);
        rig.Letters.Queries.Should().ContainSingle().Which.PageSize.Should().Be(1, "the recount is the list's own query, one row");

        StudioActionLogEntry entry = Audit(rig).Should().ContainSingle().Which;
        entry.Outcome.Should().Be(StudioActionOutcome.Refused);
        entry.Message.Should().Be(WolverineText.AuditCountChanged);
        string line = LogLines(rig, 9701).Should().ContainSingle().Which;
        line.Should().Contain("NotRun").And.Contain("count changed").And.Contain("confirmed 2");
    }

    // ---------------------------------------------------------------------------------------------------------------------------------- 5. the operation, 6. the audit

    [Fact]
    public async Task One_dead_letter_is_replayed_by_its_id_alone_and_the_audit_carries_no_body_header_or_exception_text()
    {
        using Rig rig = MakeRig(Shared, MessageStoreRole.Main, ["t1"]);
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(tenant: "t1", exceptionMessage: "secret-exception-text", body: "{\"card\":\"4111-secret-body\"}");
        letter.Envelope.Headers["Authorization"] = "Bearer secret-header-token";
        DeadLetterEnvelope neighbour = FakeDeadLetters.Letter();
        rig.Letters.Items.AddRange([letter, neighbour]);

        WolverineWriteResult result = await One(rig, WolverineCapability.ReplayDeadLetters, letter.Id);

        result.Should().Be(new WolverineWriteResult(WolverineWriteStatus.Done, "Marked 1 dead letter for replay.", 1));
        (string operation, DeadLetterEnvelopeQuery query) = rig.Letters.Writes.Should().ContainSingle().Which;
        operation.Should().Be("Replay");
        query.MessageIds.Should().Equal(letter.Id);
        (query.Headers, query.TenantId, query.MessageType, query.ExceptionType, query.ReceivedAt, query.ExceptionMessage, query.FailureGroup, query.Replayable).Should()
            .Be(((Dictionary<string, string>?) null, (string?) null, (string?) null, (string?) null, (string?) null, (string?) null, (string?) null, (bool?) null));
        rig.Letters.Items.Single(x => x.Id == letter.Id).Replayable.Should().BeTrue();
        rig.Letters.Items.Single(x => x.Id == neighbour.Id).Replayable.Should().BeFalse("its neighbour is untouched");

        StudioActionLogEntry entry = Audit(rig).Should().ContainSingle().Which;
        (entry.Outcome, entry.Action, entry.Capability, entry.Target).Should().Be((StudioActionOutcome.Succeeded, "ReplayDeadLetters", "ReplayDeadLetters", letter.Id.ToString("D")));
        entry.Scope.Value.Should().Be(new WolverineAuditScope(Shared, "t1"));

        string line = LogLines(rig, 9700).Should().ContainSingle().Which;
        line.Should().Contain("scope one").And.Contain("affected 1").And.Contain("Succeeded").And.Contain("tenant t1");
        rig.Context.Log.Entries.Single(static x => x.EventId.Id == 9700).Level.Should().Be(LogLevel.Information);

        string everything = line + entry.Message + entry.Target + string.Join(' ', rig.Context.Log.Entries.Select(static x => x.Message));
        everything.Should().NotContain("secret-exception-text").And.NotContain("secret-header-token").And.NotContain("4111-secret-body");
    }

    [Fact]
    public async Task Selected_rows_are_discarded_by_their_ids_and_the_others_stay()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope[] letters = [.. Enumerable.Range(0, 4).Select(static i => FakeDeadLetters.Letter(messageType: "T" + i))];
        rig.Letters.Items.AddRange(letters);

        WolverineWriteResult result = await Selected(rig, WolverineCapability.DiscardDeadLetters, letters[1].Id, letters[2].Id, letters[1].Id, Guid.Empty);

        result.Should().Be(new WolverineWriteResult(WolverineWriteStatus.Done, "Discarded 2 dead letters.", 2));
        DeadLetterEnvelopeQuery query = rig.Letters.Writes.Should().ContainSingle().Which.Query;
        query.MessageIds.Should().Equal(letters[1].Id, letters[2].Id);
        query.Headers.Should().BeNull();
        query.TenantId.Should().BeNull();
        rig.Letters.Items.Select(static x => x.MessageType).Should().Equal("T0", "T3");

        StudioActionLogEntry entry = Audit(rig).Should().ContainSingle().Which;
        (entry.Action, entry.Target, entry.Outcome).Should().Be(("DiscardDeadLetters", "2 selected", StudioActionOutcome.Succeeded));
        LogLines(rig, 9701).Should().ContainSingle().Which.Should().Contain("scope selected").And.Contain("affected 2");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public async Task A_write_that_names_no_dead_letter_or_more_than_a_page_is_refused_before_wolverine_is_asked_since_a_query_with_no_ids_would_match_everything(int count)
    {
        using Rig rig = MakeRig();
        rig.Letters.Items.Add(FakeDeadLetters.Letter());

        WolverineWriteResult result = await Selected(rig, WolverineCapability.DiscardDeadLetters, [.. Enumerable.Range(0, count).Select(static _ => Guid.NewGuid())]);

        result.Status.Should().Be(WolverineWriteStatus.Rejected);
        result.Sentence.Should().Be(count == 0 ? WolverineText.NothingSelected : WolverineText.TooManySelected("50"));
        rig.Letters.Writes.Should().BeEmpty();
        rig.Letters.Items.Should().ContainSingle("a discard with no ids would have deleted everything");
        Audit(rig).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
        LogLines(rig, 9701).Should().ContainSingle().Which.Should().Contain("NotRun").And.Contain("rejected");
    }

    [Fact]
    public async Task A_filtered_set_is_written_by_the_lists_own_filters_with_no_header_tenant_or_ids_after_the_recount_agrees()
    {
        using Rig rig = MakeRig();
        rig.Letters.Items.AddRange([FakeDeadLetters.Letter(messageType: "T"), FakeDeadLetters.Letter(messageType: "T"), FakeDeadLetters.Letter(messageType: "T"), FakeDeadLetters.Letter(messageType: "U")]);
        WolverineDeadLetterFilter filter = Filter("?type=T&exception=System.InvalidOperationException&replayable=no&page=4&group=type");

        WolverineWriteResult result = await Matching(rig, WolverineCapability.ReplayDeadLetters, filter, confirmed: 3);

        result.Should().Be(new WolverineWriteResult(WolverineWriteStatus.Done, "Marked 3 dead letters for replay.", 3));
        rig.Letters.Queries.Should().ContainSingle("the recount");
        DeadLetterEnvelopeQuery query = rig.Letters.Writes.Should().ContainSingle().Which.Query;
        (query.MessageType, query.ExceptionType, query.Replayable).Should().Be(("T", "System.InvalidOperationException", false));
        query.MessageIds.Should().BeEmpty();
        query.Headers.Should().BeNull();
        query.TenantId.Should().BeNull();
        rig.Letters.Items.Count(static x => x.Replayable).Should().Be(3);

        StudioActionLogEntry entry = Audit(rig).Should().ContainSingle().Which;
        entry.Target.Should().StartWith("all matching (3 confirmed): message type T; exception type System.InvalidOperationException; not marked for replay");
        LogLines(rig, 9700).Should().ContainSingle().Which.Should().Contain("scope filter").And.Contain("confirmed 3").And.Contain("affected 3").And.Contain("message type T");
    }

    [Fact]
    public async Task A_set_with_no_filter_is_every_dead_letter_of_the_store_and_says_so_in_the_audit()
    {
        using Rig rig = MakeRig();
        rig.Letters.Items.AddRange([FakeDeadLetters.Letter(), FakeDeadLetters.Letter()]);

        (await Matching(rig, WolverineCapability.DiscardDeadLetters, Filter(), 2)).Affected.Should().Be(2);

        rig.Letters.Items.Should().BeEmpty();
        Audit(rig).Single().Target.Should().Contain(WolverineText.NoFilterWords);
    }

    [Theory]
    [InlineData(true, "Marked the dead letters for replay. Wolverine did not report how many.", 9700)]
    [InlineData(false, "Discarded the dead letters. Wolverine did not report how many.", 9701)]
    public async Task A_store_that_reports_no_count_is_said_not_to_have(bool replay, string sentence, int eventId)
    {
        WolverineCapability capability = replay ? WolverineCapability.ReplayDeadLetters : WolverineCapability.DiscardDeadLetters;
        using Rig rig = MakeRig();
        rig.Letters.ReportsAffected = false;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);

        WolverineWriteResult result = await One(rig, capability, letter.Id);

        result.Should().Be(new WolverineWriteResult(WolverineWriteStatus.Done, sentence));
        LogLines(rig, eventId).Should().ContainSingle().Which.Should().Contain("affected not reported");
    }

    [Fact]
    public async Task A_write_that_fails_says_so_in_one_sentence_and_the_audit_has_the_kind_and_no_exception_text()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);
        rig.Letters.BeforeWrite = () => throw new FakeDbException("23505", new InvalidOperationException("secret-connection-detail"));

        WolverineWriteResult result = await Selected(rig, WolverineCapability.ReplayDeadLetters, letter.Id);

        result.Status.Should().Be(WolverineWriteStatus.Failed, "a server's refusal (a SQLSTATE) proves the statement did not run");
        result.Sentence.Should().StartWith("Replaying did not finish.").And.Contain("changed either none or all");
        StudioActionLogEntry entry = Audit(rig).Should().ContainSingle().Which;
        entry.Outcome.Should().Be(StudioActionOutcome.Failed);
        entry.Message.Should().Be("Replaying failed: Failed.");
        LogLines(rig, 9700).Should().ContainSingle().Which.Should().Contain("Failed").And.NotContain("secret-connection-detail");
    }

    // ---------------------------------------------------------------------------------------------------------------------------------- WM-6 review, A: a write that ran always reaches its audit entry

    [Fact]
    public async Task A_visitor_who_leaves_while_the_operation_runs_cancels_nothing_and_the_write_still_completes_and_is_audited()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Letters.BeforeWrite = async () =>
        {
            started.SetResult();
            await release.Task;
        };
        using CancellationTokenSource page = new();

        Task<WolverineWriteResult> write = rig.Writes.WriteAsync(WolverineWriteRequest.OfSelected(WolverineCapability.ReplayDeadLetters, rig.Entry.Store, [letter.Id]), page.Token);
        await started.Task.WaitAsync(TestContext.Current.CancellationToken);

        // The page is disposed (a rail click, Back, a closed tab) while the statement is in flight, and Wolverine's own statement commits.
        await page.CancelAsync();
        release.SetResult();

        WolverineWriteResult result = await write.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        result.Should().Be(new WolverineWriteResult(WolverineWriteStatus.Done, "Marked 1 dead letter for replay.", 1));
        rig.Letters.Items.Single().Replayable.Should().BeTrue();
        StudioActionLogEntry entry = Audit(rig).Should().ContainSingle("a write that ran is audited whatever the visitor did").Which;
        entry.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        entry.Message.Should().Be("Replayed: 1 affected.");
        LogLines(rig, 9700).Should().ContainSingle().Which.Should().Contain("Succeeded");
    }

    [Fact]
    public async Task A_visitor_who_leaves_before_the_operation_starts_writes_nothing()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);
        using CancellationTokenSource page = new();
        await page.CancelAsync();

        Func<Task> write = () => rig.Writes.WriteAsync(WolverineWriteRequest.OfSelected(WolverineCapability.ReplayDeadLetters, rig.Entry.Store, [letter.Id]), page.Token);

        await write.Should().ThrowAsync<OperationCanceledException>();
        rig.Letters.Writes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Replay", "Replaying", 9700)]
    [InlineData("Discard", "Discarding", 9701)]
    public async Task An_operation_that_runs_out_of_time_may_have_run_and_says_so_in_its_sentence_and_its_audit_entry(string write, string gerund, int eventId)
    {
        using Rig rig = MakeRig(configure: static options => options.QueryTimeout = TimeSpan.FromMilliseconds(200));
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);
        rig.Letters.BeforeWrite = static () => new TaskCompletionSource().Task;
        WolverineCapability capability = write == "Replay" ? WolverineCapability.ReplayDeadLetters : WolverineCapability.DiscardDeadLetters;

        WolverineWriteResult result = await Selected(rig, capability, letter.Id);

        result.Status.Should().Be(WolverineWriteStatus.Unknown);
        result.Sentence.Should().Be($"{gerund} may have run: the store did not answer, so it is not known whether it changed the dead letters.");
        StudioActionLogEntry entry = Audit(rig).Should().ContainSingle().Which;
        entry.Outcome.Should().Be(StudioActionOutcome.Failed);
        entry.Message.Should().Be($"{gerund} may have run: the operation did not answer (TimedOut).");
        LogLines(rig, eventId).Should().ContainSingle().Which.Should().Contain("Unknown").And.Contain("TimedOut");
    }

    [Fact]
    public async Task An_unreachable_store_during_the_operation_may_have_run_but_before_it_is_a_failure()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);
        rig.Letters.BeforeWrite = static () => throw new System.Net.Sockets.SocketException();

        (await Selected(rig, WolverineCapability.ReplayDeadLetters, letter.Id)).Status.Should().Be(WolverineWriteStatus.Unknown);
        Audit(rig).Single().Message.Should().Contain("may have run").And.Contain("Unreachable");

        rig.Letters.BeforeWrite = null;
        rig.Letters.Before = static () => throw new System.Net.Sockets.SocketException();

        (await One(rig, WolverineCapability.ReplayDeadLetters, letter.Id)).Status.Should().Be(WolverineWriteStatus.Failed, "a read before the operation changed nothing, so it keeps its outcome");
    }

    [Fact]
    public async Task A_dead_letter_that_cannot_be_read_before_the_write_is_a_failure_and_audited_as_one()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);
        rig.Letters.Before = () => throw new TimeoutException();

        WolverineWriteResult result = await One(rig, WolverineCapability.DiscardDeadLetters, letter.Id);

        result.Status.Should().Be(WolverineWriteStatus.Failed);
        rig.Letters.Writes.Should().BeEmpty();
        Audit(rig).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Failed);
        LogLines(rig, 9701).Should().ContainSingle();
    }

    // ---------------------------------------------------------------------------------------------------------------------------------- WM-6 review, B1: Wolverine's replay leaves archived dead letters out

    [Fact]
    public async Task A_replay_of_a_set_under_the_archived_only_filter_is_refused_before_anything_is_counted_or_sent()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope archived = FakeDeadLetters.Letter();
        archived.ArchivedAt = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);
        rig.Letters.Items.Add(archived);

        WolverineWriteResult result = await Matching(rig, WolverineCapability.ReplayDeadLetters, Filter("?archived=only"), 1);

        result.Should().Be(new WolverineWriteResult(WolverineWriteStatus.Rejected, "Archived dead letters are left out of a replay: restore them first, or view the dead letters that are not archived."));
        rig.Letters.Queries.Should().BeEmpty();
        rig.Letters.Writes.Should().BeEmpty();
        Audit(rig).Should().ContainSingle().Which.Message.Should().StartWith("Not run: Wolverine's replay leaves archived dead letters out");
        LogLines(rig, 9700).Should().ContainSingle().Which.Should().Contain("NotRun");
    }

    [Fact]
    public async Task A_replay_of_a_set_under_the_archived_any_filter_is_counted_and_run_as_the_unarchived_ones_and_a_discard_keeps_the_filter()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope archived = FakeDeadLetters.Letter();
        archived.ArchivedAt = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);
        rig.Letters.Items.Add(archived);
        rig.Letters.Items.Add(FakeDeadLetters.Letter());
        rig.Letters.Items.Add(FakeDeadLetters.Letter());

        // The visitor confirms the two that a replay marks, not the three the list shows.
        WolverineWriteResult replay = await Matching(rig, WolverineCapability.ReplayDeadLetters, Filter("?archived=any"), 2);

        replay.Should().Be(new WolverineWriteResult(WolverineWriteStatus.Done, "Marked 2 dead letters for replay.", 2));
        rig.Letters.Queries.Should().ContainSingle().Which.Archived.Should().BeNull("the recount is of the unarchived ones");
        rig.Letters.Writes.Should().ContainSingle().Which.Query.Archived.Should().BeNull("and so is the statement");
        Audit(rig).Single().Target.Should().Contain("archived or not", "the audit says what the visitor asked for");

        WolverineWriteResult discard = await Matching(rig, WolverineCapability.DiscardDeadLetters, Filter("?archived=any"), 3);

        discard.Status.Should().Be(WolverineWriteStatus.Done);
        rig.Letters.Writes[^1].Query.Archived.Should().Be(DeadLetterArchiveFilter.Any, "a discard's statement honours the filter");
        rig.Letters.Items.Should().BeEmpty();
    }

    // ---------------------------------------------------------------------------------------------------------------------------------- WM-5 follow-ups the writes rely on

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("*DEFAULT*", null)]
    [InlineData("t1", "t1")]
    [InlineData("*default*", "*default*")]
    public void Wolverines_default_tenant_is_no_tenant(string? read, string? expected) => WolverineTenant.Normalize(read).Should().Be(expected);

    [Theory]
    [InlineData("*DEFAULT*")]
    [InlineData("")]
    [InlineData("  ")]
    public async Task A_dead_letter_tagged_with_the_default_tenant_is_asked_as_untenanted_when_it_is_opened_listed_and_written(string tag)
    {
        using Rig rig = MakeRig(configure: Policies());
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(tenant: tag);
        rig.Letters.Items.Add(letter);
        rig.Context.Authorization.Allow(static resource => resource.TenantId is not null);

        WolverineDeadLettersService reads = rig.Context.Services.GetRequiredService<WolverineDeadLettersService>();

        (await reads.ShowAsync(rig.Entry, letter.Id.ToString("D"), TestContext.Current.CancellationToken)).Status.Should().Be(WolverineOpeningStatus.NotFound, "no tenant is the whole store's, which this policy does not grant");
        rig.Context.Authorization.Calls.Select(static x => x.Resource.TenantId).Should().OnlyContain(static x => x == null);

        rig.Context.Authorization.Allow(static _ => true);
        WolverineDeadLetterRow row = (await reads.ListAsync(rig.Entry, Filter(), TestContext.Current.CancellationToken)).Value!.Rows.Should().ContainSingle().Which;
        row.TenantId.Should().BeNull("the tenant column does not show Wolverine's default tenant");
        (await reads.ShowAsync(rig.Entry, letter.Id.ToString("D"), TestContext.Current.CancellationToken)).DeadLetter!.TenantId.Should().BeNull();

        rig.Context.Authorization.ClearCalls();
        rig.Context.Authorization.Allow(static resource => resource.TenantId is not null);
        (await One(rig, WolverineCapability.ReplayDeadLetters, letter.Id)).Status.Should().Be(WolverineWriteStatus.NotFound);
        rig.Context.Authorization.Calls.Select(static x => x.Resource.TenantId).Should().OnlyContain(static x => x == null, "a write asks the question of an untenanted dead letter");
        rig.Context.Authorization.Allow(static _ => true);
        (await One(rig, WolverineCapability.ReplayDeadLetters, letter.Id)).Status.Should().Be(WolverineWriteStatus.Done);
        Audit(rig).Last().Scope.Value.Should().Be(new WolverineAuditScope(Main, null), "the audit names no default tenant");
    }

    [Fact]
    public void The_default_tenant_is_not_a_tenant_id_of_a_store_and_a_database_that_holds_it_is_not_exclusively_another_tenants()
    {
        IMessageStore onlyDefault = FakeMessageStore.Make(Red, MessageStoreRole.Tenant, "*DEFAULT*");
        IMessageStore withRed = FakeMessageStore.Make(Shared, MessageStoreRole.Tenant, "*DEFAULT*", "red");
        IMessageStore plain = FakeMessageStore.Make("wolverinedb://postgresql/localhost/three/wolverine", MessageStoreRole.Tenant, "blue");

        WolverineStoreEntry[] entries = [.. new WolverineStoreCatalog(new FakeStoreParts { Registered = [onlyDefault, withRed, plain] }).Stores().Stores];

        entries.Single(static x => x.Store == Red).TenantIds.Should().BeEmpty();
        entries.Single(static x => x.Store == Red).ExclusiveTenant.Should().BeNull();
        entries.Single(static x => x.Store == Shared).TenantIds.Should().Equal("red");
        entries.Single(static x => x.Store == Shared).ExclusiveTenant.Should().BeNull("the default tenant's untenanted messages are in the same database");
        entries.Single(static x => x.Store.EndsWith("three/wolverine", StringComparison.Ordinal)).ExclusiveTenant.Should().Be("blue");
    }

    /// <summary>A serializer that counts the bodies it was asked to write: reading an envelope's <c>Data</c> with no stored bytes asks it.</summary>
    public class CountingSerializer : DispatchProxy
    {
        /// <summary>How many bodies were serialized.</summary>
        public int Writes { get; private set; }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "Write")
            {
                Writes++;
                return "{\"decoded\":true}"u8.ToArray();
            }

            throw new NotSupportedException(targetMethod?.Name);
        }
    }

    [Fact]
    public async Task A_refused_dead_letter_is_never_mapped_or_decoded_and_one_the_visitor_may_open_is()
    {
        using Rig rig = MakeRig(Shared, MessageStoreRole.Main, ["t1", "t2"], Policies());
        IMessageSerializer serializer = DispatchProxy.Create<IMessageSerializer, CountingSerializer>();
        CountingSerializer counter = (CountingSerializer) (object) serializer;

        DeadLetterEnvelope Make(string tenant)
        {
            DeadLetterEnvelope letter = FakeDeadLetters.Letter(tenant: tenant, body: null);
            letter.Envelope.Serializer = serializer;
            letter.Envelope.Message = new object();

            return letter;
        }

        DeadLetterEnvelope mine = Make("t1");
        DeadLetterEnvelope theirs = Make("t2");
        rig.Letters.Items.AddRange([mine, theirs]);
        rig.Context.Authorization.Allow(static resource => resource.TenantId == "t1");
        WolverineDeadLettersService reads = rig.Context.Services.GetRequiredService<WolverineDeadLettersService>();

        (await reads.ShowAsync(rig.Entry, theirs.Id.ToString("D"), TestContext.Current.CancellationToken)).Status.Should().Be(WolverineOpeningStatus.NotFound);
        counter.Writes.Should().Be(0, "the body of a refused dead letter was never decoded");

        (await reads.ShowAsync(rig.Entry, mine.Id.ToString("D"), TestContext.Current.CancellationToken)).Status.Should().Be(WolverineOpeningStatus.Found);
        counter.Writes.Should().BeGreaterThan(0, "the one the visitor may open is described");
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public async Task The_every_tenants_notice_is_for_a_store_that_holds_tenant_ids_or_a_page_with_a_tenant(bool storeHoldsTenants, bool rowHasTenant, bool notice)
    {
        using Rig rig = MakeRig(Shared, MessageStoreRole.Main, storeHoldsTenants ? ["a", "b"] : []);
        rig.Letters.Items.Add(FakeDeadLetters.Letter(tenant: rowHasTenant ? "a" : null));
        WolverineDeadLettersService reads = rig.Context.Services.GetRequiredService<WolverineDeadLettersService>();

        (await reads.ListAsync(rig.Entry, Filter(), TestContext.Current.CancellationToken)).Value!.ShowsEveryTenant.Should().Be(notice);
        (await reads.GroupsAsync(rig.Entry, Filter("?group=type"), TestContext.Current.CancellationToken)).Value!.ShowsEveryTenant.Should().Be(storeHoldsTenants);
    }

    [Fact]
    public async Task A_visitor_who_opened_an_untenanted_dead_letter_in_its_exclusive_database_sees_its_own_entry_in_the_audit()
    {
        using Rig rig = MakeRig(Red, MessageStoreRole.Tenant, ["red"], Policies());
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);
        rig.Context.Authorization.Allow(static resource => resource.TenantId == "red");

        (await rig.Context.Services.GetRequiredService<WolverineDeadLettersService>().ShowAsync(rig.Entry, letter.Id.ToString("D"), TestContext.Current.CancellationToken))
            .Status.Should().Be(WolverineOpeningStatus.Found);
        StudioActionLogEntry opened = Audit(rig).Should().ContainSingle().Which;
        opened.Scope.Value.Should().Be(new WolverineAuditScope(Red, null));

        IStudioAuditScopeGate gate = rig.Context.Services.GetServices<IStudioAuditScopeGate>().Single(static x => x.Kind == WolverineText.Key);
        IStudioAuditSweep sweep = gate.BeginSweep(static () => ValueTask.FromResult(new ClaimsPrincipal()));

        (await sweep.IsVisibleAsync(opened, TestContext.Current.CancellationToken)).Should().BeTrue("the no-tenant rule of the list and of opening applies to the entry too");

        // A shared store has no such rule: a visitor with no whole-store grant does not see an untenanted entry there.
        using Rig shared = MakeRig(Shared, MessageStoreRole.Main, ["a", "b"], Policies());
        shared.Context.Authorization.Allow(static resource => resource.TenantId == "a");
        IStudioAuditSweep other = shared.Context.Services.GetServices<IStudioAuditScopeGate>().Single(static x => x.Kind == WolverineText.Key).BeginSweep(static () => ValueTask.FromResult(new ClaimsPrincipal()));
        StudioActionLogEntry untenanted = opened with { Scope = new StudioAuditScope(WolverineText.Key, ["x"], "x", new WolverineAuditScope(Shared, null)) };

        (await other.IsVisibleAsync(untenanted, TestContext.Current.CancellationToken)).Should().BeFalse();
    }

    // ---------------------------------------------------------------------------------------------------------------------------------- WM-7 follow-ups: a replay keys on the row

    private static DeadLetterEnvelope Archived() => FakeDeadLetters.Letter(replayable: false) is { } letter ? Archive(letter) : throw new InvalidOperationException();

    private static DeadLetterEnvelope Archive(DeadLetterEnvelope letter)
    {
        letter.ArchivedAt = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

        return letter;
    }

    [Fact]
    public async Task A_replay_of_one_archived_dead_letter_is_refused_before_wolverine_is_asked_and_a_discard_of_it_runs()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = Archived();
        rig.Letters.Items.Add(letter);

        WolverineWriteResult replay = await One(rig, WolverineCapability.ReplayDeadLetters, letter.Id);

        replay.Should().Be(new WolverineWriteResult(WolverineWriteStatus.Rejected, WolverineText.ReplayArchivedFirst));
        rig.Letters.Writes.Should().BeEmpty("Wolverine skips an archived dead letter by id and would mark nothing");
        StudioActionLogEntry entry = Audit(rig).Should().ContainSingle().Which;
        (entry.Outcome, entry.Message).Should().Be((StudioActionOutcome.Refused, WolverineText.AuditArchivedRowsNotReplayed));
        LogLines(rig, 9700).Should().ContainSingle().Which.Should().Contain("NotRun");

        WolverineWriteResult discard = await One(rig, WolverineCapability.DiscardDeadLetters, letter.Id);

        discard.Status.Should().Be(WolverineWriteStatus.Done, "a discard honours an id whatever its archived state");
        rig.Letters.Writes.Should().ContainSingle().Which.Operation.Should().Be("Discard");
    }

    [Fact]
    public async Task A_replay_of_selected_rows_sends_only_the_unarchived_ids_and_a_discard_sends_every_one()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope open = FakeDeadLetters.Letter();
        DeadLetterEnvelope shelved = Archived();
        rig.Letters.Items.AddRange([open, shelved]);

        WolverineWriteResult replay = await rig.Writes.WriteAsync(
            WolverineWriteRequest.OfSelected(WolverineCapability.ReplayDeadLetters, rig.Entry.Store, [open.Id, shelved.Id], [shelved.Id]),
            TestContext.Current.CancellationToken);

        replay.Status.Should().Be(WolverineWriteStatus.Done);
        rig.Letters.Writes.Should().ContainSingle().Which.Query.MessageIds.Should().Equal(open.Id);

        WolverineWriteResult discard = await rig.Writes.WriteAsync(
            WolverineWriteRequest.OfSelected(WolverineCapability.DiscardDeadLetters, rig.Entry.Store, [open.Id, shelved.Id], [shelved.Id]),
            TestContext.Current.CancellationToken);

        discard.Status.Should().Be(WolverineWriteStatus.Done);
        rig.Letters.Writes[^1].Query.MessageIds.Should().BeEquivalentTo([open.Id, shelved.Id], "a discard ignores what the page knows of the archive");
    }

    [Fact]
    public async Task A_replay_of_selected_rows_that_are_all_archived_is_refused_and_audited_as_not_run()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope one = Archived();
        DeadLetterEnvelope two = Archived();
        rig.Letters.Items.AddRange([one, two]);

        WolverineWriteResult result = await rig.Writes.WriteAsync(
            WolverineWriteRequest.OfSelected(WolverineCapability.ReplayDeadLetters, rig.Entry.Store, [one.Id, two.Id], [one.Id, two.Id]),
            TestContext.Current.CancellationToken);

        result.Should().Be(new WolverineWriteResult(WolverineWriteStatus.Rejected, WolverineText.ReplayArchivedFirst));
        rig.Letters.Writes.Should().BeEmpty();
        Audit(rig).Should().ContainSingle().Which.Message.Should().Be(WolverineText.AuditArchivedRowsNotReplayed);
    }

    // ---------------------------------------------------------------------------------------------------------------------------------- WM-7 follow-ups: the outcome of a write

    [Fact]
    public async Task A_failure_during_the_operation_that_is_no_server_answer_may_have_run_and_only_a_sqlstate_proves_it_did_not()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);
        rig.Letters.BeforeWrite = () => throw new InvalidOperationException("secret-connection-detail");

        WolverineWriteResult result = await Selected(rig, WolverineCapability.ReplayDeadLetters, letter.Id);

        result.Status.Should().Be(WolverineWriteStatus.Unknown, "nothing says the statement did not commit");
        result.Sentence.Should().Be(WolverineText.WriteMayHaveRun("Replaying"));
        LogLines(rig, 9700).Should().ContainSingle().Which.Should().Contain("Unknown").And.NotContain("secret-connection-detail");
    }

    [Fact]
    public async Task A_visitor_who_leaves_after_the_authorization_and_before_the_operation_writes_one_audit_entry_not_run_abandoned()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);
        using CancellationTokenSource page = new();

        // The recount of a set is the last read before the operation: the visitor leaves while it runs.
        rig.Letters.Before = () =>
        {
            page.Cancel();

            return Task.CompletedTask;
        };

        Func<Task> write = () => rig.Writes.WriteAsync(WolverineWriteRequest.OfMatching(WolverineCapability.DiscardDeadLetters, rig.Entry.Store, Filter(), 1), page.Token);

        await write.Should().ThrowAsync<OperationCanceledException>();

        rig.Letters.Writes.Should().BeEmpty("the operation never started");
        StudioActionLogEntry entry = Audit(rig).Should().ContainSingle().Which;
        (entry.Outcome, entry.Message).Should().Be((StudioActionOutcome.Failed, WolverineText.AuditAbandoned));
        LogLines(rig, 9701).Should().ContainSingle().Which.Should().Contain("abandoned");
    }
}
