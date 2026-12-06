using Bunit;

using DataStudio.Marten.Services;
using DataStudio.Marten.Tests.Components;

using Microsoft.Extensions.DependencyInjection;

using ParkedPage = DataStudio.StoreKit.Components.Pages.Projections.ParkedIdentities;
using ProjectionsPage = DataStudio.StoreKit.Components.Pages.Projections.Projections;
using DeadLettersPage = DataStudio.StoreKit.Components.Pages.Events.DeadLetters;

namespace DataStudio.Marten.Tests.Projections;

/// <summary>
/// Task x6sz: Marten 10's parked identities on the projections page and on a page of their own. A projection that parks keeps running, so the badge is the only place its
/// operator sees that some streams stopped being projected; the page lists them as text and changes nothing.
/// </summary>
public class ParkedIdentitiesPageTests
{
    private static async Task<StudioComponentContext> NewContextAsync()
    {
        var context = new StudioComponentContext();
        await context.ReadyAsync();
        return context;
    }

    private static void Open(StudioComponentContext context, string query) =>
        context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("marten/projections/parked" + query);

    // ---- The badge on the projections page ----

    [Fact]
    public async Task A_projection_and_a_shard_with_parked_identities_carry_a_warning_badge_that_opens_the_list()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ProjectionData.WithProjection("DailySales").WithProjection("Quiet");
        context.ParkedData.WithCounts(new ParkedCount("DailySales", "All", 3));

        IRenderedComponent<ProjectionsPage> page = context.Render<ProjectionsPage>();

        page.WaitForAssertion(() => page.FindAll(".ms-parked-badge").Count.Should().Be(2), TimeSpan.FromSeconds(5));

        var projectionBadge = page.Find("#projection-DailySales .ms-parked-badge");
        projectionBadge.TextContent.Trim().Should().Be("3 parked");
        projectionBadge.ClassList.Should().Contain("ms-chip-warning");
        projectionBadge.GetAttribute("href").Should().StartWith("marten/projections/parked?projection=DailySales");
        projectionBadge.GetAttribute("title").Should().Be(MartenStoreText.Instance.ParkedBadgeTitle("3"));

        var shardBadge = page.Find("[data-shard='DailySales:All'] .ms-parked-badge");
        shardBadge.TextContent.Trim().Should().Be("3 parked");
        shardBadge.GetAttribute("href").Should().Contain("projection=DailySales").And.Contain("shard=All");
    }

    [Fact]
    public async Task A_projection_with_nothing_parked_draws_no_badge()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ProjectionData.WithProjection("Quiet");
        context.ParkedData.WithCounts(new ParkedCount("Other", "All", 1));

        IRenderedComponent<ProjectionsPage> page = context.Render<ProjectionsPage>();

        page.WaitForAssertion(() => page.FindAll("[data-shard='Quiet:All']").Should().ContainSingle(), TimeSpan.FromSeconds(5));
        page.FindAll(".ms-parked-badge").Should().BeEmpty("a count of zero draws nothing");
    }

    [Fact]
    public async Task A_store_that_does_not_park_draws_nothing_at_all()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ProjectionData.WithProjection("DailySales");

        IRenderedComponent<ProjectionsPage> page = context.Render<ProjectionsPage>();

        page.WaitForAssertion(() => page.FindAll("[data-shard='DailySales:All']").Should().ContainSingle(), TimeSpan.FromSeconds(5));
        page.FindAll(".ms-parked-badge, .ms-parked-not-created, .ms-parked-error").Should().BeEmpty();
    }

    [Fact]
    public async Task A_database_with_no_parked_table_says_so_once_on_the_page_and_not_on_every_row()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ProjectionData.WithProjection("DailySales").WithProjection("Orders");
        context.ParkedData.Counts = ParkedCounts.NotCreated;

        IRenderedComponent<ProjectionsPage> page = context.Render<ProjectionsPage>();

        page.WaitForAssertion(() => page.FindAll(".ms-parked-not-created").Should().ContainSingle(), TimeSpan.FromSeconds(5));
        page.Find(".ms-parked-not-created").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesNotCreated);
        page.FindAll(".ms-parked-badge").Should().BeEmpty();
    }

    [Fact]
    public async Task A_failed_count_is_said_and_never_hides_the_projections()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ProjectionData.WithProjection("DailySales");
        context.ParkedData.Counts = ParkedCounts.Failed(new EventDataError("permission denied for table mt_parked_identities", "42501", false));

        IRenderedComponent<ProjectionsPage> page = context.Render<ProjectionsPage>();

        page.WaitForAssertion(() => page.Find(".ms-parked-error").TextContent.Should().Contain("permission denied"), TimeSpan.FromSeconds(5));
        page.FindAll("[data-shard='DailySales:All']").Should().ContainSingle();
    }

    // ---- The parked identities page ----

    [Fact]
    public async Task The_page_lists_each_parked_identity_with_its_shard_tenant_and_exception()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ParkedData.Rows.Add(FakeParkedIdentityDataService.Row("id-1", tenantId: "acme"));
        context.ParkedData.Rows.Add(FakeParkedIdentityDataService.Row("id-2", projection: "Other"));
        Open(context, "?projection=DailySales");

        IRenderedComponent<ParkedPage> page = context.Render<ParkedPage>();

        page.WaitForAssertion(() => page.FindAll(".ms-parked-row").Should().ContainSingle(), TimeSpan.FromSeconds(5));
        string row = page.Find(".ms-parked-row").TextContent;
        row.Should().Contain("id-1").And.Contain("All").And.Contain("acme").And.Contain("#42").And.Contain("System.InvalidOperationException");
        page.Find(".ms-parked-intro").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesIntro);
        page.Find("div.ms-table-scroll, [role='region']").GetAttribute("aria-label").Should().Be("Parked identities table");
        context.ParkedData.Queries.Should().ContainSingle().Which.ProjectionName.Should().Be("DailySales");
    }

    [Fact]
    public async Task The_exception_text_is_expandable_and_is_shown_as_text_never_as_markup()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ParkedData.Rows.Add(FakeParkedIdentityDataService.Row("id-1", exceptionMessage: "<img src=x onerror=alert(1)> bad"));
        Open(context, "?projection=DailySales");

        IRenderedComponent<ParkedPage> page = context.Render<ParkedPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-parked-row").Should().ContainSingle(), TimeSpan.FromSeconds(5));

        page.FindAll(".ms-parked-detail").Should().BeEmpty("the exception is behind the row's Details button");

        await page.Find(".ms-parked-row button").ClickAsync(new());

        page.Find(".ms-dead-letter-exception").TextContent.Should().Contain("<img src=x onerror=alert(1)> bad");
        page.FindAll(".ms-dead-letter-exception img").Should().BeEmpty("a message is whatever the failing code wrote, so it is text");

        await page.Find(".ms-parked-row button").ClickAsync(new());

        page.FindAll(".ms-parked-detail").Should().BeEmpty();
    }

    [Fact]
    public async Task The_page_pages_through_the_list_with_one_row_more_than_it_shows()
    {
        using StudioComponentContext context = await NewContextAsync();
        for (int i = 0; i < 51; i++)
        {
            context.ParkedData.Rows.Add(FakeParkedIdentityDataService.Row("id-" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)));
        }

        Open(context, "?projection=DailySales");

        IRenderedComponent<ParkedPage> first = context.Render<ParkedPage>();
        first.WaitForAssertion(() => first.FindAll(".ms-parked-row").Count.Should().Be(50), TimeSpan.FromSeconds(5));

        var next = first.FindAll(".ms-pagination a").Single(static x => x.TextContent.Trim() == "Next");
        next.GetAttribute("href").Should().Contain("projection=DailySales").And.Contain("offset=50");
        first.FindAll(".ms-pagination a").Should().NotContain(static x => x.TextContent.Trim() == "Previous");

        using StudioComponentContext second = await NewContextAsync();
        for (int i = 0; i < 51; i++)
        {
            second.ParkedData.Rows.Add(FakeParkedIdentityDataService.Row("id-" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)));
        }

        Open(second, "?projection=DailySales&offset=50");

        IRenderedComponent<ParkedPage> last = second.Render<ParkedPage>();
        last.WaitForAssertion(() => last.FindAll(".ms-parked-row").Should().ContainSingle(), TimeSpan.FromSeconds(5));
        last.FindAll(".ms-pagination a").Should().NotContain(static x => x.TextContent.Trim() == "Next");
        last.FindAll(".ms-pagination a").Single(static x => x.TextContent.Trim() == "Previous").GetAttribute("href").Should().NotContain("offset=");
    }

    [Fact]
    public async Task A_shard_in_the_address_narrows_the_list()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ParkedData.Rows.Add(FakeParkedIdentityDataService.Row("on-a", shardKey: "A"));
        context.ParkedData.Rows.Add(FakeParkedIdentityDataService.Row("on-b", shardKey: "B"));
        Open(context, "?projection=DailySales&shard=B");

        IRenderedComponent<ParkedPage> page = context.Render<ParkedPage>();

        page.WaitForAssertion(() => page.FindAll(".ms-parked-row").Should().ContainSingle(), TimeSpan.FromSeconds(5));
        page.Find(".ms-parked-row").TextContent.Should().Contain("on-b").And.NotContain("on-a");
    }

    [Fact]
    public async Task A_projection_with_nothing_parked_says_so()
    {
        using StudioComponentContext context = await NewContextAsync();
        Open(context, "?projection=DailySales");

        IRenderedComponent<ParkedPage> page = context.Render<ParkedPage>();

        page.WaitForAssertion(() => page.Find(".ms-empty-description").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesNone), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_missing_table_is_one_quiet_sentence_and_an_unsupported_store_says_it_does_not_park()
    {
        using StudioComponentContext notCreated = await NewContextAsync();
        notCreated.ParkedData.Availability = ParkedAvailability.NotCreated;
        Open(notCreated, "?projection=DailySales");

        IRenderedComponent<ParkedPage> missing = notCreated.Render<ParkedPage>();
        missing.WaitForAssertion(() => missing.Find(".ms-parked-not-created").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesNotCreated), TimeSpan.FromSeconds(5));
        missing.FindAll(".ms-error-alert").Should().BeEmpty("an expected state is not an error");

        using StudioComponentContext unsupported = await NewContextAsync();
        unsupported.ParkedData.Availability = ParkedAvailability.Unsupported;
        Open(unsupported, "?projection=DailySales");

        IRenderedComponent<ParkedPage> none = unsupported.Render<ParkedPage>();
        none.WaitForAssertion(() => none.Find(".ms-empty-title").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesUnsupported), TimeSpan.FromSeconds(5));
    }

    // ---- The Dead letters notice ----

    [Fact]
    public async Task The_dead_letters_notice_links_to_the_projections_page_when_the_list_is_not_filtered_to_one()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.Shape = context.EventData.Shape with { ParksFailures = true };
        context.EventData.DeadLetters = DeadLetterPage.Empty;

        IRenderedComponent<DeadLettersPage> page = context.Render<DeadLettersPage>();

        page.Find(".ms-dl-parked-link").TextContent.Trim().Should().Be(MartenStoreText.Instance.DeadLetterParkedLink);
        string href = page.Find(".ms-dl-parked-link").GetAttribute("href")!;
        href.Should().StartWith("marten/projections").And.NotContain("parked", "an unfiltered list has no projection to open the parked page on");
    }

    [Fact]
    public async Task The_dead_letters_notice_links_to_the_parked_page_of_the_projection_and_shard_the_list_is_filtered_to()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.Shape = context.EventData.Shape with { ParksFailures = true };
        context.EventData.DeadLetters = DeadLetterPage.Empty;
        context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("marten/events/dead-letters?projection=Sales&shard=All");

        IRenderedComponent<DeadLettersPage> page = context.Render<DeadLettersPage>();

        string href = page.Find(".ms-dl-parked-link").GetAttribute("href")!;
        href.Should().StartWith("marten/projections/parked?projection=Sales").And.Contain("shard=All");
    }

    [Fact]
    public async Task A_store_that_skips_has_no_parked_link()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.DeadLetters = DeadLetterPage.Empty;

        context.Render<DeadLettersPage>().FindAll(".ms-dl-parked-link").Should().BeEmpty();
    }

    [Fact]
    public async Task The_footer_says_which_rows_are_on_screen_in_a_sentence()
    {
        using StudioComponentContext context = await NewContextAsync();
        for (int i = 0; i < 51; i++)
        {
            context.ParkedData.Rows.Add(FakeParkedIdentityDataService.Row("id-" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)));
        }

        Open(context, "?projection=DailySales");

        IRenderedComponent<ParkedPage> first = context.Render<ParkedPage>();
        first.WaitForAssertion(() => first.Find(".ms-pagination-info").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedRowsRange("1", "50")), TimeSpan.FromSeconds(5));

        using StudioComponentContext other = await NewContextAsync();
        for (int i = 0; i < 51; i++)
        {
            other.ParkedData.Rows.Add(FakeParkedIdentityDataService.Row("id-" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)));
        }

        Open(other, "?projection=DailySales&offset=50");

        IRenderedComponent<ParkedPage> last = other.Render<ParkedPage>();
        last.WaitForAssertion(() => last.Find(".ms-pagination-info").TextContent.Trim().Should().Be("Rows 51 to 51"), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_place_beyond_the_end_says_it_is_past_the_end_with_how_many_are_parked_and_links_back_to_the_last_page()
    {
        using StudioComponentContext context = await NewContextAsync();
        for (int i = 0; i < 120; i++)
        {
            context.ParkedData.Rows.Add(FakeParkedIdentityDataService.Row("id-" + i.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)));
        }

        Open(context, "?projection=DailySales&offset=500");

        IRenderedComponent<ParkedPage> page = context.Render<ParkedPage>();

        page.WaitForAssertion(() => page.Find(".ms-empty-title").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesPastEndTitle), TimeSpan.FromSeconds(5));
        page.Find(".ms-empty-description").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesPastEnd(501, 120))
            .And.Contain("120", "the page says how many identities are parked");
        page.Markup.Should().NotContain(MartenStoreText.Instance.ParkedIdentitiesNoneTitle, "a list that holds rows is not an empty one");
        page.Find(".ms-parked-last-page").GetAttribute("href").Should().Contain("projection=DailySales").And.Contain("offset=100", "120 rows in pages of 50: the last page starts at 100");
    }

    /// <summary>One parked identity is "1 identity is parked", and an offset at the top of an int never makes the row number negative.</summary>
    [Fact]
    public async Task A_place_beyond_the_end_of_one_identity_is_singular_and_the_row_number_never_wraps()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ParkedData.Rows.Add(FakeParkedIdentityDataService.Row("only-one"));

        Open(context, "?projection=DailySales&offset=2147483647");

        IRenderedComponent<ParkedPage> page = context.Render<ParkedPage>();

        page.WaitForAssertion(() => page.Find(".ms-empty-description").TextContent.Trim().Should().Be(
            "This page starts at row 2,147,483,648, and only 1 identity is parked here for this projection and shard."), TimeSpan.FromSeconds(5));
        page.Find(".ms-empty-description").TextContent.Should().NotContain("-", "the row number is computed in a long");
    }

    /// <summary>A name the store has no projection by is not "Nothing parked": the services know it, and the page says so in its own words.</summary>
    [Fact]
    public async Task An_unknown_projection_says_the_store_has_no_projection_by_that_name()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ParkedData.Availability = ParkedAvailability.UnknownProjection;
        Open(context, "?projection=NoSuchProjection");

        IRenderedComponent<ParkedPage> page = context.Render<ParkedPage>();

        page.WaitForAssertion(() => page.Find(".ms-parked-unknown-projection .ms-empty-title").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesUnknownProjectionTitle), TimeSpan.FromSeconds(5));
        page.Find(".ms-parked-unknown-projection .ms-empty-description").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesUnknownProjection("NoSuchProjection"))
            .And.Contain("NoSuchProjection");
        page.Markup.Should().NotContain(MartenStoreText.Instance.ParkedIdentitiesNoneTitle);
    }

    [Fact]
    public async Task Nothing_parked_at_the_start_has_no_way_back_because_there_is_nowhere_to_go()
    {
        using StudioComponentContext context = await NewContextAsync();
        Open(context, "?projection=DailySales");

        IRenderedComponent<ParkedPage> page = context.Render<ParkedPage>();

        page.WaitForAssertion(() => page.Find(".ms-empty-title").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesNoneTitle), TimeSpan.FromSeconds(5));
        page.FindAll(".ms-parked-last-page").Should().BeEmpty();
    }

    [Fact]
    public async Task An_address_naming_no_projection_asks_for_one_in_the_stores_words()
    {
        using StudioComponentContext context = await NewContextAsync();
        Open(context, string.Empty);

        IRenderedComponent<ParkedPage> page = context.Render<ParkedPage>();

        page.WaitForAssertion(() => page.Find(".ms-empty-title").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesNoProjectionTitle), TimeSpan.FromSeconds(5));
        page.Find(".ms-empty-description").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesNoProjection);
    }

    // ---- A pinned scope whose rows cannot be told apart ----

    [Fact]
    public async Task A_pinned_scope_that_cannot_be_attributed_gets_one_quiet_sentence_on_the_projections_page_and_no_badge()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ProjectionData.WithProjection("DailySales").WithProjection("Orders");
        context.ParkedData.Counts = ParkedCounts.NotAttributable;

        IRenderedComponent<ProjectionsPage> page = context.Render<ProjectionsPage>();

        page.WaitForAssertion(() => page.FindAll(".ms-parked-not-attributable").Should().ContainSingle(), TimeSpan.FromSeconds(5));
        page.Find(".ms-parked-not-attributable").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesNotAttributable);
        page.FindAll(".ms-parked-badge, .ms-parked-not-created").Should().BeEmpty("one sentence for the page, and no count that would say anything of anyone");
        page.FindAll("[data-shard]").Should().HaveCount(2, "the projections are still there");
    }

    [Fact]
    public async Task A_pinned_scope_that_cannot_be_attributed_gets_the_sentence_on_the_parked_page_in_place_of_the_table()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ParkedData.Availability = ParkedAvailability.NotAttributable;
        context.ParkedData.Rows.Add(FakeParkedIdentityDataService.Row("id-1"));
        Open(context, "?projection=DailySales");

        IRenderedComponent<ParkedPage> page = context.Render<ParkedPage>();

        page.WaitForAssertion(() => page.Find(".ms-parked-not-attributable").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesNotAttributable), TimeSpan.FromSeconds(5));
        page.FindAll(".ms-parked-row, table, .ms-empty, .ms-error-alert").Should().BeEmpty("not a table, not \"nothing parked\", and not an error");
    }

    [Fact]
    public async Task The_dead_letters_link_stays_for_a_store_that_lists_whatever_the_scope_can_see()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.Shape = context.EventData.Shape with { ParksFailures = true };
        context.EventData.DeadLetters = DeadLetterPage.Empty;
        context.ParkedData.Counts = ParkedCounts.NotAttributable;

        context.Render<DeadLettersPage>().FindAll(".ms-dl-parked-link").Should().ContainSingle();
    }

    // ---- Counts that stop at their cap ----

    [Fact]
    public async Task Counts_that_stopped_at_their_cap_say_so_once_and_keep_their_badges()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ProjectionData.WithProjection("DailySales");
        context.ParkedData.Counts = new ParkedCounts(ParkedAvailability.Available, [new ParkedCount("DailySales", "All", 4)]) { Truncated = true };

        IRenderedComponent<ProjectionsPage> page = context.Render<ProjectionsPage>();

        page.WaitForAssertion(() => page.FindAll(".ms-parked-truncated").Should().ContainSingle(), TimeSpan.FromSeconds(5));
        page.Find(".ms-parked-truncated").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedCountsTruncated);
        page.FindAll(".ms-parked-badge").Should().NotBeEmpty("what was counted is still shown");
    }

    [Fact]
    public async Task Counts_that_did_not_stop_say_nothing_of_a_cap()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ProjectionData.WithProjection("DailySales");
        context.ParkedData.WithCounts(new ParkedCount("DailySales", "All", 4));

        IRenderedComponent<ProjectionsPage> page = context.Render<ProjectionsPage>();

        page.WaitForAssertion(() => page.FindAll(".ms-parked-badge").Should().NotBeEmpty(), TimeSpan.FromSeconds(5));
        page.FindAll(".ms-parked-truncated").Should().BeEmpty();
    }

    [Fact]
    public void The_extra_group_the_statement_asks_for_trips_the_flag_and_is_cut()
    {
        List<ParkedCount> atTheCap = [.. Enumerable.Range(0, ParkedIdentityLimits.MaxCountGroups).Select(static x => new ParkedCount("P" + x, "All", 1))];
        List<ParkedCount> oneMore = [.. atTheCap, new ParkedCount("Z", "All", 1)];

        ParkedCounts.Capped(atTheCap).Should().Match<ParkedCounts>(x => !x.Truncated && x.Rows.Count == ParkedIdentityLimits.MaxCountGroups, "exactly the cap is not a cut");

        ParkedCounts cut = ParkedCounts.Capped(oneMore);
        cut.Truncated.Should().BeTrue();
        cut.Rows.Should().HaveCount(ParkedIdentityLimits.MaxCountGroups);
        cut.Rows.Should().NotContain(static x => x.ProjectionName == "Z", "the extra group is read to know, and not kept");
    }

    // ---- A store module that parks and does not list ----

    [Fact]
    public async Task A_store_that_parks_but_does_not_list_offers_no_link_on_the_dead_letters_page()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.Shape = context.EventData.Shape with { ParksFailures = true };
        context.EventData.DeadLetters = DeadLetterPage.Empty;
        context.ParkedData.Lists = false;

        IRenderedComponent<DeadLettersPage> page = context.Render<DeadLettersPage>();

        page.Find(".ms-dl-parked-notice").TextContent.Trim().Should().Be(MartenStoreText.Instance.DeadLetterParkingNotice, "the notice is still true of the store");
        page.FindAll(".ms-dl-parked-link, .ms-dl-parked-link-line").Should().BeEmpty("there is nowhere to send the visitor");
    }

    [Fact]
    public async Task A_store_that_does_not_list_says_only_that_on_the_parked_page_and_reads_nothing()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ParkedData.Lists = false;
        context.ParkedData.Rows.Add(FakeParkedIdentityDataService.Row("id-1"));
        Open(context, "?projection=DailySales");

        IRenderedComponent<ParkedPage> page = context.Render<ParkedPage>();

        page.WaitForAssertion(() => page.Find(".ms-empty-title").TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesUnsupported), TimeSpan.FromSeconds(5));
        page.FindAll(".ms-parked-intro, .ms-parked-row, .ms-parked-subject").Should().BeEmpty();
        context.ParkedData.Queries.Should().BeEmpty();
    }

    // ---- What a badge counts ----

    [Fact]
    public async Task A_per_tenant_shard_row_counts_its_own_tenants_identities_and_the_projection_row_counts_the_scope()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.ProjectionData.WithTenantShards("Sales", "acme", "globex");
        context.ParkedData.WithCounts(new ParkedCount("Sales", "All", 2, null, "acme"), new ParkedCount("Sales", "All", 5, null, "globex"));

        IRenderedComponent<ProjectionsPage> page = context.Render<ProjectionsPage>();

        page.WaitForAssertion(() => page.FindAll("[data-shard] .ms-parked-badge").Count.Should().Be(2), TimeSpan.FromSeconds(5));

        page.Find("#projection-Sales .ms-parked-badge").TextContent.Trim().Should().Be("7 parked", "the projection row keeps its total within the scope");

        var acme = page.Find("[data-shard='Sales:All:acme'] .ms-parked-badge");
        acme.TextContent.Trim().Should().Be("2 parked");
        acme.GetAttribute("href").Should().Contain("tenant=acme").And.Contain("projection=Sales");

        var globex = page.Find("[data-shard='Sales:All:globex'] .ms-parked-badge");
        globex.TextContent.Trim().Should().Be("5 parked");
        globex.GetAttribute("href").Should().Contain("tenant=globex");
    }

    // ---- The model ----

    [Fact]
    public void Counts_are_summed_per_projection_and_read_per_shard()
    {
        ParkedCounts counts = new(
            ParkedAvailability.Available,
            [new ParkedCount("Sales", "A", 2), new ParkedCount("Sales", "B", 5), new ParkedCount("Other", "All", 1)]);

        counts.CountOf("sales").Should().Be(7, "a projection's name is matched without case, as the page's rows are");
        counts.CountOf("Sales", "B").Should().Be(5);
        counts.CountOf("Sales", "b").Should().Be(0, "a shard key is matched exactly");
        counts.CountOf("Missing").Should().Be(0);
    }

    [Fact]
    public async Task A_store_with_no_parking_module_answers_unsupported_for_every_read()
    {
        var service = new UnsupportedParkedIdentityDataService();
        var scope = new DataStudio.Database.Services.StudioScope("default", "db", null);

        (await service.GetCountsAsync(scope, Xunit.TestContext.Current.CancellationToken)).Availability.Should().Be(ParkedAvailability.Unsupported);
        (await service.ListAsync(scope, new ParkedIdentityQuery { ProjectionName = "p" }, Xunit.TestContext.Current.CancellationToken)).Availability.Should().Be(ParkedAvailability.Unsupported);
    }
}
