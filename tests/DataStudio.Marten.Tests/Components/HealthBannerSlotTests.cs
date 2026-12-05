using Bunit;

using DataStudio.Database.Services;
using DataStudio.Marten.Components.Slots;
using DataStudio.Marten.Tests.Health;
using DataStudio.Postgres.Services.Health;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// The health banner slot reads for the scope it is given: another scope's findings are never drawn under this one's, a read that a newer one superseded is dropped whichever finishes last, and the page that
/// hosts it is told only when what was read for a scope arrives or changes - so a poll that finds the same renders the slot alone (3.0, REVIEW-3C findings 1 and 2).
/// </summary>
public class HealthBannerSlotTests
{
    private static readonly StudioScope ScopeA = new("default", "db.a", null);
    private static readonly StudioScope ScopeB = new("default", "db.b", null);

    private static HealthReportFinding Cached(string code, string title) =>
        new(
            FakeHealthService.Finding(code, HealthSeverity.Warning, title, HealthArea.Events),
            [],
            "default|x|" + code,
            "https://example.invalid/docs/health/" + code.ToLowerInvariant(),
            RemedyAvailable: true,
            HostRuns: null);

    private IRenderedComponent<HealthBanner> Banner(StudioComponentContext context, StudioScope scope, List<IReadOnlyList<(string Code, string Title, string? Subject)>> told, long refresh = 0) =>
        context.Render<HealthBanner>(p => p
            .Add(x => x.StoreKey, scope.StoreKey)
            .Add(x => x.DatabaseId, scope.DatabaseId)
            .Add(x => x.TenantId, scope.TenantId)
            .Add(x => x.Codes, ["E05", "D02"])
            .Add(x => x.Layout, StoreHealthBannerSlot.EventTypes)
            .Add(x => x.Refresh, refresh)
            .Add(x => x.OnFindings, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<IReadOnlyList<(string Code, string Title, string? Subject)>>(this, found => told.Add(found))));

    [Fact]
    public async Task Another_scopes_findings_are_not_drawn_under_the_new_scope_while_its_read_is_out()
    {
        await using StudioComponentContext context = new();
        TaskCompletionSource<IReadOnlyList<HealthReportFinding>> gate = new();
        context.Health.CachedReadOverride = (scope, _, _) => scope == ScopeA
            ? Task.FromResult<IReadOnlyList<HealthReportFinding>>([Cached("E05", "A's finding")])
            : gate.Task;
        List<IReadOnlyList<(string Code, string Title, string? Subject)>> told = [];

        IRenderedComponent<HealthBanner> cut = Banner(context, ScopeA, told);
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("A's finding"));

        cut.Render(p => p.Add(x => x.DatabaseId, ScopeB.DatabaseId));

        cut.Markup.Should().NotContain("A's finding", "the previous database's findings go before the new read starts");

        gate.SetResult([Cached("D02", "B's finding")]);

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("B's finding"));
        told.Select(static x => string.Join(",", x.Select(static y => y.Code))).Should().Equal("E05", "D02");
    }

    [Fact]
    public async Task A_read_a_newer_one_superseded_is_dropped_whichever_finishes_last()
    {
        await using StudioComponentContext context = new();
        TaskCompletionSource<IReadOnlyList<HealthReportFinding>> slowA = new();
        context.Health.CachedReadOverride = (scope, _, _) => scope == ScopeA
            ? slowA.Task
            : Task.FromResult<IReadOnlyList<HealthReportFinding>>([Cached("D02", "B's finding")]);
        List<IReadOnlyList<(string Code, string Title, string? Subject)>> told = [];

        IRenderedComponent<HealthBanner> cut = Banner(context, ScopeA, told);
        cut.Render(p => p.Add(x => x.DatabaseId, ScopeB.DatabaseId));
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("B's finding"));

        slowA.SetResult([Cached("E05", "A's finding")]);
        cut.Render();

        cut.Markup.Should().Contain("B's finding").And.NotContain("A's finding");
        told.Should().ContainSingle().Which.Select(static x => x.Code).Should().Equal("D02");
    }

    [Fact]
    public async Task A_re_read_that_finds_the_same_does_not_tell_the_page_again()
    {
        await using StudioComponentContext context = new();
        context.Health.WithFindings(FakeHealthService.Finding("E05", HealthSeverity.Warning, "Same", HealthArea.Events));
        List<IReadOnlyList<(string Code, string Title, string? Subject)>> told = [];

        IRenderedComponent<HealthBanner> cut = Banner(context, ScopeA, told);
        cut.WaitForAssertion(() => told.Should().HaveCount(1));

        cut.Render(p => p.Add(x => x.Refresh, 1L));
        cut.Render(p => p.Add(x => x.Refresh, 2L));

        context.Health.CachedReads.Should().HaveCount(3, "each tick re-reads the cache");
        told.Should().HaveCount(1, "and the page is told once");

        context.Health.WithFindings();
        cut.Render(p => p.Add(x => x.Refresh, 3L));

        cut.WaitForAssertion(() => told.Should().HaveCount(2));
        told[1].Should().BeEmpty("a changed answer is told, even when it is none");
    }

    [Fact]
    public async Task A_later_sweep_that_finds_the_same_codes_about_other_subjects_tells_the_page()
    {
        await using StudioComponentContext context = new();
        context.Health.WithFindings(FakeHealthService.Finding("D02", HealthSeverity.Warning, "Same", HealthArea.Daemon) with { Subject = "Orders:All" });
        List<IReadOnlyList<(string Code, string Title, string? Subject)>> told = [];

        IRenderedComponent<HealthBanner> cut = Banner(context, ScopeA, told);
        cut.WaitForAssertion(() => told.Should().HaveCount(1));

        cut.Render(p => p.Add(x => x.Refresh, 1L));
        told.Should().HaveCount(1, "the same code about the same subject is not told again");

        context.Health.WithFindings(FakeHealthService.Finding("D02", HealthSeverity.Warning, "Same", HealthArea.Daemon) with { Subject = "Invoices:All" });
        cut.Render(p => p.Add(x => x.Refresh, 2L));

        cut.WaitForAssertion(() => told.Should().HaveCount(2));
        told[1].Should().ContainSingle().Which.Subject.Should().Be("Invoices:All", "the rebuild dialog's warnings follow the subject, not only the code");
    }
}
