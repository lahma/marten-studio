using Bunit;

using DataStudio.Components.Shared;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// The shared fold of a filter bar's less used filters (D55: an optional panel folds where it stands and the browser remembers it): a native <c>details</c> that the browser script restores and stores under its key, and that
/// opens by itself while one of its filters is in force (<c>data-ms-current</c>, which the script reads as "this holds what is on screen").
/// </summary>
public class FilterFoldTests
{
    private static IRenderedComponent<FilterFold> Render(StudioComponentContext context, bool inForce, string? key = "test.filters") =>
        context.Render<FilterFold>(parameters => parameters
            .Add(x => x.Title, "More filters")
            .Add(x => x.RememberKey, key)
            .Add(x => x.InForce, inForce)
            .AddChildContent("<label>Inner filter</label>"));

    [Fact]
    public void It_is_a_native_details_the_browser_remembers_under_its_key_and_it_is_closed_when_no_folded_filter_is_in_force()
    {
        using StudioComponentContext context = new();

        IRenderedComponent<FilterFold> fold = Render(context, inForce: false);

        fold.Find("details.ms-filter-fold").GetAttribute("data-ms-remember").Should().Be("test.filters");
        fold.Find("details.ms-filter-fold summary").TextContent.Should().Be("More filters");
        fold.Find("details.ms-filter-fold").HasAttribute("open").Should().BeFalse();
        fold.Find("details.ms-filter-fold").HasAttribute("data-ms-current").Should().BeFalse("nothing in it filters, so the stored choice stands");
        fold.Find(".ms-filter-fold-body").TextContent.Should().Be("Inner filter", "the folded filters are in the markup, closed");
    }

    [Fact]
    public void It_opens_by_itself_while_a_folded_filter_is_in_force_whatever_the_browser_remembered()
    {
        using StudioComponentContext context = new();

        IRenderedComponent<FilterFold> fold = Render(context, inForce: true);

        fold.Find("details.ms-filter-fold").HasAttribute("open").Should().BeTrue("a render before the script runs shows it open");
        fold.Find("details.ms-filter-fold").GetAttribute("data-ms-current").Should().Be("true", "the script opens a fold that holds what is on screen, and stores nothing for it");
    }

    [Fact]
    public void A_re_render_with_the_filter_no_longer_in_force_takes_the_marker_off_so_that_the_stored_choice_applies_again()
    {
        using StudioComponentContext context = new();
        IRenderedComponent<FilterFold> fold = Render(context, inForce: true);

        fold.Render(parameters => parameters.Add(x => x.InForce, false));

        fold.Find("details.ms-filter-fold").HasAttribute("data-ms-current").Should().BeFalse();
    }

    [Fact]
    public void A_fold_with_no_key_is_refused_because_the_browser_cannot_remember_it()
    {
        using StudioComponentContext context = new();

        Action render = () => Render(context, inForce: false, key: null);

        render.Should().Throw<InvalidOperationException>().WithMessage("*RememberKey*");
    }
}
