using DataStudio.Database.Services;
using DataStudio.Postgres;
using DataStudio.Postgres.Services.Diagnostics;
using DataStudio.Postgres.Services.Health;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Marten.Tests.Health;

/// <summary>
/// The studio's indexes section for one visitor (packet 760-IX, REVIEW-760-IX), over the health harness's real container: the Health
/// page's gate for the whole database decides whether it is shown at all, a scope the store policy refuses is nothing, and a
/// visitor who passes takes the one cached regular sweep the Health report shares - never a second.
/// </summary>
public class VisitorIndexInventoryServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static HealthHarness Harness() =>
        HealthHarness.Create(studio: static options => options.KnownTenantIds.Add("acme"), policies: true);

    private static IVisitorIndexInventory Inventory(HealthHarness harness) => harness.Circuit.GetRequiredService<IVisitorIndexInventory>();

    [Fact]
    public async Task A_visitor_short_of_the_health_pages_database_wide_gate_gets_the_pages_sentence_and_starts_no_sweep()
    {
        await using HealthHarness harness = Harness();

        // The store policy lets this visitor see the tenant, and not the database as a whole (TenantId = null).
        harness.Policies.Allow(static resource => resource.Capability is null && resource.TenantId == "acme");
        StudioScope tenantScope = harness.Scope with { TenantId = "acme" };

        VisitorIndexesView view = await Inventory(harness).GetAsync(tenantScope, Token);

        view.Section.Should().BeNull("the section is the Health page's, at the gate for the whole database");
        view.Withheld.Should().NotBeNullOrWhiteSpace();
        view.GatedSchemas.Should().BeNull();
        harness.Script.Runs.Should().NotContainKey("T90", "a visitor the gate refuses starts no sweep and reads nothing");

        string? pagesSentence = (await harness.Health.GetReportAsync(tenantScope, HealthReportRequest.Regular, Token)).CostWithheld;

        view.Withheld.Should().Be(pagesSentence, "it is the Health page's own sentence for the same gate");
    }

    [Fact]
    public async Task A_scope_the_store_policy_refuses_is_nothing_at_all_and_starts_no_sweep()
    {
        await using HealthHarness harness = Harness();
        harness.Policies.DenyEverything();

        VisitorIndexesView view = await Inventory(harness).GetAsync(harness.Scope, Token);

        view.Should().Be(VisitorIndexesView.None, "the Health report refused the same scope first, and the download is that refusal");
        harness.Script.Runs.Should().NotContainKey("T90");
    }

    [Fact]
    public async Task A_visitor_through_the_gate_takes_the_one_cached_regular_sweep_and_starts_no_second()
    {
        await using HealthHarness harness = Harness();

        VisitorIndexesView first = await Inventory(harness).GetAsync(harness.Scope, Token);

        first.Withheld.Should().BeNull();
        first.GatedSchemas.Should().BeNull();
        first.Section.Should().NotBeNull();
        first.Section!.Outcome.Should().Be(PostgresReadOutcome.Unavailable, "the harness's sweep kept no index read");
        first.Section.Reason.Should().Be(IndexInventory.NotReadNote);
        harness.Script.Runs["T90"].Should().Be(1, "the one sweep ran once");

        await Inventory(harness).GetAsync(harness.Scope, Token);
        await harness.Health.GetReportAsync(harness.Scope, HealthReportRequest.Regular, Token);

        harness.Script.Runs["T90"].Should().Be(1, "the download and the Health report share the cached sweep: no second one is started");
    }
}
