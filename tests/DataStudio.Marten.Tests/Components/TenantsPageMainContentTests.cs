using AngleSharp.Dom;

using Bunit;

using DataStudio.Marten.Tests.Database;
using DataStudio.Marten.Tests.Support;
using DataStudio.StoreKit.Components.Pages;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// D55 rule 1 on the Tenants page: every settled state has exactly one <c>data-ms-main</c> - the content, or the empty state, refusal, notice or error that stands in for it - and the
/// loading line has none. A notice above rows (the failure of one database, the cut list, the policy) is a notice and never the marked element.
/// </summary>
public class TenantsPageMainContentTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    private static async Task<StudioComponentContext> StartAsync(TenantOverview overview, bool ready = true, Exception? failure = null)
    {
        FakeTenantOverviewService data = new() { Answer = (_, _) => overview, Failure = failure };
        StudioComponentContext context = new(services => services.AddSingleton<DataStudio.StoreKit.Services.Tenants.ITenantOverviewService>(data));

        if (ready)
        {
            await context.ReadyAsync();
        }

        return context;
    }

    private static IElement TheMain(IRenderedComponent<Tenants> page) =>
        page.FindAll("[data-ms-main]").Should().ContainSingle("a settled state has exactly one main content").Subject;

    [Fact]
    public async Task Loading_has_no_main_content()
    {
        await using StudioComponentContext context = await StartAsync(new TenantOverview());

        string html = await DatabasePagePrerenderTests.StaticAsync<Tenants>(context);

        html.Should().Contain("Loading tenants").And.NotContain("data-ms-main");
    }

    [Fact]
    public async Task No_store_selected_is_the_empty_state_and_the_main_content()
    {
        await using StudioComponentContext context = await StartAsync(new TenantOverview(), ready: false);

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.FindAll(".ms-empty").Should().ContainSingle());
        TheMain(page).ClassList.Should().Contain("ms-empty");
        TheMain(page).TextContent.Should().Contain("No store selected");
    }

    [Fact]
    public async Task A_load_error_is_the_main_content()
    {
        await using StudioComponentContext context = await StartAsync(new TenantOverview(), failure: new InvalidOperationException("boom"));

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.FindAll(".ms-error-alert").Should().ContainSingle());
        TheMain(page).QuerySelector(".ms-error-alert").Should().NotBeNull("the error stands in for the content");
    }

    [Fact]
    public async Task A_refusal_keeps_the_marker_of_the_not_authorized_frame_and_an_unavailable_scope_is_an_error_that_is_the_main_content()
    {
        await using (StudioComponentContext refused = await StartAsync(TenantOverview.Refused(TenantOverviewRefusal.StorePolicy, "no")))
        {
            IRenderedComponent<Tenants> page = refused.Render<Tenants>();
            page.WaitForAssertion(() => page.Find(".ms-empty-title").TextContent.Should().Be("Not authorized"));
            TheMain(page).ClassList.Should().Contain("ms-empty");
        }

        await using StudioComponentContext unavailable = await StartAsync(TenantOverview.Refused(TenantOverviewRefusal.Unavailable, "Store ghost is not registered."));
        IRenderedComponent<Tenants> unavailablePage = unavailable.Render<Tenants>();
        unavailablePage.WaitForAssertion(() => unavailablePage.FindAll(".ms-error-alert").Should().ContainSingle());
        TheMain(unavailablePage).QuerySelector(".ms-error-alert").Should().NotBeNull();
    }

    [Fact]
    public async Task A_store_that_keeps_no_tenants_is_the_empty_state_and_the_main_content()
    {
        await using StudioComponentContext context = await StartAsync(new TenantOverview { KeepsNoTenants = true });

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.FindAll(".ms-tenants-none").Should().ContainSingle());
        TheMain(page).ClassList.Should().Contain("ms-tenants-none");
    }

    [Theory]
    [InlineData("unavailable", "ms-tenants-unavailable")]
    [InlineData("nothing yet", "ms-tenants-nothing-yet")]
    [InlineData("failed", "ms-tenants-failed")]
    public async Task An_empty_list_notice_with_no_row_stands_in_for_the_content_and_is_the_main_content(string state, string cssClass)
    {
        await using StudioComponentContext context = await StartAsync(new TenantOverview
        {
            ListUnavailable = state == "unavailable",
            ListNothingYet = state == "nothing yet",
            ListFailed = state == "failed",
        });

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.FindAll("." + cssClass).Should().ContainSingle());
        TheMain(page).ClassList.Should().Contain(cssClass);
        page.FindAll("table").Should().BeEmpty();
    }

    [Fact]
    public async Task A_failure_above_rows_is_a_notice_and_the_table_is_the_main_content()
    {
        await using StudioComponentContext context = await StartAsync(new TenantOverview { ListFailed = true, Rows = [FakeTenantOverviewService.Row("globex", "db-b")] });

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());
        TheMain(page).QuerySelector("table.ms-tenants-table").Should().NotBeNull("the table is the one main content");
        page.Find(".ms-tenants-failed").HasAttribute("data-ms-main").Should().BeFalse("above rows the failure is a notice");
    }

    [Fact]
    public async Task A_cut_list_paragraph_is_never_the_main_content()
    {
        await using StudioComponentContext context = await StartAsync(new TenantOverview { ListTruncated = true, Rows = [FakeTenantOverviewService.Row("acme")] });

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());
        TheMain(page).QuerySelector("table.ms-tenants-table").Should().NotBeNull();
        page.Find(".ms-tenants-truncated").HasAttribute("data-ms-main").Should().BeFalse();
    }

    [Fact]
    public async Task Under_a_policy_with_no_row_the_empty_sentence_is_the_main_content_and_the_policy_note_is_not()
    {
        await using StudioComponentContext context = await StartAsync(new TenantOverview { UnderPolicy = true });

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.FindAll(".ms-tenants-empty").Should().ContainSingle());
        TheMain(page).ClassList.Should().Contain("ms-tenants-empty");
        page.Find(".ms-tenants-policy").HasAttribute("data-ms-main").Should().BeFalse();
    }

    [Fact]
    public async Task Rows_are_the_main_content_with_no_other_marker()
    {
        await using StudioComponentContext context = await StartAsync(new TenantOverview { Rows = [FakeTenantOverviewService.Row("acme")] });

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());
        TheMain(page).QuerySelector("table.ms-tenants-table").Should().NotBeNull();
    }
}
