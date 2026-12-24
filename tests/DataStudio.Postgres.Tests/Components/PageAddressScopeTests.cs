using Bunit;

using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Services;

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// The kit's pages that read their address's scope (<c>PageAddressScope</c>): a choice in the header stands although the page's address still names the source
/// chosen before it, the shell's own write of an address is applied by no page, and an address the visitor opens is applied. A page that answered its own echo
/// rewrote the address between two sources without end.
/// </summary>
public class PageAddressScopeTests
{
    private const string Tables = "studio/postgres/database";
    private const string Object = "studio/postgres/database/object?schema=public&name=orders";
    private const string Row = "studio/postgres/database/row?schema=public&name=orders&key.id=i%3A1";

    private static readonly StudioScope Default = new("default", "default", null);
    private static readonly StudioScope Reporting = new("reporting", "reporting", null);

    [Theory]
    [InlineData(Tables)]
    [InlineData(Object)]
    [InlineData(Row)]
    public async Task A_source_chosen_in_the_header_is_not_undone_by_the_address_the_page_still_has(string page)
    {
        await using PostgresComponentContext context = await TwoSourcesAsync();
        IRenderedComponent<IComponent> rendered = Render(context, With(page, "default"));
        rendered.WaitForAssertion(() => context.State.ActiveScope.Should().Be(Default));

        // What the header's picker does. No address follows: in the circuit the shell's write takes a round trip to arrive.
        await rendered.InvokeAsync(() => context.State.SetScopeAsync("reporting", null, null));

        rendered.WaitForAssertion(() => context.State.ActiveScope.Should().Be(Reporting));
    }

    [Theory]
    [InlineData(Tables)]
    [InlineData(Object)]
    [InlineData(Row)]
    public async Task The_shells_own_write_is_applied_by_no_page_and_the_same_entry_opened_again_is(string page)
    {
        await using PostgresComponentContext context = await TwoSourcesAsync();
        IRenderedComponent<IComponent> rendered = Render(context, With(page, "default"));
        NavigationManager navigation = context.Services.GetRequiredService<NavigationManager>();
        rendered.WaitForAssertion(() => context.State.ActiveScope.Should().Be(Default));

        // The shell writes the address of a scope the visitor has since left again: it says what the scope was, not what it is to be.
        string mark = context.State.MarkAddressWrite();
        await rendered.InvokeAsync(() => navigation.NavigateTo(With(page, "reporting"), new NavigationOptions { HistoryEntryState = mark }));

        context.State.ActiveScope.Should().Be(Default);

        // The visitor goes elsewhere and then Back to that entry: it carries a mark that has been seen, so it is an address the visitor opened.
        await rendered.InvokeAsync(() => navigation.NavigateTo(With(page, "default")));
        await rendered.InvokeAsync(() => navigation.NavigateTo(With(page, "reporting"), new NavigationOptions { HistoryEntryState = mark }));

        rendered.WaitForAssertion(() => context.State.ActiveScope.Should().Be(Reporting));
    }

    private static async Task<PostgresComponentContext> TwoSourcesAsync()
    {
        PostgresComponentContext context = new();
        context.Options.AddDataSource("reporting", _ => context.DataSource);
        return await context.ReadyAsync();
    }

    private static string With(string page, string source) =>
        page + (page.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "store=" + source + "&db=" + source;

    /// <summary>The page the address is for, opened at it.</summary>
    private static IRenderedComponent<IComponent> Render(PostgresComponentContext context, string address)
    {
        context.Navigate(address);

        return address.StartsWith(Row.Split('?')[0], StringComparison.Ordinal) ? context.Render<RowDetail>()
            : address.StartsWith(Object.Split('?')[0], StringComparison.Ordinal) ? context.Render<ObjectDetail>()
            : context.Render<DatabaseObjects>();
    }
}
