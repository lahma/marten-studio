using Bunit;

using DataStudio.Fisher.Services;
using DataStudio.StoreKit.Services.Settings;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Components.Pages.Events;

using ParkedPage = DataStudio.StoreKit.Components.Pages.Projections.ParkedIdentities;
using ProjectionsPage = DataStudio.StoreKit.Components.Pages.Projections.Projections;

namespace DataStudio.Fisher.Tests.Pages;

/// <summary>
/// A Fisher store's parked identities on the kit's pages, over a real file in which Fisher's own daemon parked a poisoned stream: the projections page's badge, the page of their own, and the Dead
/// letters page's link, in Fisher's words (task g5x5).
/// </summary>
public sealed class FisherParkedIdentitiesPageTests
{
    private static async Task<FisherComponentContext> ContextAsync(FisherParkingFile file) =>
        await FisherKitPagesContext.Create(
            options => FisherParkingFile.Configure(options, file.Folder, file.Layout),
            options => options.Capabilities = new FisherCapabilities { BrowseDatabase = true }).ReadyAsync();

    private static StoreText Words => FisherStoreText.Instance;

    [Fact]
    public async Task The_projections_page_draws_a_badge_for_the_parked_projection_and_its_shard_that_opens_the_list()
    {
        using FisherParkingFile file = await FisherParkingFile.CreateAsync(ParkingLayout.Single, (null, "poison-1"));
        await using FisherComponentContext context = await ContextAsync(file);
        context.Navigate("studio/fisher/projections");

        IRenderedComponent<ProjectionsPage> page = context.Render<ProjectionsPage>();

        page.WaitForAssertion(() => page.FindAll(".ms-parked-badge").Count.Should().Be(2));
        var badge = page.Find("#projection-ParkTally .ms-parked-badge");
        badge.TextContent.Trim().Should().Be("1 parked");
        badge.GetAttribute("title").Should().Be(Words.ParkedBadgeTitle("1")).And.Contain("fi_parked_identities");
        badge.GetAttribute("href").Should().Contain("projection=ParkTally");
        page.Find("[data-shard='ParkTally:All'] .ms-parked-badge").GetAttribute("href").Should().Contain("shard=All");
    }

    [Fact]
    public async Task The_parked_page_lists_the_identity_with_its_exception_in_fishers_words()
    {
        using FisherParkingFile file = await FisherParkingFile.CreateAsync(ParkingLayout.Single, (null, "poison-1"));
        await using FisherComponentContext context = await ContextAsync(file);
        context.Navigate("studio/fisher/projections/parked?projection=ParkTally");

        IRenderedComponent<ParkedPage> page = context.Render<ParkedPage>();

        page.WaitForAssertion(() => page.FindAll(".ms-parked-row").Should().ContainSingle());
        page.Find(".ms-parked-row").TextContent.Should().Contain("poison-1").And.Contain("InvalidOperationException");
        page.Find(".ms-parked-intro").TextContent.Trim().Should().Be(Words.ParkedIdentitiesIntro).And.Contain("fi_parked_identities");
        page.Markup.Should().NotContain("mt_parked").And.NotContain("Marten");
    }

    [Fact]
    public async Task The_dead_letters_page_links_to_the_parked_identities_because_this_store_lists_them()
    {
        using FisherParkingFile file = await FisherParkingFile.CreateAsync(ParkingLayout.Single, (null, "poison-1"));
        await using FisherComponentContext context = await ContextAsync(file);
        context.Navigate("studio/fisher/events/dead-letters");

        IRenderedComponent<DeadLetters> page = context.Render<DeadLetters>();

        page.WaitForAssertion(() => page.FindAll(".ms-dl-parked-link").Should().ContainSingle());
        page.Find(".ms-dl-parked-link").TextContent.Trim().Should().Be(Words.DeadLetterParkedLink);
    }

    [Fact]
    public async Task A_pinned_visitor_on_a_file_that_is_not_exclusively_theirs_gets_the_sentence_and_no_badge()
    {
        using FisherParkingFile file = await FisherParkingFile.CreateAsync(ParkingLayout.SharedFile, (FisherStoreFile.Acme, "poison-acme"), (null, "poison-default"));
        await using FisherComponentContext context = await ContextAsync(file);
        await context.State.SetScopeAsync("default", "*DEFAULT*+acme", FisherStoreFile.Acme, Xunit.TestContext.Current.CancellationToken);
        context.State.ActiveScope!.TenantId.Should().Be(FisherStoreFile.Acme);
        context.Navigate("studio/fisher/projections");

        IRenderedComponent<ProjectionsPage> projections = context.Render<ProjectionsPage>();
        projections.WaitForAssertion(() => projections.FindAll(".ms-parked-not-attributable").Should().ContainSingle());
        projections.Find(".ms-parked-not-attributable").TextContent.Trim().Should().Be(Words.ParkedIdentitiesNotAttributable);
        projections.FindAll(".ms-parked-badge").Should().BeEmpty();

        context.Navigate("studio/fisher/projections/parked?projection=ParkTally");
        IRenderedComponent<ParkedPage> parked = context.Render<ParkedPage>();
        parked.WaitForAssertion(() => parked.Markup.Should().Contain(Words.ParkedIdentitiesNotAttributable));
        parked.FindAll(".ms-parked-row").Should().BeEmpty();
    }
}
