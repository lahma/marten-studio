using Bunit;

using StoragePage = DataStudio.Postgres.Components.Pages.Storage.Storage;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>The Storage page's states against D55's marker rule: a loading line carries no marker (the browser tests wait on the marker as the sign that the page has loaded), and every settled state has exactly one.</summary>
public class StoragePageStatesTests
{
    [Fact]
    public async Task While_the_read_runs_there_is_no_main_content_and_once_it_ends_there_is_one()
    {
        PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        await using PostgresComponentContext owned = context;
        context.Storage.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var page = context.Render<StoragePage>();

        page.WaitForAssertion(() => page.FindAll(".ms-loading-spinner").Should().ContainSingle("the read is still running"));
        page.FindAll("[data-ms-main]").Should().BeEmpty("a loading line is not a main content");

        context.Storage.Gate.SetResult();
        page.WaitForAssertion(() => page.FindAll(".ms-loading-spinner").Should().BeEmpty());
        page.FindAll("[data-ms-main]").Should().ContainSingle();
    }
}
