using Marten;
using Marten.Storage;

using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Tenants;
using DataStudio.Marten.Tests.Projections;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Services;

namespace DataStudio.Marten.Tests.Services;

/// <summary>
/// 1.2-SCOPE-2 T2 to T9: who is listed, how they are paged, which columns a visitor below the activity gate is shown, and that nothing is
/// read for what is withheld. Every store here is built and never connected to: a read that is attempted fails against an
/// <c>.invalid</c> host and is visible as the row's <c>ReadProblem</c>, so "no statement ran" is a row with none.
/// </summary>
public class TenantOverviewServiceTests
{
    private const string FirstConnection = "Host=scope2-a.invalid;Database=one;Username=u;Password=p";

    private const string SecondConnection = "Host=scope2-b.invalid;Database=two;Username=u;Password=p";

    private const string StorePolicy = "store-policy";

    private const string WritePolicy = "write-policy";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly StudioScope DefaultScope = new("default", string.Empty, null);

    /// <summary>What a capability that is off says, by itself or by a master switch: one sentence, which ends with <paramref name="why" />.</summary>
    private static string Withheld(string why) =>
        "Row estimates and last events compare tenants with one another, so they are shown with ViewDatabaseActivity, as T18's tenant skew is: "
        + "MartenOptions.Capabilities.ViewDatabaseActivity on, and your account's write policy allowing it for this database (" + why + ").";

    /// <summary>What a refusal of the question that names the capability says, in full: the store policy answers it where the host set no write policy, so both options are named.</summary>
    private const string WritePolicyRefusal =
        "Your account may not see this database's row estimates and last events. The write policy (MartenOptions.WriteAuthorizationPolicy, or StoreAuthorizationPolicy when no write policy is set) refused "
        + "ViewDatabaseActivity for this Marten store and database as a whole, with no tenant selected: row estimates and last events compare tenants with one another.";

    /// <summary>What a refusal of the store policy's own question says, in full.</summary>
    private const string StorePolicyRefusal =
        "Your account may not see this database's row estimates and last events. The store policy (MartenOptions.StoreAuthorizationPolicy) refused this Marten store "
        + "and database as a whole, with no tenant selected: row estimates and last events compare tenants with one another.";

    /// <summary>The page's one reason, which holds for every database on it, is this one, and the cells of every row say it too.</summary>
    private static void AssertWithheldFromEveryRow(TenantOverview overview, string reason)
    {
        TenantVolumesWithheld withheld = overview.VolumesWithheld.Should().ContainSingle().Subject;
        withheld.Reason.Should().Be(reason);
        withheld.Databases.Should().BeEmpty("it holds for every database on the page, so none is named");
        overview.Rows.Should().NotBeEmpty().And.OnlyContain(x => x.Documents == TenantCell.Dash(reason) && x.Events == x.Documents && x.Streams == x.Documents && x.LastEvent == x.Documents);
    }

    // -------------------------------------------------------------------------------------------------
    // Which tenants, and the first gate
    // -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_store_with_nothing_conjoined_keeps_no_tenants()
    {
        await using Harness harness = Harness.Create(static options => options.Schema.For<PlainNote>());

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        overview.KeepsNoTenants.Should().BeTrue();
        overview.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task A_scope_the_store_policy_refuses_is_a_value_and_reads_nothing()
    {
        await using Harness harness = Harness.Create(Conjoined, policies: true);
        harness.Policies.DenyEverything();

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        overview.Refusal.Should().Be(TenantOverviewRefusal.StorePolicy);
        overview.Rows.Should().BeEmpty();
        harness.Policies.Calls.First().Resource.TenantId.Should().BeNull("the first question is the database as a whole, never the scope's tenant");
    }

    [Fact]
    public async Task A_store_nothing_is_registered_under_is_unavailable_not_an_exception()
    {
        await using Harness harness = Harness.Create(Conjoined);

        TenantOverview overview = await harness.Service.GetAsync(new StudioScope("ghost", string.Empty, null), new TenantOverviewRequest(), Token);

        overview.Refusal.Should().Be(TenantOverviewRefusal.Unavailable);
    }

    [Fact]
    public async Task The_tenants_are_the_ones_the_picker_would_offer_and_a_refused_one_is_neither_listed_nor_counted()
    {
        await using Harness harness = Harness.Create(Conjoined, policies: true, known: ["acme", "globex", "initech"]);
        harness.Policies.Allow(static resource => resource.TenantId != "globex");

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        overview.Rows.Select(static x => x.TenantId).Should().Equal("acme", "initech");
        overview.UnderPolicy.Should().BeTrue("a policy filters the listing, so it is never claimed to be complete");

        harness.Policies.Calls.Select(static x => (x.Resource.TenantId, x.Resource.Capability))
            .Should().Contain(("globex", null), "each tenant is asked as the picker asks");
    }

    [Fact]
    public async Task The_tenants_are_paged_at_twenty_five_and_capped_at_two_hundred()
    {
        string[] known = [.. Enumerable.Range(0, 230).Select(static x => "t" + x.ToString("000", System.Globalization.CultureInfo.InvariantCulture))];
        await using Harness harness = Harness.Create(Conjoined, known: known);

        TenantOverview first = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest { Page = 0 }, Token);
        TenantOverview eighth = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest { Page = 7 }, Token);
        TenantOverview beyond = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest { Page = 99 }, Token);

        first.Rows.Should().HaveCount(25);
        first.Rows[0].TenantId.Should().Be("t000");
        first.HasNext.Should().BeTrue();
        first.ListTruncated.Should().BeTrue("230 tenants are listed 200 at most");

        eighth.Rows.Should().HaveCount(25, "page 8 of 8 holds tenants 175 to 199");
        eighth.Rows[^1].TenantId.Should().Be("t199");
        eighth.HasNext.Should().BeFalse();

        beyond.Page.Should().Be(7, "a page past the end is the last");
    }

    [Fact]
    public async Task A_prefix_narrows_the_list_in_memory_and_ignores_case()
    {
        await using Harness harness = Harness.Create(Conjoined, known: ["acme", "Acorn", "globex"]);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest { Filter = "ac" }, Token);

        overview.Rows.Select(static x => x.TenantId).Should().Equal("Acorn", "acme");
    }

    [Fact]
    public async Task With_no_page_asked_the_scopes_tenant_opens_the_page_that_holds_it()
    {
        string[] known = [.. Enumerable.Range(0, 60).Select(static x => "t" + x.ToString("00", System.Globalization.CultureInfo.InvariantCulture))];
        await using Harness harness = Harness.Create(Conjoined, known: known);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope with { TenantId = "t40" }, new TenantOverviewRequest(), Token);

        overview.Page.Should().Be(1);
        overview.Rows.Select(static x => x.TenantId).Should().Contain("t40");
    }

    [Fact]
    public async Task Known_ids_on_a_store_with_several_databases_are_placed_in_none()
    {
        await using Harness harness = Harness.CreateStatic(known: ["acme", "globex"]);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        overview.IdsWithoutDatabases.Should().BeTrue();
        overview.Rows.Should().OnlyContain(static x => x.DatabaseId == string.Empty && x.Placement == TenantPlacement.NotPlaced);
        overview.Rows.Select(static x => x.TenantId).Should().Equal("acme", "globex");
    }

    [Fact]
    public async Task With_discovery_off_and_no_ids_there_is_nothing_to_list_and_it_says_so()
    {
        await using Harness harness = Harness.Create(Conjoined, discover: false);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        overview.ListUnavailable.Should().BeTrue();
        overview.ListFailed.Should().BeFalse("discovery being off is a choice, not a failure");
        overview.ListNothingYet.Should().BeFalse();
        overview.Rows.Should().BeEmpty();
    }

    /// <summary>
    /// #215: the selected database's own read failed, and another database lists a tenant. The failure is said whatever the others list - the rows of the other database are not a
    /// complete list of the scope - and the rows are still there.
    /// </summary>
    [Fact]
    public async Task A_failed_database_beside_a_listed_one_is_failed_and_the_other_rows_stay()
    {
        await using Harness harness = Harness.CreateFirstFailingSecondListing();

        // Marten does not promise an order of a static tenancy's databases, so the scope names the one that lists nothing.
        string failing = (await harness.Store.Storage.AllDatabases()).Single(static x => x.Id.Server.Contains("scope2-a", StringComparison.Ordinal)).Id.Identity;

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope with { DatabaseId = failing }, new TenantOverviewRequest(), Token);

        overview.ListFailed.Should().BeTrue("the scope's own database could not be read, whatever another one lists");
        overview.Rows.Select(static x => x.TenantId).Should().Equal("globex");
        overview.ListUnavailable.Should().BeFalse();
        overview.ListNothingYet.Should().BeFalse();
    }

    /// <summary>#215: the read that lists the tenants failed (the store is never connected to here), which is not "discovery is off".</summary>
    [Fact]
    public async Task A_failed_discovery_is_its_own_state_and_not_discovery_being_off()
    {
        await using Harness harness = Harness.Create(Conjoined);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        overview.ListFailed.Should().BeTrue();
        overview.ListUnavailable.Should().BeFalse();
        overview.ListNothingYet.Should().BeFalse();
        overview.Rows.Should().BeEmpty();
    }

    // -------------------------------------------------------------------------------------------------
    // Placement from the one enumeration
    // -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_database_per_tenant_places_each_tenant_in_its_own_database_and_a_shared_one_in_shared_tables()
    {
        await using Harness harness = Harness.CreateStatic(known: null);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        TenantRow acme = overview.Rows.Single(static x => x.TenantId == "acme");
        acme.Placement.Should().Be(TenantPlacement.OwnDatabase);
        acme.PlacementText.Should().Be("Own database");

        overview.Rows.Where(static x => x.TenantId is "globex" or "initech").Should().OnlyContain(static x => x.Placement == TenantPlacement.SharedTables,
            "this database holds two tenants, so neither is exclusive");
        overview.Rows.Select(static x => x.DatabaseId).Distinct().Should().HaveCount(2, "the rows carry the database each was listed in");
    }

    // -------------------------------------------------------------------------------------------------
    // T9: the activity gate, and nothing read for what is withheld
    // -------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false, false, "the capability is off")]
    [InlineData(false, true, "the capability is off while ReadOnly is on")]
    [InlineData(true, true, "the capability is off while ReadOnly is on")]
    public async Task Below_the_activity_gate_the_volume_columns_are_withheld_and_no_statement_is_attempted(bool activity, bool readOnly, string why)
    {
        await using Harness harness = Harness.Create(Conjoined, known: ["acme", "globex"], activity: activity, readOnly: readOnly);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        AssertWithheldFromEveryRow(overview, Withheld(why));
        overview.Rows.Should().OnlyContain(static x => x.ReadProblem == null, "no connection was attempted: a read of an unreachable host would show as a problem");
    }

    /// <summary>With no write policy the store policy answers the question that names the capability, and the note must not send the host to an option it never set.</summary>
    [Theory]
    [InlineData(WritePolicy)]
    [InlineData(null)]
    public async Task With_the_capability_refused_by_a_policy_the_columns_are_still_withheld_and_both_options_are_named(string? writePolicy)
    {
        await using Harness harness = Harness.Create(Conjoined, policies: true, known: ["acme"], activity: true, writePolicy: writePolicy);
        harness.Policies.Allow(static resource => resource.Capability is null);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        harness.Policies.Calls.Where(static x => x.Resource.Capability != null).Should().NotBeEmpty().And.OnlyContain(x => x.Policy == (writePolicy ?? StorePolicy), "the premise: this is the policy that refused");
        AssertWithheldFromEveryRow(overview, WritePolicyRefusal);
        overview.Rows.Should().OnlyContain(static x => x.ReadProblem == null);
        overview.Rows.Select(static x => x.TenantId).Should().Equal(["acme"], "the names are the picker's, not the activity gate's");
    }

    /// <summary>
    /// The store policy has allowed the database before its tenants are listed, so it refuses here only when its answer changed while the page was read, or when it
    /// stopped answering. The note then names it and not the write policy, which is never asked.
    /// </summary>
    [Fact]
    public async Task A_database_the_store_policy_refuses_at_the_gate_is_withheld_and_that_policy_is_named()
    {
        await using Harness harness = Harness.Create(Conjoined, policies: true, known: ["acme"], activity: true);
        bool listed = false;
        harness.Policies.Allow(resource =>
        {
            listed |= resource.TenantId is not null;
            return resource.TenantId is not null || resource.Capability is not null || !listed;
        });

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        AssertWithheldFromEveryRow(overview, StorePolicyRefusal);
        overview.Rows.Should().ContainSingle().Which.ReadProblem.Should().BeNull("nothing was read");
        harness.Policies.Calls.Should().NotContain(static x => x.Resource.Capability != null, "the write policy is not asked about a database the store policy refused");
        harness.Ring.Should().BeEmpty("the page asks on every load, and a refusal is nothing a person did");
    }

    /// <summary>
    /// The scope names the database the write policy allows, so a gate asked about the scope's database in place of each row's would read the other one's volumes too.
    /// </summary>
    [Fact]
    public async Task The_gate_is_asked_of_each_database_and_only_the_one_it_allows_is_read()
    {
        await using Harness harness = Harness.CreateStatic(known: null, policies: true, activity: true);
        IReadOnlyList<IMartenDatabase> databases = await harness.Store.Storage.AllDatabases();
        string allowed = databases.Single(static x => x.Id.Server.Contains("scope2-a", StringComparison.Ordinal)).Id.Identity;
        string refused = databases.Single(static x => x.Id.Server.Contains("scope2-b", StringComparison.Ordinal)).Id.Identity;
        harness.Policies.Allow(resource => resource.Capability is null || resource.DatabaseIdentifier == allowed);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope with { DatabaseId = allowed }, new TenantOverviewRequest(), Token);

        harness.Policies.Calls.Where(static x => x.Resource.Capability != null)
            .Select(static x => (x.Policy, x.Resource.DatabaseIdentifier, x.Resource.TenantId, x.Resource.Capability))
            .Should().BeEquivalentTo(
                [
                    (WritePolicy, allowed, (string?) null, nameof(StudioCapability.ViewDatabaseActivity)),
                    (WritePolicy, refused, (string?) null, nameof(StudioCapability.ViewDatabaseActivity)),
                ],
                "each database is asked about once, as a whole and by its own identity");

        TenantVolumesWithheld withheld = overview.VolumesWithheld.Should().ContainSingle("the refused database is explained beside one that is read").Subject;
        withheld.Reason.Should().Be(WritePolicyRefusal);
        withheld.Databases.Should().Equal(refused);
        overview.Rows.Where(x => x.DatabaseId == refused).Should().HaveCount(2)
            .And.OnlyContain(static x => x.ReadProblem == null && x.Documents.Title == WritePolicyRefusal);
        overview.Rows.Should().ContainSingle(x => x.DatabaseId == allowed).Which.ReadProblem.Should().StartWith("could not be read", "its host is unreachable, so a read was attempted");
        harness.Ring.Should().ContainSingle("only the database the policy allowed was read").Which.DatabaseScope()!.DatabaseId.Should().Be(allowed);
    }

    /// <summary>
    /// Both databases are refused, each by another policy: each is named with its own reason, above the table and in its rows' cells. acme's database is acme's alone, so its projections are read below
    /// the gate and that read fails here, which must not leave its volumes at "not read".
    /// </summary>
    [Fact]
    public async Task Two_databases_refused_by_different_policies_are_each_named_with_their_own_reason()
    {
        await using Harness harness = Harness.CreateStatic(known: null, policies: true, activity: true);
        IReadOnlyList<IMartenDatabase> databases = await harness.Store.Storage.AllDatabases();
        string first = databases.Single(static x => x.Id.Server.Contains("scope2-a", StringComparison.Ordinal)).Id.Identity;
        string second = databases.Single(static x => x.Id.Server.Contains("scope2-b", StringComparison.Ordinal)).Id.Identity;
        bool listed = false;
        harness.Policies.Allow(resource =>
        {
            listed |= resource.TenantId is not null;
            return resource.Capability is null && (resource.TenantId is not null || !listed || resource.DatabaseIdentifier == first);
        });

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope with { DatabaseId = first }, new TenantOverviewRequest(), Token);

        overview.VolumesWithheld.Select(static x => (string.Join(" and ", x.Databases), x.Reason)).Should().Equal((first, WritePolicyRefusal), (second, StorePolicyRefusal));

        TenantRow acme = overview.Rows.Single(static x => x.TenantId == "acme");
        acme.ReadProblem.Should().StartWith("could not be read", "the premise: its projections were read, and the host is unreachable");
        acme.Documents.Should().Be(TenantCell.Dash(WritePolicyRefusal));
        acme.LastEvent.Should().Be(acme.Documents);
        overview.Rows.Where(static x => x.TenantId != "acme").Should().HaveCount(2).And.OnlyContain(static x => x.Documents == TenantCell.Dash(StorePolicyRefusal));
    }

    /// <summary>Ids that are placed in no database, or no row at all: the note is about the database the visitor selected.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task With_no_row_in_a_database_the_note_is_about_the_selected_one(bool unplaced)
    {
        await using Harness harness = Harness.CreateStatic(known: unplaced ? ["acme", "globex"] : null);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest { Filter = unplaced ? null : "nobody" }, Token);

        overview.Rows.Should().HaveCount(unplaced ? 2 : 0);
        TenantVolumesWithheld withheld = overview.VolumesWithheld.Should().ContainSingle().Subject;
        withheld.Reason.Should().Be(Withheld("the capability is off"));
        withheld.Databases.Should().BeEmpty();
    }

    [Fact]
    public async Task Through_the_gate_a_read_is_attempted_for_the_pages_database()
    {
        await using Harness harness = Harness.Create(Conjoined, known: ["acme"], activity: true);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        overview.VolumesWithheld.Should().BeEmpty();
        overview.Rows.Should().ContainSingle().Which.ReadProblem.Should().StartWith("could not be read",
            "the host is unreachable, which proves the statement was attempted - and its words are the host-failure words");
    }

    [Fact]
    public async Task A_database_one_tenant_owns_still_reads_its_projections_below_the_gate()
    {
        await using Harness harness = Harness.CreateStatic(known: null);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        overview.VolumesWithheld.Should().NotBeEmpty();
        overview.Rows.Single(static x => x.TenantId == "acme").ReadProblem.Should().NotBeNull(
            "the row's own policy decides projections, so a read was attempted though the volumes are withheld");
        overview.Rows.Where(static x => x.Placement == TenantPlacement.SharedTables).Should().OnlyContain(static x => x.ReadProblem == null);
    }

    // -------------------------------------------------------------------------------------------------
    // Hard rule 5: a read of the volumes that fails is audited, for the visitor who was admitted to it
    // -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_read_of_the_volumes_that_fails_is_one_failed_entry_however_often_the_page_asks()
    {
        await using Harness harness = Harness.Create(Conjoined, known: ["acme", "globex"], activity: true);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);
        TenantOverview again = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        again.Rows.Should().OnlyContain(static x => x.ReadProblem != null, "the page asked again, and the read failed again");

        StudioActionLogEntry failed = harness.Ring.Should().ContainSingle("the same outcome adds no entry").Subject;
        failed.Outcome.Should().Be(StudioActionOutcome.Failed);
        failed.Action.Should().Be(TenantOverviewService.AuditAction);
        failed.Target.Should().Be(TenantOverviewService.AuditTarget);
        failed.Capability.Should().Be(nameof(StudioCapability.ViewDatabaseActivity));
        failed.DatabaseScope()!.DatabaseId.Should().Be(overview.Rows[0].DatabaseId);
        failed.DatabaseScope()!.TenantId.Should().BeNull("the volumes are the database's as a whole");
        failed.Message.Should().Be("Tenant volumes " + overview.Rows[0].ReadProblem, "the entry says what the rows say")
            .And.NotContain("scope2-a", "a driver's own words are never said");
        harness.Logs.Entries.Should().NotContain(static x => x.EventId.Id == 9265, "nothing was read");
    }

    /// <summary>The budget is spent on the first of two databases, so the second is not read in time: a failure of its own, in its own database's entry.</summary>
    [Fact]
    public async Task A_database_not_read_in_time_is_a_failed_entry_of_its_own()
    {
        using SilentServer server = SilentServer.Start(Token);

        await using Harness harness = Harness.CreateStatic(
            known: null,
            first: server.Connection("silent-a"),
            second: server.Connection("silent-b"),
            activity: true,
            budget: TimeSpan.FromMilliseconds(300));

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        overview.Rows.Should().Contain(static x => x.ReadProblem == "not read in time");
        harness.Ring.Should().OnlyContain(static x => x.Outcome == StudioActionOutcome.Failed);
        harness.Ring.Select(static x => (x.DatabaseScope()!.DatabaseId, x.Message)).Should().BeEquivalentTo(
            overview.Rows.Select(static x => (x.DatabaseId, "Tenant volumes " + x.ReadProblem)).Distinct());
    }

    /// <summary>acme's database is acme's alone, so its projections are read below the gate, and that read fails here: it is not the volumes', and is nobody's audited read.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Below_the_activity_gate_a_read_that_fails_is_not_audited(bool capability)
    {
        await using Harness harness = Harness.CreateStatic(known: null, policies: true, activity: capability);
        harness.Policies.Allow(static resource => resource.Capability is null);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        overview.VolumesWithheld.Should().NotBeEmpty();
        overview.Rows.Single(static x => x.TenantId == "acme").ReadProblem.Should().NotBeNull("the premise: a read was attempted, and failed");
        harness.Ring.Should().BeEmpty();
    }

    // -------------------------------------------------------------------------------------------------
    // 1.2-SCOPE-2-FU
    // -------------------------------------------------------------------------------------------------

    /// <summary>
    /// F1: a host that accepts the connection and never answers. The budget (here 300 ms) is spent while the first database's connection
    /// waits out its startup <c>Timeout</c> (1 s) - Npgsql's open does not honour the token during startup - and the footer's read then
    /// meets a spent token: the page is given "not read in time", not an exception the page would swallow into a blank.
    /// </summary>
    [Fact]
    public async Task A_spent_budget_gives_not_read_in_time_and_never_an_exception()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using CancellationTokenSource accepting = new();
        List<System.Net.Sockets.TcpClient> held = [];
        _ = Task.Run(async () =>
        {
            try
            {
                while (!accepting.IsCancellationRequested)
                {
                    held.Add(await listener.AcceptTcpClientAsync(accepting.Token));
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, Token);

        string silent = $"Host=127.0.0.1;Port={((System.Net.IPEndPoint) listener.LocalEndpoint).Port};Database=silent;Username=u;Password=p;Timeout=1;Pooling=false";

        await using Harness harness = Harness.Create(
            static options =>
            {
                options.Schema.For<TenantedNote>().MultiTenanted();
                options.Schema.For<PlainNote>();
            },
            known: ["acme"],
            activity: true,
            connection: silent,
            budget: TimeSpan.FromMilliseconds(300));

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        await accepting.CancelAsync();
        listener.Stop();
        foreach (System.Net.Sockets.TcpClient client in held)
        {
            client.Dispose();
        }

        overview.Rows.Should().ContainSingle().Which.ReadProblem.Should().NotBeNull("the one database could not be read");
        overview.Shared.Should().NotBeNull();
        overview.Shared!.Documents.Text.Should().Be("not read in time");
        overview.Shared.Collections.Should().Be(1);
    }

    // -------------------------------------------------------------------------------------------------
    // Task rcz3: whose a collection that is not tenanted is depends on the database it is in
    // -------------------------------------------------------------------------------------------------

    /// <summary>
    /// A store of several databases has no footer, and the figure does not move with the database the visitor selected. The hosts here accept and never answer, with a 300 ms budget, so a footer that
    /// was read is "not read in time" (a footer that fails any other way is null): the footer is the one thing this proves was never attempted.
    /// </summary>
    [Fact]
    public async Task A_store_of_several_databases_has_no_footer_whichever_database_is_selected()
    {
        using SilentServer server = SilentServer.Start(Token);

        await using Harness harness = Harness.CreateStatic(
            known: null,
            after: static options => options.Schema.For<PlainNote>(),
            first: server.Connection("silent-a"),
            second: server.Connection("silent-b"),
            activity: true,
            budget: TimeSpan.FromMilliseconds(300));

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);
        string[] databases = [.. overview.Rows.Select(static x => x.DatabaseId).Distinct(StringComparer.OrdinalIgnoreCase)];
        databases.Should().HaveCount(2);

        overview.Shared.Should().BeNull("an untenanted collection is shared by every tenant only where there is one database");

        foreach (string database in databases)
        {
            TenantOverview selected = await harness.Service.GetAsync(new StudioScope("default", database, null), new TenantOverviewRequest(), Token);
            selected.Shared.Should().BeNull("the figure never changes with the selected database: " + database);
        }
    }

    /// <summary>The control: one database, where every tenant does share an untenanted collection, keeps its footer and does not say where the others are counted.</summary>
    [Fact]
    public async Task A_store_of_one_database_keeps_its_footer_and_never_says_where_untenanted_collections_are_counted()
    {
        using SilentServer server = SilentServer.Start(Token);

        await using Harness harness = Harness.Create(
            static options =>
            {
                options.Schema.For<TenantedNote>().MultiTenanted();
                options.Schema.For<PlainNote>();
            },
            known: ["acme", "globex"],
            activity: true,
            connection: server.Connection("silent"),
            budget: TimeSpan.FromMilliseconds(300));

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        overview.Shared.Should().NotBeNull("the footer is a store with one database's");
        overview.Shared!.Collections.Should().Be(1);
        overview.UntenantedNotCounted.Should().BeFalse("the footer counts them");
    }

    /// <summary>
    /// A database that is not one tenant's alone holds collections that are not tenanted that no row and no footer counts: the page says so, from configuration alone, so below the activity gate nothing is attempted for
    /// that database (a read of an unreachable host would show as the row's problem), and a page of only a database that is one tenant's alone, or a store with no such collection, says nothing.
    /// </summary>
    [Fact]
    public async Task A_database_that_is_not_one_tenants_alone_says_where_its_untenanted_collections_are_counted_with_nothing_read_for_it()
    {
        await using Harness harness = Harness.CreateStatic(known: null, after: static options => options.Schema.For<PlainNote>());

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        overview.UntenantedNotCounted.Should().BeTrue();
        overview.Shared.Should().BeNull();
        overview.Rows.Where(static x => x.Placement == TenantPlacement.SharedTables).Should().OnlyContain(static x => x.ReadProblem == null,
            "below the gate no statement is attempted for a database that is not one tenant's alone, so the sentence cost no read");

        TenantOverview onlyAcme = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest { Filter = "acme" }, Token);
        onlyAcme.Rows.Should().ContainSingle().Which.Placement.Should().Be(TenantPlacement.OwnDatabase);
        onlyAcme.UntenantedNotCounted.Should().BeFalse("the page holds only a database that is one tenant's alone, whose row counts them");
    }

    [Fact]
    public async Task With_no_collection_that_is_not_tenanted_the_sentence_has_nothing_to_say()
    {
        await using Harness harness = Harness.CreateStatic(known: null);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        overview.Rows.Should().Contain(static x => x.Placement == TenantPlacement.SharedTables);
        overview.UntenantedNotCounted.Should().BeFalse();
    }

    /// <summary>
    /// A soft-deleted collection that is not tenanted, counted whole in an exclusive row, makes the page say its estimates include soft-deleted documents; with none, or with no volumes read, it does not.
    /// </summary>
    [Fact]
    public async Task An_exclusive_row_counting_a_soft_deleted_untenanted_collection_says_the_estimates_include_soft_deleted_documents()
    {
        await using Harness soft = Harness.CreateStatic(known: null, after: static options => options.Schema.For<PlainNote>().SoftDeleted(), activity: true);
        await using Harness plain = Harness.CreateStatic(known: null, after: static options => options.Schema.For<PlainNote>(), activity: true);
        await using Harness gated = Harness.CreateStatic(known: null, after: static options => options.Schema.For<PlainNote>().SoftDeleted());

        TenantOverview withSoft = await soft.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);
        TenantOverview withPlain = await plain.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);
        TenantOverview withoutVolumes = await gated.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        withSoft.Rows.Should().Contain(static x => x.Placement == TenantPlacement.OwnDatabase);
        withSoft.Captions.Should().Contain("includes soft-deleted documents", "acme's database is acme's, so its soft-deleted untenanted collection is counted in its row");
        withPlain.Captions.Should().NotContain("includes soft-deleted documents");
        withoutVolumes.Captions.Should().BeEmpty("below the activity gate no estimate is shown");
    }

    /// <summary>A database that is one tenant's alone is the tenant's whole, so its row counts the collections that are not tenanted with the conjoined ones.</summary>
    [Fact]
    public async Task A_database_that_is_one_tenants_alone_counts_its_untenanted_collections_in_the_tenants_row()
    {
        await using Harness harness = Harness.CreateStatic(known: null, after: static options => options.Schema.For<PlainNote>());

        TenantOverviewService.Layout layout = ((TenantOverviewService) harness.Service).LayoutOf(harness.Store);

        layout.Documents.Should().ContainSingle("the conjoined collection");
        layout.Untenanted.Should().ContainSingle("the collection that is not tenanted");
        layout.WholeDatabase.Should().HaveCount(2);

        Dictionary<string, DocumentBrowseQueries.TableEstimate> estimates = new()
        {
            [DocumentBrowseQueries.Key(layout.Documents[0].Schema, layout.Documents[0].Table)] = new(100, 1),
            [DocumentBrowseQueries.Key(layout.Untenanted[0].Schema, layout.Untenanted[0].Table)] = new(20, 1),
        };

        TenantCell cell = TenantOverviewService.WholeDatabaseDocuments(layout, estimates);

        cell.Text.Should().Be("~120", "both collections are the tenant's, not the conjoined one alone");
        cell.Title.Should().Be("every row of this database");
    }

    /// <summary>F3: a duplicated KnownTenantIds entry is one row - two rows would share one @key and end the circuit.</summary>
    [Fact]
    public async Task A_duplicated_known_tenant_id_is_one_row()
    {
        await using Harness harness = Harness.Create(Conjoined, known: ["acme", "globex", "acme"]);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        overview.Rows.Select(static x => x.TenantId).Should().Equal("acme", "globex");
        overview.Rows.Select(static x => (x.DatabaseId, x.TenantId)).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task A_duplicated_known_tenant_id_on_a_store_with_several_databases_is_one_row()
    {
        await using Harness harness = Harness.CreateStatic(known: ["acme", "acme"]);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        overview.Rows.Select(static x => x.TenantId).Should().Equal("acme");
    }

    /// <summary>F5: the page enumerates nothing of its own - on a master-table shape, exactly the resolver's one BuildDatabases - and nor does the activity gate it asks of each database.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_page_read_makes_exactly_the_resolvers_one_enumeration(bool activity)
    {
        int builds = 0;

        await using Harness harness = Harness.CreateStatic(
            known: null,
            after: options =>
            {
                ObservedTenancy observed = ObservedTenancy.Over(options.Tenancy, masterTableShape: true);
                observed.OnBuildDatabases = () => Interlocked.Increment(ref builds);
                options.Tenancy = (ITenancy) (object) observed;
            },
            activity: activity);

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);

        (overview.VolumesWithheld.Count == 0).Should().Be(activity, "the premise");
        overview.Rows.Select(static x => x.TenantId).Should().BeEquivalentTo(["acme", "globex", "initech"]);
        builds.Should().Be(1, "the resolver's enumeration; tenant lists, placement and the other database's tenants are read from it");
    }

    /// <summary>F6: a tenant with no single-value partition has no claim to "0 rows" - they may be in a shared or default partition.</summary>
    [Fact]
    public void A_tenant_with_no_partition_in_any_table_reads_a_dash_and_one_with_an_empty_partition_reads_zero()
    {
        TenantCell none = TenantOverviewService.Cell([new(TenantOverviewService.Kind.NoPartition, 0, "app.docs")], "collections");

        none.Text.Should().Be("—");
        none.Title.Should().Be("its rows, if any, are in a shared or default partition");

        TenantOverviewService.Cell([new(TenantOverviewService.Kind.Count, 0, "app.docs")], "collections").Text.Should().Be("~0");
        TenantOverviewService.Cell(
                [new(TenantOverviewService.Kind.Count, 12, "app.docs"), new(TenantOverviewService.Kind.NoPartition, 0, "app.more")],
                "collections")
            .Text.Should().Be("~12");
    }

    /// <summary>F8: a database the policy refuses as a whole lists none of its tenants, though each would be allowed one by one.</summary>
    [Fact]
    public async Task A_database_the_policy_refuses_as_a_whole_lists_none_of_its_tenants()
    {
        await using Harness harness = Harness.CreateStatic(known: null, policies: true);

        // A static tenancy enumerates in hash order, so learn which database holds what before hiding one.
        TenantOverview open = await harness.Service.GetAsync(DefaultScope, new TenantOverviewRequest(), Token);
        string kept = open.Rows.Single(static x => x.TenantId == "acme").DatabaseId;
        string hidden = open.Rows.Single(static x => x.TenantId == "globex").DatabaseId;
        hidden.Should().NotBe(kept, "the premise");

        harness.Policies.Allow(resource => !string.Equals(resource.DatabaseIdentifier, hidden, StringComparison.Ordinal) || resource.TenantId is not null);
        int before = harness.Policies.Calls.Count;

        TenantOverview overview = await harness.Service.GetAsync(DefaultScope with { DatabaseId = kept }, new TenantOverviewRequest(), Token);

        overview.Rows.Select(static x => x.TenantId).Should().Equal(["acme"], "globex and initech live in the database the header's picker hides");
        harness.Policies.Calls.Skip(before).Count(x => x.Resource.TenantId is null && x.Resource.DatabaseIdentifier == hidden)
            .Should().Be(1, "asked once for that database");
        harness.Policies.Calls.Skip(before).Should().NotContain(
            x => x.Resource.TenantId == "globex" || x.Resource.TenantId == "initech",
            "none of its tenants is asked about, since none is listed");
    }

    // -------------------------------------------------------------------------------------------------
    // T8: a tenant's projections in one cell
    // -------------------------------------------------------------------------------------------------

    [Fact]
    public void The_projections_cell_says_none_yet_caught_up_behind_with_the_worst_shard_or_failed()
    {
        TenantOverviewService.ProgressCell(tableExists: false, [], 100).Text.Should().Be("no progress yet");
        TenantOverviewService.ProgressCell(tableExists: true, [], 100).Text.Should().Be("no progress yet");

        TenantOverviewService.ProgressCell(true, [new DataStudio.Marten.Internal.Sql.ProgressionRow("Orders:All:acme", 100)], 100).Text.Should().Be("caught up");

        TenantOverviewService.ProgressCell(
                true,
                [new DataStudio.Marten.Internal.Sql.ProgressionRow("Orders:All:acme", 100), new DataStudio.Marten.Internal.Sql.ProgressionRow("Totals:All:acme", 40)],
                1_340)
            .Text.Should().Be("1,300 behind (Totals:All:acme)", "the worst of the tenant's shards, against its own high-water mark");

        TenantOverviewService.ProgressCell(
                true,
                [new DataStudio.Marten.Internal.Sql.ProgressionRow("Orders:All:acme", 100, FailureCategory: "Apply"), new DataStudio.Marten.Internal.Sql.ProgressionRow("Totals:All:acme", 100)],
                100)
            .Text.Should().Be("1 failed");

        TenantOverviewService.ProgressCell(true, [new DataStudio.Marten.Internal.Sql.ProgressionRow("Orders:All:acme", 100)], null).Text.Should().Be("no high-water mark yet");
    }

    // -------------------------------------------------------------------------------------------------

    private static void Conjoined(StoreOptions options) => options.Schema.For<TenantedNote>().MultiTenanted();

    public sealed class PlainNote
    {
        public Guid Id { get; set; }
    }

    public sealed class TenantedNote
    {
        public Guid Id { get; set; }
    }

    /// <summary>A host that accepts every connection and never answers, so a statement against it is never answered and the budget is what ends a read.</summary>
    private sealed class SilentServer : IDisposable
    {
        private readonly System.Net.Sockets.TcpListener listener = new(System.Net.IPAddress.Loopback, 0);
        private readonly CancellationTokenSource accepting = new();
        private readonly List<System.Net.Sockets.TcpClient> held = [];

        public static SilentServer Start(CancellationToken cancellationToken)
        {
            SilentServer server = new();
            server.listener.Start();
            _ = Task.Run(server.AcceptAsync, cancellationToken);
            return server;
        }

        public string Connection(string database) =>
            $"Host=127.0.0.1;Port={((System.Net.IPEndPoint) listener.LocalEndpoint).Port};Database={database};Username=u;Password=p;Timeout=1;Pooling=false";

        private async Task AcceptAsync()
        {
            try
            {
                while (!accepting.IsCancellationRequested)
                {
                    System.Net.Sockets.TcpClient client = await listener.AcceptTcpClientAsync(accepting.Token);
                    lock (held)
                    {
                        held.Add(client);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        public void Dispose()
        {
            accepting.Cancel();
            listener.Stop();

            lock (held)
            {
                foreach (System.Net.Sockets.TcpClient client in held)
                {
                    client.Dispose();
                }
            }

            accepting.Dispose();
        }
    }

    private sealed class Harness : IAsyncDisposable
    {
        private readonly ServiceProvider provider;
        private readonly IServiceScope scope;

        private Harness(ServiceProvider provider, TestStoreAuthorizationService policies, CapturingLoggerProvider logs)
        {
            this.provider = provider;
            scope = provider.CreateScope();
            Policies = policies;
            Logs = logs;
        }

        public TestStoreAuthorizationService Policies { get; }

        public CapturingLoggerProvider Logs { get; }

        public IReadOnlyList<StudioActionLogEntry> Ring => provider.GetRequiredService<StudioActionLogService>().GetLatest();

        public ITenantOverviewService Service => scope.ServiceProvider.GetRequiredService<ITenantOverviewService>();

        public IDocumentStore Store => scope.ServiceProvider.GetRequiredService<IDocumentStore>();

        /// <summary>One single-database store.</summary>
        public static Harness Create(
            Action<StoreOptions> configure,
            bool policies = false,
            string[]? known = null,
            bool discover = true,
            bool activity = false,
            string? connection = null,
            TimeSpan? budget = null,
            bool readOnly = false,
            string? writePolicy = WritePolicy) =>
            Build(
                options =>
                {
                    options.Connection(connection ?? FirstConnection);
                    options.DatabaseSchemaName = "scope2";
                    configure(options);
                },
                policies,
                known,
                discover,
                activity,
                budget,
                readOnly,
                writePolicy);

        /// <summary>A static two-database store whose first database lists no tenant (so its tenant columns are read, and it is never connected to) and whose second lists globex.</summary>
        public static Harness CreateFirstFailingSecondListing() =>
            Build(
                options =>
                {
                    options.DatabaseSchemaName = "scope2";
                    options.MultiTenantedDatabases(tenancy =>
                    {
                        tenancy.AddMultipleTenantDatabase(FirstConnection, "tenants-a");
                        tenancy.AddMultipleTenantDatabase(SecondConnection, "tenants-b").ForTenants("globex");
                    });
                    Conjoined(options);
                },
                policies: false,
                known: null,
                discover: true,
                activity: false,
                budget: null);

        /// <summary>A static two-database store: acme alone in the first, globex and initech together in the second.</summary>
        public static Harness CreateStatic(
            string[]? known,
            bool policies = false,
            Action<StoreOptions>? after = null,
            string? first = null,
            string? second = null,
            bool activity = false,
            TimeSpan? budget = null) =>
            Build(
                options =>
                {
                    options.DatabaseSchemaName = "scope2";
                    options.MultiTenantedDatabases(tenancy =>
                    {
                        tenancy.AddMultipleTenantDatabase(first ?? FirstConnection, "tenants-a").ForTenants("acme");
                        tenancy.AddMultipleTenantDatabase(second ?? SecondConnection, "tenants-b").ForTenants("globex", "initech");
                    });
                    Conjoined(options);
                    after?.Invoke(options);
                },
                policies,
                known,
                discover: true,
                activity,
                budget);

        private static Harness Build(Action<StoreOptions> configure, bool policies, string[]? known, bool discover, bool activity, TimeSpan? budget, bool readOnly = false, string? writePolicy = WritePolicy)
        {
            var users = new TestAuthenticationStateProvider();
            users.SignIn("tester");

            var authorization = new TestStoreAuthorizationService();
            CapturingLoggerProvider logs = new();

            var services = new ServiceCollection();
            services.AddLogging(builder =>
            {
                builder.SetMinimumLevel(LogLevel.Information);
                builder.AddProvider(logs);
            });
            services.AddMarten(configure);
            services.AddDataStudio().AddMarten(options =>
            {
                options.QueryTimeout = TimeSpan.FromSeconds(2);
                options.DiscoverTenantIds = discover;
                options.ReadOnly = readOnly;

                foreach (string id in known ?? [])
                {
                    options.KnownTenantIds.Add(id);
                }

                if (policies)
                {
                    options.StoreAuthorizationPolicy = StorePolicy;
                    options.WriteAuthorizationPolicy = writePolicy;
                }

                if (activity)
                {
                    options.Capabilities = new MartenCapabilities { ViewDatabaseActivity = true };
                }
            });

            services.AddSingleton<IAuthorizationService>(authorization);
            services.AddScoped<AuthenticationStateProvider>(_ => users);

            if (budget is { } spend)
            {
                services.AddScoped<ITenantOverviewService>(sp => ActivatorUtilities.CreateInstance<TenantOverviewService>(sp, spend));
            }

            return new Harness(services.BuildServiceProvider(), authorization, logs);
        }

        public async ValueTask DisposeAsync()
        {
            scope.Dispose();
            await provider.DisposeAsync();
        }
    }
}
