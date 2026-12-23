using DataStudio.Services;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Wolverine.Persistence.Durability;
using Wolverine.Persistence.Durability.DeadLetterManagement;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>
/// The Dead letter queue's reads (D57): what Wolverine is asked for each address (every filter, and never a header, a tenant or message ids), the filters a store's capabilities hide, paging, the counts per group,
/// who may read a store's dead letters (the whole store, unless it is exclusively one tenant's database) and one dead letter opened with its own tenant, with the audit of both outcomes.
/// </summary>
public class WolverineDeadLettersServiceTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";
    private const string Shared = "wolverinedb://postgresql/localhost/two/wolverine";

    private static readonly DateTimeOffset Noon = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private sealed record Rig(WolverineShellContext Context, FakeDeadLetters Letters, WolverineStoreEntry Entry, WolverineDeadLettersService Service) : IDisposable
    {
        public void Dispose() => Context.Dispose();
    }

    private static Rig MakeRig(string uri = Main, MessageStoreRole role = MessageStoreRole.Main, string[]? tenants = null, bool policy = false)
    {
        IMessageStore store = FakeMessageStore.Make(uri, role, tenants ?? []);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(store);
        WolverineShellContext context = new(new FakeStoreParts { Main = store }, policy ? static o => o.StoreAuthorizationPolicy = "stores" : null);
        WolverineStoreEntry entry = context.Services.GetRequiredService<WolverineStoreCatalog>().Stores().Stores.Should().ContainSingle().Which;

        return new Rig(context, letters, entry, context.Services.GetRequiredService<WolverineDeadLettersService>());
    }

    private static WolverineDeadLetterFilter Filter(string address = "") =>
        WolverineDeadLetterFilter.FromAddress("https://host/studio/wolverine/dead-letters" + address);

    private static StudioActionLogEntry[] Audit(Rig rig) => [.. rig.Context.Services.GetRequiredService<StudioActionLogService>().GetLatest()];

    [Fact]
    public async Task Every_filter_of_the_address_reaches_the_query_and_a_header_a_tenant_or_message_ids_never_do()
    {
        using Rig rig = MakeRig();
        WolverineDeadLetterFilter filter = Filter("?type=T&exception=E&error=boom&endpoint=local%3A%2F%2Fq%2F&from=2026-12-01T00%3A00Z&to=2026-12-02T00%3A00Z&replayable=yes&archived=only&failure=g1&page=3");

        await rig.Service.ListAsync(rig.Entry, filter, TestContext.Current.CancellationToken);

        DeadLetterEnvelopeQuery query = rig.Letters.Queries.Should().ContainSingle().Which;
        query.PageSize.Should().Be(50);
        query.PageNumber.Should().Be(3);
        query.MessageType.Should().Be("T");
        query.ExceptionType.Should().Be("E");
        query.ExceptionMessage.Should().Be("boom");
        query.ExceptionMessageMatch.Should().Be(DeadLetterMessageMatch.Contains);
        query.ReceivedAt.Should().Be("local://q/");
        query.Range.From.Should().Be(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        query.Range.To.Should().Be(new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero));
        query.RangeOn.Should().Be(DeadLetterTimeField.FailedAt);
        query.Replayable.Should().BeTrue();
        query.Archived.Should().Be(DeadLetterArchiveFilter.Only);
        query.FailureGroup.Should().Be("g1");
        query.Headers.Should().BeNull("Wolverine evaluates a header filter in memory over every match");
        query.HasHeaderFilter().Should().BeFalse();
        query.TenantId.Should().BeNull("Wolverine filters nothing of a tenant inside one database");
        query.MessageIds.Should().BeEmpty("a view is never selected by ids");
    }

    [Fact]
    public async Task A_view_with_no_filter_sends_only_the_page()
    {
        using Rig rig = MakeRig();

        await rig.Service.ListAsync(rig.Entry, Filter(), TestContext.Current.CancellationToken);

        DeadLetterEnvelopeQuery query = rig.Letters.Queries.Should().ContainSingle().Which;
        (query.PageSize, query.PageNumber).Should().Be((50, 1));
        (query.MessageType, query.ExceptionType, query.ExceptionMessage, query.ReceivedAt, query.Replayable, query.Archived, query.FailureGroup).Should().Be(((string?) null, (string?) null, (string?) null, (string?) null, (bool?) null, (DeadLetterArchiveFilter?) null, (string?) null));
        query.RangeOn.Should().Be(DeadLetterTimeField.SentAt, "the range is only set when a bound is");
    }

    [Fact]
    public async Task A_filter_the_store_cannot_apply_is_not_sent()
    {
        using Rig rig = MakeRig();
        rig.Letters.Capabilities = DeadLetterCapabilities.None;

        WolverineDeadLetterListing<WolverineDeadLetterPage> listing = await rig.Service.ListAsync(rig.Entry, Filter("?error=boom&archived=only&failure=g1&type=T"), TestContext.Current.CancellationToken);

        DeadLetterEnvelopeQuery query = rig.Letters.Queries.Should().ContainSingle().Which;
        query.MessageType.Should().Be("T");
        query.ExceptionMessage.Should().BeNull();
        query.ExceptionMessageMatch.Should().BeNull();
        query.Archived.Should().BeNull();
        query.FailureGroup.Should().BeNull();
        listing.Value!.Features.Should().Be(WolverineDeadLetterFeatures.None);
    }

    [Theory]
    [InlineData(DeadLetterCapabilities.FailureGroups, true, false, false, false)]
    [InlineData(DeadLetterCapabilities.ExceptionMessageMatching, false, true, false, false)]
    [InlineData(DeadLetterCapabilities.ArchiveAndRestore, false, false, true, false)]
    [InlineData(DeadLetterCapabilities.ReplayHistory, false, false, false, true)]
    public async Task The_features_are_what_the_store_reports(DeadLetterCapabilities reported, bool groups, bool message, bool archive, bool history)
    {
        using Rig rig = MakeRig();
        rig.Letters.Capabilities = reported;

        WolverineDeadLetterListing<WolverineDeadLetterPage> listing = await rig.Service.ListAsync(rig.Entry, Filter(), TestContext.Current.CancellationToken);

        listing.Value!.Features.Should().Be(new WolverineDeadLetterFeatures(groups, message, archive, history));
    }

    [Fact]
    public async Task A_page_is_fifty_rows_and_the_total_is_wolverines_exact_count_of_everything_the_filter_matches()
    {
        using Rig rig = MakeRig();
        for (int i = 0; i < 120; i++)
        {
            rig.Letters.Items.Add(FakeDeadLetters.Letter(failedAt: Noon.AddMinutes(i), replayable: i % 4 == 0));
        }

        WolverineDeadLetterListing<WolverineDeadLetterPage> third = await rig.Service.ListAsync(rig.Entry, Filter("?page=3"), TestContext.Current.CancellationToken);

        third.Access.Should().Be(WolverineRowAccess.Whole);
        third.Value!.Total.Should().Be(120);
        third.Value.Rows.Should().HaveCount(20);
        third.Value.Rows[0].FailedAt.Should().Be(Noon.AddMinutes(100));
        third.Value.ReplayableTotal.Should().Be(30);

        WolverineDeadLetterListing<WolverineDeadLetterPage> first = await rig.Service.ListAsync(rig.Entry, Filter(), TestContext.Current.CancellationToken);

        first.Value!.Rows.Should().HaveCount(50);
    }

    [Fact]
    public async Task The_replayable_count_is_one_more_query_of_one_row_and_is_not_asked_when_the_filter_knows_it_or_the_store_is_big()
    {
        using Rig rig = MakeRig();
        rig.Letters.Items.Add(FakeDeadLetters.Letter(replayable: true));
        rig.Letters.Items.Add(FakeDeadLetters.Letter());

        await rig.Service.ListAsync(rig.Entry, Filter("?type=Orders.PlaceOrder"), TestContext.Current.CancellationToken);

        rig.Letters.Queries.Should().HaveCount(2);
        DeadLetterEnvelopeQuery counting = rig.Letters.Queries[1];
        (counting.PageSize, counting.PageNumber, counting.Replayable, counting.MessageType).Should().Be((1, 1, true, "Orders.PlaceOrder"));

        // With the filter on replayable, the total is the replayable count: nothing more is asked.
        rig.Letters.Items.Add(FakeDeadLetters.Letter(replayable: true));
        WolverineDeadLetterListing<WolverineDeadLetterPage> yes = await rig.Service.ListAsync(rig.Entry, Filter("?replayable=yes"), TestContext.Current.CancellationToken);
        rig.Letters.Queries.Should().HaveCount(3);
        yes.Value!.ReplayableTotal.Should().Be(2);

        // A filter on not replayable has no replayable count to say.
        WolverineDeadLetterListing<WolverineDeadLetterPage> no = await rig.Service.ListAsync(rig.Entry, Filter("?replayable=no"), TestContext.Current.CancellationToken);
        rig.Letters.Queries.Should().HaveCount(4);
        no.Value!.ReplayableTotal.Should().BeNull();
    }

    [Fact]
    public async Task A_store_with_no_dead_letters_reads_once_and_says_no_replayable_count()
    {
        using Rig rig = MakeRig();

        WolverineDeadLetterListing<WolverineDeadLetterPage> listing = await rig.Service.ListAsync(rig.Entry, Filter(), TestContext.Current.CancellationToken);

        rig.Letters.Queries.Should().ContainSingle();
        listing.Value!.Rows.Should().BeEmpty();
        listing.Value.Total.Should().Be(0);
        listing.Value.ReplayableTotal.Should().BeNull();
    }

    [Theory]
    [InlineData("type", DeadLetterGrouping.MessageType)]
    [InlineData("exception", DeadLetterGrouping.ExceptionType)]
    [InlineData("endpoint", DeadLetterGrouping.Endpoint)]
    [InlineData("failure", DeadLetterGrouping.FailureGroup)]
    public async Task A_grouping_asks_for_the_options_overload_over_the_same_filters_with_no_service_name_and_no_header_or_tenant(string group, DeadLetterGrouping expected)
    {
        using Rig rig = MakeRig();
        rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "A", failedAt: Noon));
        rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "A", failedAt: Noon.AddHours(1)));
        rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "B", failedAt: Noon.AddHours(2)));

        WolverineDeadLetterListing<WolverineDeadLetterGroups> listing = await rig.Service.GroupsAsync(rig.Entry, Filter("?group=" + group + "&type=A"), TestContext.Current.CancellationToken);

        DeadLetterSummaryOptions options = rig.Letters.Summaries.Should().ContainSingle().Which;
        options.Grouping.Should().Be(expected);
        options.Query.MessageType.Should().Be("A");
        options.Query.Headers.Should().BeNull();
        options.Query.TenantId.Should().BeNull();
        options.Query.MessageIds.Should().BeEmpty();
        rig.Letters.Queries.Should().BeEmpty("a grouping is one summary, not a list");
        listing.Value!.Groups.Should().ContainSingle().Which.Count.Should().Be(2);
        listing.Value.Groups[0].FirstFailedAt.Should().Be(Noon);
        listing.Value.Groups[0].LastFailedAt.Should().Be(Noon.AddHours(1));
    }

    [Fact]
    public void A_groups_key_sets_its_filter_and_clears_the_grouping_and_the_page()
    {
        WolverineDeadLetterFilter view = Filter("?group=type&page=4&exception=E");

        view.ForGroup(WolverineGrouping.MessageType, "T").Should().Be(view with { MessageType = "T", Grouping = WolverineGrouping.None, Page = 1 });
        view.ForGroup(WolverineGrouping.Endpoint, "local://q/").Endpoint.Should().Be("local://q/");
        view.ForGroup(WolverineGrouping.FailureGroup, "g").FailureGroup.Should().Be("g");
        view.ForGroup(WolverineGrouping.ExceptionType, "X").ExceptionType.Should().Be("X");
    }

    [Fact]
    public async Task The_whole_store_reads_when_the_policy_allows_it_and_a_tenant_only_visitor_of_a_shared_store_reads_nothing()
    {
        using Rig rig = MakeRig(Shared, MessageStoreRole.Tenant, ["t1", "t2"], policy: true);
        rig.Letters.Items.Add(FakeDeadLetters.Letter(tenant: "t1"));
        rig.Letters.Items.Add(FakeDeadLetters.Letter(tenant: "t2"));

        rig.Context.Authorization.Allow(static resource => resource.TenantId == "t1");
        WolverineDeadLetterListing<WolverineDeadLetterPage> tenantOnly = await rig.Service.ListAsync(rig.Entry, Filter(), TestContext.Current.CancellationToken);
        WolverineDeadLetterListing<WolverineDeadLetterGroups> groups = await rig.Service.GroupsAsync(rig.Entry, Filter("?group=type"), TestContext.Current.CancellationToken);

        tenantOnly.Access.Should().Be(WolverineRowAccess.NeedsWholeStore);
        tenantOnly.Value.Should().BeNull();
        groups.Access.Should().Be(WolverineRowAccess.NeedsWholeStore);
        groups.Value.Should().BeNull();
        rig.Letters.Queries.Should().BeEmpty("no row, no count and no group key of a shared store is read for a visitor who may read a tenant of it");
        rig.Letters.Summaries.Should().BeEmpty();

        rig.Context.Authorization.Allow(static resource => resource.TenantId == null);
        WolverineDeadLetterListing<WolverineDeadLetterPage> whole = await rig.Service.ListAsync(rig.Entry, Filter(), TestContext.Current.CancellationToken);

        whole.Access.Should().Be(WolverineRowAccess.Whole);
        whole.Value!.Rows.Should().HaveCount(2);
        whole.Value.ShowsEveryTenant.Should().BeTrue("the store is shared by its tenants");
    }

    [Fact]
    public async Task The_keys_are_the_three_dimensions_with_no_filter_and_a_refused_visitor_gets_nothing_from_a_snapshot_a_whole_store_visitor_filled()
    {
        using Rig rig = MakeRig(Shared, MessageStoreRole.Tenant, ["t1", "t2"], policy: true);
        rig.Context.ShellOptions.RefreshInterval = TimeSpan.FromMinutes(5);
        rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.Placed", exceptionType: "System.A", endpoint: "local://a/", tenant: "t1"));
        rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.Shipped", exceptionType: "System.B", endpoint: "local://b/", tenant: "t2"));

        rig.Context.Authorization.Allow(static resource => resource.TenantId == null);
        WolverineDeadLetterListing<WolverineDeadLetterKeys> whole = await rig.Service.KeysAsync(rig.Entry, TestContext.Current.CancellationToken);

        whole.Access.Should().Be(WolverineRowAccess.Whole);
        whole.Value!.MessageTypes.Select(static x => x.Key).Should().BeEquivalentTo("Orders.Placed", "Orders.Shipped");
        whole.Value.ExceptionTypes.Select(static x => x.Key).Should().BeEquivalentTo("System.A", "System.B");
        whole.Value.Endpoints.Select(static x => x.Key).Should().BeEquivalentTo("local://a/", "local://b/");
        rig.Letters.Summaries.Should().HaveCount(3);
        rig.Letters.Summaries.Should().OnlyContain(static x => x.Query.MessageType == null && x.Query.ExceptionType == null && x.Query.ReceivedAt == null, "no filter is in force");

        // The snapshot now holds every tenant's keys: a visitor who may read a tenant only is refused before it is served, and nothing is read for them.
        rig.Context.Authorization.Allow(static resource => resource.TenantId == "t1");
        WolverineDeadLetterListing<WolverineDeadLetterKeys> tenantOnly = await rig.Service.KeysAsync(rig.Entry, TestContext.Current.CancellationToken);

        tenantOnly.Access.Should().Be(WolverineRowAccess.NeedsWholeStore);
        tenantOnly.Value.Should().BeNull();
        tenantOnly.Failure.Should().BeNull();
        rig.Letters.Summaries.Should().HaveCount(3);

        // A whole-store visitor again is served by the snapshot, which read once.
        rig.Context.Authorization.Allow(static resource => resource.TenantId == null);
        (await rig.Service.KeysAsync(rig.Entry, TestContext.Current.CancellationToken)).Value.Should().NotBeNull();
        rig.Letters.Summaries.Should().HaveCount(3);
    }

    [Fact]
    public async Task A_store_that_is_exclusively_one_tenants_reads_for_that_tenant_and_asks_for_it_by_name()
    {
        using Rig rig = MakeRig("wolverinedb://postgresql/localhost/red/wolverine", MessageStoreRole.Tenant, ["red"], policy: true);
        rig.Letters.Items.Add(FakeDeadLetters.Letter());
        rig.Context.Authorization.Allow(static resource => resource.TenantId == "red");

        WolverineDeadLetterListing<WolverineDeadLetterPage> listing = await rig.Service.ListAsync(rig.Entry, Filter(), TestContext.Current.CancellationToken);

        listing.Access.Should().Be(WolverineRowAccess.Tenant);
        listing.Value!.Rows.Should().ContainSingle();
        listing.Value.ShowsEveryTenant.Should().BeFalse();
        rig.Context.Authorization.Calls.Select(static x => x.Resource).Should().Equal(new WolverineStoreResource(rig.Entry.Store, null, null), new WolverineStoreResource(rig.Entry.Store, "red", null));
    }

    [Fact]
    public async Task A_tenant_on_the_main_database_does_not_open_the_main_stores_dead_letters_to_a_tenant_only_visitor()
    {
        // GH-5840: a tenant store with the main store's Uri. The main database is shared with the untenanted messages.
        IMessageStore main = FakeMessageStore.Make(Main);
        IMessageStore tenant = FakeMessageStore.Make(Main, MessageStoreRole.Tenant, "t1");
        IMessageStore composite = FakeMessageStore.Make("wolverinedb://multitenanted", MessageStoreRole.Composite);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(main);
        letters.Items.Add(FakeDeadLetters.Letter());
        using WolverineShellContext context = new(
            new FakeStoreParts { Main = composite, MultiTenanted = [new WolverineTenantedParts(composite, main, [tenant])] },
            static o => o.StoreAuthorizationPolicy = "stores");
        context.Authorization.Allow(static resource => resource.TenantId == "t1");
        WolverineStoreEntry entry = context.Services.GetRequiredService<WolverineStoreCatalog>().Stores().Stores.Should().ContainSingle().Which;

        WolverineDeadLetterListing<WolverineDeadLetterPage> listing = await context.Services.GetRequiredService<WolverineDeadLettersService>().ListAsync(entry, Filter(), TestContext.Current.CancellationToken);

        entry.ExclusiveTenant.Should().BeNull();
        listing.Access.Should().Be(WolverineRowAccess.NeedsWholeStore);
        letters.Queries.Should().BeEmpty();
    }

    [Fact]
    public async Task A_failed_read_is_a_value_and_a_refused_one_reads_nothing()
    {
        using Rig rig = MakeRig();
        rig.Letters.Before = () => Task.FromException(new FakeDbException("42P01"));

        WolverineDeadLetterListing<WolverineDeadLetterPage> listing = await rig.Service.ListAsync(rig.Entry, Filter(), TestContext.Current.CancellationToken);

        listing.Value.Should().BeNull();
        listing.Failure.Should().Be(WolverineReadFailure.MissingTables);
        rig.Context.Log.Entries.Where(static x => x.EventId.Id == 9721).Should().NotBeEmpty();
    }

    // ---------------------------------------------------------------------------------------------------
    // One dead letter
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Opening_a_dead_letter_shows_its_facts_headers_and_json_body_masks_a_credential_header_and_audits_the_opening_with_nothing_of_the_body()
    {
        using Rig rig = MakeRig(tenants: null, policy: false);
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(tenant: "t1", replayable: true);
        letter.Envelope.Headers["Authorization"] = "Bearer secret-token";
        letter.Envelope.Headers["X-Trace"] = "abc";
        letter.Envelope.Headers["set-cookie"] = "sid=1";
        rig.Letters.Items.Add(letter);

        WolverineOpening opening = await rig.Service.ShowAsync(rig.Entry, letter.Id.ToString("D"), TestContext.Current.CancellationToken);

        opening.Status.Should().Be(WolverineOpeningStatus.Found);
        WolverineDeadLetterDetail detail = opening.DeadLetter!;
        (detail.Id, detail.MessageType, detail.ExceptionType, detail.TenantId, detail.Attempts, detail.Replayable, detail.CorrelationId).Should().Be((letter.Id, "Orders.PlaceOrder", "System.InvalidOperationException", "t1", 3, true, "corr-1"));
        detail.Endpoint.Should().Be("local://orders/");
        detail.Body.Kind.Should().Be(WolverineBodyKind.Json);
        detail.Body.Text.Should().Be("{\"orderId\":42}");
        detail.Headers.Select(static x => (x.Name, x.Value, x.Masked)).Should().Equal(("Authorization", "masked", true), ("set-cookie", "masked", true), ("X-Trace", "abc", false));
        rig.Letters.Lookups.Should().Equal(letter.Id);
        rig.Letters.Queries.Should().BeEmpty();

        StudioActionLogEntry entry = Audit(rig).Should().ContainSingle().Which;
        entry.Action.Should().Be("OpenDeadLetter");
        entry.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        entry.Target.Should().Be(letter.Id.ToString("D"));
        entry.Scope.Value.Should().Be(new WolverineAuditScope(Main, "t1"));
        (entry.Message ?? string.Empty).Should().NotContain("secret-token").And.NotContain("orderId");

        rig.Context.Log.Entries.Where(static x => x.EventId.Id == 9704).Should().ContainSingle().Which.Level.Should().Be(LogLevel.Information);
        string.Join('\n', rig.Context.Log.Entries.Select(static x => x.Message)).Should().NotContain("secret-token").And.NotContain("orderId");
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task A_malformed_or_missing_id_is_not_found_and_reads_nothing(string? id)
    {
        using Rig rig = MakeRig();

        WolverineOpening opening = await rig.Service.ShowAsync(rig.Entry, id, TestContext.Current.CancellationToken);

        opening.Should().Be(new WolverineOpening(WolverineOpeningStatus.NotFound, null, null));
        rig.Letters.Lookups.Should().BeEmpty();
        Audit(rig).Should().BeEmpty();
    }

    [Fact]
    public async Task An_id_no_dead_letter_has_is_not_found_and_not_audited()
    {
        using Rig rig = MakeRig();

        WolverineOpening opening = await rig.Service.ShowAsync(rig.Entry, Guid.NewGuid().ToString("D"), TestContext.Current.CancellationToken);

        opening.Should().Be(new WolverineOpening(WolverineOpeningStatus.NotFound, null, null));
        Audit(rig).Should().BeEmpty();
    }

    [Fact]
    public async Task A_dead_letter_is_asked_with_its_own_tenant_and_a_refusal_reads_as_missing_and_is_audited_as_9703()
    {
        using Rig rig = MakeRig(Shared, MessageStoreRole.Tenant, ["t1", "t2"], policy: true);
        DeadLetterEnvelope mine = FakeDeadLetters.Letter(tenant: "t1");
        DeadLetterEnvelope theirs = FakeDeadLetters.Letter(tenant: "t2");
        rig.Letters.Items.Add(mine);
        rig.Letters.Items.Add(theirs);
        rig.Context.Authorization.Allow(static resource => resource.TenantId == "t1");

        WolverineOpening opened = await rig.Service.ShowAsync(rig.Entry, mine.Id.ToString("D"), TestContext.Current.CancellationToken);
        WolverineOpening refused = await rig.Service.ShowAsync(rig.Entry, theirs.Id.ToString("D"), TestContext.Current.CancellationToken);
        WolverineOpening missing = await rig.Service.ShowAsync(rig.Entry, Guid.NewGuid().ToString("D"), TestContext.Current.CancellationToken);
        WolverineOpening malformed = await rig.Service.ShowAsync(rig.Entry, "x", TestContext.Current.CancellationToken);

        opened.Status.Should().Be(WolverineOpeningStatus.Found);
        refused.Should().Be(missing, "a refusal does not tell a visitor that the id exists");
        malformed.Should().Be(missing);
        rig.Context.Authorization.Calls.Select(static x => x.Resource.TenantId).Should().Contain(["t1", "t2"]);

        StudioActionLogEntry[] entries = Audit(rig);
        entries.Should().HaveCount(2);
        entries.Single(static x => x.Outcome == StudioActionOutcome.Succeeded).Scope.Value.Should().Be(new WolverineAuditScope(Shared, "t1"));
        StudioActionLogEntry denied = entries.Single(static x => x.Outcome == StudioActionOutcome.Refused);
        denied.Scope.Value.Should().Be(new WolverineAuditScope(Shared, "t2"));
        denied.Target.Should().Be(theirs.Id.ToString("D"));
        denied.Message.Should().Be("Refused by the store or write policy.");
        rig.Context.Log.Entries.Where(static x => x.EventId.Id == 9703).Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);
    }

    [Fact]
    public async Task A_dead_letter_with_no_tenant_is_asked_as_the_whole_store_and_one_in_an_exclusive_tenants_database_opens_for_that_tenant()
    {
        using Rig whole = MakeRig(policy: true);
        DeadLetterEnvelope untenanted = FakeDeadLetters.Letter();
        whole.Letters.Items.Add(untenanted);
        whole.Context.Authorization.Allow(static resource => resource.TenantId == "t1");

        (await whole.Service.ShowAsync(whole.Entry, untenanted.Id.ToString("D"), TestContext.Current.CancellationToken)).Status.Should().Be(WolverineOpeningStatus.NotFound);
        whole.Context.Authorization.Calls.Select(static x => x.Resource).Should().Equal(new WolverineStoreResource(Main, null, null));

        using Rig exclusive = MakeRig("wolverinedb://postgresql/localhost/red/wolverine", MessageStoreRole.Tenant, ["red"], policy: true);
        DeadLetterEnvelope inRed = FakeDeadLetters.Letter();
        exclusive.Letters.Items.Add(inRed);
        exclusive.Context.Authorization.Allow(static resource => resource.TenantId == "red");

        (await exclusive.Service.ShowAsync(exclusive.Entry, inRed.Id.ToString("D"), TestContext.Current.CancellationToken)).Status.Should().Be(WolverineOpeningStatus.Found);
    }

    [Fact]
    public async Task A_dead_letter_that_failed_before_its_time_was_read_has_no_sent_time_and_no_failure_time_in_the_table_the_detail_and_the_groups()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope unrecorded = FakeDeadLetters.Letter(unrecordedTime: true);
        DeadLetterEnvelope recorded = FakeDeadLetters.Letter(failedAt: Noon);
        rig.Letters.Items.AddRange([unrecorded, recorded]);
        DeadLetterEnvelope unrecordedOther = FakeDeadLetters.Letter(messageType: "Orders.Other", unrecordedTime: true);
        rig.Letters.Items.Add(unrecordedOther);

        WolverineDeadLetterDetail detail = (await rig.Service.ShowAsync(rig.Entry, unrecorded.Id.ToString("D"), TestContext.Current.CancellationToken)).DeadLetter!;
        WolverineDeadLetterListing<WolverineDeadLetterPage> listing = await rig.Service.ListAsync(rig.Entry, Filter(), TestContext.Current.CancellationToken);

        detail.SentAt.Should().BeNull("the first year is no time a message was sent");
        detail.FailedAt.Should().BeNull();
        listing.Value!.Rows.Single(x => x.Id == unrecorded.Id).FailedAt.Should().BeNull();
        listing.Value.Rows.Single(x => x.Id == recorded.Id).FailedAt.Should().Be(Noon);
        WolverineDeadLetterListing<WolverineDeadLetterGroups> grouped = await rig.Service.GroupsAsync(rig.Entry, Filter("?group=type&type=Orders.Other"), TestContext.Current.CancellationToken);
        WolverineDeadLetterGroup group = grouped.Value!.Groups.Should().ContainSingle().Which;
        group.FirstFailedAt.Should().BeNull("the earliest time of the group is minus infinity, which is no time");
        group.LastFailedAt.Should().BeNull();
        WolverineDisplay.Recorded(DateTimeOffset.MinValue).Should().BeNull();
        WolverineDisplay.Recorded(Noon).Should().Be(Noon);
        WolverineDisplay.Recorded(null).Should().BeNull();
    }

    [Fact]
    public async Task A_dead_letter_with_no_body_stored_is_none_and_one_that_is_not_json_is_text_or_its_size()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope none = FakeDeadLetters.Letter(body: null);
        DeadLetterEnvelope binary = FakeDeadLetters.Letter(body: "\u0008\u0001\u0012\u0003abc", contentType: "application/protobuf");
        DeadLetterEnvelope lie = FakeDeadLetters.Letter(body: "{ not json", contentType: "application/json");
        rig.Letters.Items.AddRange([none, binary, lie]);

        WolverineBody noBody = (await rig.Service.ShowAsync(rig.Entry, none.Id.ToString("D"), TestContext.Current.CancellationToken)).DeadLetter!.Body;
        WolverineBody opaque = (await rig.Service.ShowAsync(rig.Entry, binary.Id.ToString("D"), TestContext.Current.CancellationToken)).DeadLetter!.Body;
        WolverineBody notJson = (await rig.Service.ShowAsync(rig.Entry, lie.Id.ToString("D"), TestContext.Current.CancellationToken)).DeadLetter!.Body;

        noBody.Should().Be(new WolverineBody(WolverineBodyKind.None, null, 0, "application/json"));
        opaque.Should().Be(new WolverineBody(WolverineBodyKind.Opaque, null, 7, "application/protobuf"));
        notJson.Should().Be(new WolverineBody(WolverineBodyKind.Text, "{ not json", 10, "application/json", "LineNumber: 0 | BytePositionInLine: 2"));
    }

    [Fact]
    public void A_body_over_a_mebibyte_is_its_size_only_and_json_is_recognised_by_its_bytes_whatever_the_content_type_says()
    {
        byte[] big = new byte[(1024 * 1024) + 1];
        Array.Fill(big, (byte) '1');

        WolverineBody.Describe(big, "application/json").Should().Be(new WolverineBody(WolverineBodyKind.TooLarge, null, big.Length, "application/json"));
        WolverineBody.Describe(new byte[1024 * 1024], "application/json").Kind.Should().NotBe(WolverineBodyKind.TooLarge);
        WolverineBody.Describe("{\"a\":1}"u8.ToArray(), "application/vnd.api+JSON; charset=utf-8").Kind.Should().Be(WolverineBodyKind.Json);
        WolverineBody.Describe("{\"a\":1}"u8.ToArray(), "text/plain").Kind.Should().Be(WolverineBodyKind.Json);
        WolverineBody.Describe("{\"a\":1}"u8.ToArray(), null).Kind.Should().Be(WolverineBodyKind.Json);
        WolverineBody.Describe([0xEF, 0xBB, 0xBF, .. "{\"a\":1}"u8], "application/json").Should().Be(new WolverineBody(WolverineBodyKind.Json, "{\"a\":1}", 10, "application/json"), "a byte order mark is no part of the text");
        WolverineBody.Describe([0xFF, 0xFE, 0x7B], "application/json").Kind.Should().Be(WolverineBodyKind.Opaque, "bytes that are not UTF-8 are not JSON");
        WolverineBody.Describe([], "application/json").Kind.Should().Be(WolverineBodyKind.None);
        WolverineBody.Describe(null, null).Kind.Should().Be(WolverineBodyKind.None);
    }

    /// <summary>What is text and not JSON is text whatever the content type says (#317), and where the parser stopped is said only when the content type claims JSON; a control character but a tab and line breaks makes it no text.</summary>
    [Theory]
    [InlineData("<order id=\"7\"/>", "application/xml", true, null)]
    [InlineData("a plain body", null, true, null)]
    [InlineData("tab\there\r\nand a second line: päivää ✓", "text/plain", true, null)]
    [InlineData("{\"a\":1,\n  \"b\": tru", "application/json; charset=utf-8", true, "LineNumber: 1 | BytePositionInLine: 10")]
    [InlineData("   ", "text/plain", true, null)]
    [InlineData("nul\0inside", "text/plain", false, null)]
    [InlineData("\u001b[31mred", "text/plain", false, null)]
    [InlineData("next\u0085line", "application/json", false, null)]
    public void A_body_that_is_text_and_not_json_is_text_and_one_with_a_control_character_is_its_size(string body, string? contentType, bool isText, string? stoppedAt)
    {
        byte[] data = System.Text.Encoding.UTF8.GetBytes(body);

        WolverineBody.Describe(data, contentType).Should().Be(new WolverineBody(isText ? WolverineBodyKind.Text : WolverineBodyKind.Opaque, isText ? body : null, data.Length, contentType, stoppedAt));
    }

    [Theory]
    [InlineData("authorization", true)]
    [InlineData("Authorization", true)]
    [InlineData("PROXY-AUTHORIZATION", true)]
    [InlineData("Cookie", true)]
    [InlineData("Set-Cookie", true)]
    [InlineData("x-api-key", true)]
    [InlineData("X-Api-Key", true)]
    [InlineData("x-trace", false)]
    [InlineData("authorization-x", false)]
    public void A_credential_header_is_masked_whatever_its_case_and_nothing_else_is(string name, bool masked)
    {
        WolverineHeader header = WolverineHeader.Of(name, "value");

        header.Masked.Should().Be(masked);
        header.Value.Should().Be(masked ? "masked" : "value");
    }

    [Fact]
    public async Task A_read_that_fails_while_opening_is_a_failure_and_not_a_missing_dead_letter()
    {
        using Rig rig = MakeRig();
        rig.Letters.Before = () => Task.FromException(new FakeDbException("42501"));

        WolverineOpening opening = await rig.Service.ShowAsync(rig.Entry, Guid.NewGuid().ToString("D"), TestContext.Current.CancellationToken);

        opening.Should().Be(new WolverineOpening(WolverineOpeningStatus.Failed, null, WolverineReadFailure.Failed));
        Audit(rig).Should().BeEmpty();
    }

    // ---------------------------------------------------------------------------------------------------------------------------------- a short name finds its dead letters (#258)

    [Theory]
    [InlineData("Some.Namespace.LabelQueueItemsAdded", "LabelQueueItemsAdded", true)]
    [InlineData("Some.Namespace.LabelQueueItemsAdded", "labelqueueitemsadded", true)]
    [InlineData("Some.Namespace.LabelQueueItemsAdded", "Namespace.LabelQueueItemsAdded", true)]
    [InlineData("Some.Namespace.LabelQueueItemsAdded", "Some.Namespace.LabelQueueItemsAdded", true)]
    [InlineData("Some.Namespace.Outer+Inner", "Inner", true)]
    [InlineData("Some.Namespace.LabelQueueItemsAdded", "QueueItemsAdded", false)]
    [InlineData("Some.Namespace.LabelQueueItemsAdded", "Label", false)]
    [InlineData("LabelQueueItemsAdded", "ItemsAdded", false)]
    [InlineData("Some.Namespace.LabelQueueItemsAdded", "Other.LabelQueueItemsAdded", false)]
    [InlineData("com.example.session.reserved.v1", "reserved.v1", true)]
    [InlineData("com.example.session.completed.v1", "reserved.v1", false)]
    [InlineData("com.example.session.reserved.v1", "v1", true)]
    public void A_type_is_what_was_typed_when_it_is_the_same_name_or_ends_with_it_after_a_dot_or_a_plus_ignoring_case(string key, string typed, bool matches) =>
        WolverineDeadLettersService.TypeMatches(key, typed).Should().Be(matches);

    [Theory]
    [InlineData("local://label.queue.items.added/", "local://", true)]
    [InlineData("local://label.queue.items.added/", "QUEUE.items", true)]
    [InlineData("rabbitmq://queue/orders", "orders", true)]
    [InlineData("rabbitmq://queue/orders", "invoices", false)]
    public void An_endpoint_is_what_was_typed_when_its_address_contains_it_ignoring_case(string key, string typed, bool matches) =>
        WolverineDeadLettersService.EndpointMatches(key, typed).Should().Be(matches);

    private static void FillThreeTypes(Rig rig)
    {
        rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "Some.Namespace.LabelQueueItemsAdded", exceptionType: "Npgsql.PostgresException", endpoint: "local://label.queue/", failedAt: Noon));
        rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "Other.Namespace.LabelQueueItemsAdded", exceptionType: "Npgsql.PostgresException", endpoint: "local://label.queue/", failedAt: Noon.AddHours(1)));
        rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "Some.Namespace.OrderPlaced", exceptionType: "System.InvalidOperationException", endpoint: "rabbitmq://queue/orders", failedAt: Noon.AddHours(2)));
    }

    [Fact]
    public async Task Matching_reads_each_set_filters_grouping_with_that_filter_cleared_and_keeps_the_others_and_no_other_read_is_made()
    {
        using Rig rig = MakeRig();
        FillThreeTypes(rig);

        WolverineDeadLetterListing<WolverineDeadLetterMatches> listing = await rig.Service.MatchesAsync(
            rig.Entry, Filter("?type=LabelQueueItemsAdded&exception=PostgresException&endpoint=label&replayable=no&page=3"), TestContext.Current.CancellationToken);

        DeadLetterSummaryOptions[] summaries = [.. rig.Letters.Summaries];
        summaries.Select(static x => x.Grouping).Should().Equal(DeadLetterGrouping.MessageType, DeadLetterGrouping.ExceptionType, DeadLetterGrouping.Endpoint);

        // Each grouping is asked under the other filters and not under its own, from the first page.
        summaries[0].Query.MessageType.Should().BeNull();
        summaries[0].Query.ExceptionType.Should().Be("PostgresException");
        summaries[0].Query.ReceivedAt.Should().Be("label");
        summaries[1].Query.MessageType.Should().Be("LabelQueueItemsAdded");
        summaries[1].Query.ExceptionType.Should().BeNull();
        summaries[2].Query.ReceivedAt.Should().BeNull();
        summaries.Should().OnlyContain(static x => x.Query.Replayable == false && x.Query.PageNumber == 1 && x.Query.Headers == null && x.Query.TenantId == null);
        rig.Letters.Queries.Should().BeEmpty("the matching is the grouping's read, and nothing else");
        rig.Letters.Lookups.Should().BeEmpty();
        listing.Value.Should().NotBeNull();
    }

    [Fact]
    public async Task Matching_gives_the_keys_each_set_filter_names_and_nothing_for_one_that_is_not_set()
    {
        using Rig rig = MakeRig();
        FillThreeTypes(rig);

        WolverineDeadLetterMatches both = (await rig.Service.MatchesAsync(rig.Entry, Filter("?type=LabelQueueItemsAdded"), TestContext.Current.CancellationToken)).Value!;

        both.MessageTypes.Should().BeEquivalentTo("Some.Namespace.LabelQueueItemsAdded", "Other.Namespace.LabelQueueItemsAdded");
        both.ExceptionTypes.Should().BeEmpty();
        both.Endpoints.Should().BeEmpty();
        rig.Letters.Summaries.Should().ContainSingle("only a set filter is read");

        WolverineDeadLetterMatches exception = (await rig.Service.MatchesAsync(rig.Entry, Filter("?exception=PostgresException"), TestContext.Current.CancellationToken)).Value!;
        WolverineDeadLetterMatches endpoint = (await rig.Service.MatchesAsync(rig.Entry, Filter("?endpoint=ORDERS"), TestContext.Current.CancellationToken)).Value!;

        exception.ExceptionTypes.Should().Equal("Npgsql.PostgresException");
        exception.MessageTypes.Should().BeEmpty();
        endpoint.Endpoints.Should().Equal("rabbitmq://queue/orders");
        endpoint.ExceptionTypes.Should().BeEmpty();
    }

    [Fact]
    public async Task Matching_a_text_that_is_a_key_says_so_and_a_filter_in_force_narrows_the_keys_to_what_it_leaves()
    {
        using Rig rig = MakeRig();
        FillThreeTypes(rig);

        (await rig.Service.MatchesAsync(rig.Entry, Filter("?type=Some.Namespace.OrderPlaced"), TestContext.Current.CancellationToken)).Value!.MessageTypes.Should().Equal("Some.Namespace.OrderPlaced");

        // The exception type is in force: only the message types of Npgsql's dead letters are keys.
        (await rig.Service.MatchesAsync(rig.Entry, Filter("?type=OrderPlaced&exception=Npgsql.PostgresException"), TestContext.Current.CancellationToken)).Value!.MessageTypes.Should().BeEmpty();
    }

    [Fact]
    public async Task Matching_never_offers_an_endpoint_that_was_shown_cleaned_because_it_is_not_the_address_wolverine_matches()
    {
        using Rig rig = MakeRig();
        rig.Letters.Items.Add(FakeDeadLetters.Letter(endpoint: "rabbitmq://user:secret@host/queue/orders"));
        rig.Letters.Items.Add(FakeDeadLetters.Letter(endpoint: "local://orders/"));

        WolverineDeadLetterMatches matches = (await rig.Service.MatchesAsync(rig.Entry, Filter("?endpoint=orders"), TestContext.Current.CancellationToken)).Value!;

        matches.Endpoints.Should().Equal("local://orders/");
        matches.Endpoints.Should().NotContain(static x => x.Contains("secret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Matching_is_refused_for_a_tenant_only_visitor_of_a_shared_store_and_a_failed_read_is_a_failure()
    {
        using Rig shared = MakeRig(Shared, MessageStoreRole.Tenant, ["t1", "t2"], policy: true);
        FillThreeTypes(shared);
        shared.Context.Authorization.Allow(static resource => resource.TenantId == "t1");

        WolverineDeadLetterListing<WolverineDeadLetterMatches> refused = await shared.Service.MatchesAsync(shared.Entry, Filter("?type=OrderPlaced"), TestContext.Current.CancellationToken);

        refused.Access.Should().Be(WolverineRowAccess.NeedsWholeStore);
        refused.Value.Should().BeNull();
        shared.Letters.Summaries.Should().BeEmpty("nothing of the store is read for a visitor who may not read it whole");

        using Rig failing = MakeRig();
        failing.Letters.Before = () => Task.FromException(new FakeDbException("42501"));

        WolverineDeadLetterListing<WolverineDeadLetterMatches> failed = await failing.Service.MatchesAsync(failing.Entry, Filter("?type=OrderPlaced"), TestContext.Current.CancellationToken);

        failed.Value.Should().BeNull();
        failed.Failure.Should().Be(WolverineReadFailure.Failed);
    }
}
