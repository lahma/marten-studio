using DataStudio.Internal;
using DataStudio.Services;
using DataStudio.Services.Settings;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;

namespace DataStudio.Tests.Endpoints;

/// <summary>
/// The pattern a page's endpoint is rebased onto: the template with its assembly's compile-time root replaced by the segment it is served at, below the mount
/// (v2 step 5), so that a prerendered request reaches the page at the address the router matches it at.
/// </summary>
public class StudioEndpointMapperServedSegmentTests
{
    [Route("/kit")]
    private sealed class KitHomePage : ComponentBase
    {
    }

    [Route("/kit/objects/{Alias}")]
    private sealed class KitObjectPage : ComponentBase
    {
    }

    private sealed class FakeModule(string key, params StudioPageAssembly[] pages) : IStudioModule
    {
        public string Key => key;

        public string ProductName => "Fake " + key;

        public IReadOnlyList<StudioPageAssembly> PageAssemblies => pages;

        public IReadOnlyList<StudioNavSection> Navigation => [];

        public Type? ScopeSelector => null;

        public Type? HeaderSearch => null;

        public Type? CircuitHost => null;

        public Type? ScopeGate => null;

        public string HomeRoute => key;

        public string Summary => "A fake.";

        public string ExposedSentence => "Fake sentence.";

        public IReadOnlyList<StudioModuleCapabilityGroup> CapabilityGroups => [];

        public string? AllCapabilitiesOption => null;

        public IReadOnlyList<StudioShortcutGroup> Shortcuts => [];

        public string AuditEventIds => string.Empty;
    }

    private static StudioShellDescriptor Descriptor(string? servedAt) =>
        StudioModuleComposition.Compose([new FakeModule("fake", new StudioPageAssembly(typeof(KitHomePage).Assembly, "/kit", servedAt))]);

    /// <summary>The pattern of the page's endpoint after the mapper has moved it, from the pattern the framework gave it at its template.</summary>
    private static string? Rebased(Type page, string template, string studioPath, string? servedAt)
    {
        RouteEndpointBuilder endpoint = new(static _ => Task.CompletedTask, RoutePatternFactory.Parse(template), order: 0);
        endpoint.Metadata.Add(new ComponentTypeMetadata(page));

        StudioEndpointMapper.ReRootUnderStudioPath(endpoint, studioPath, Descriptor(servedAt));

        return endpoint.RoutePattern.RawText;
    }

    [Theory]
    [InlineData("/studio", "/studio/served")]
    [InlineData("/ops/data", "/ops/data/served")]
    [InlineData("", "/served")]
    public void A_page_served_at_another_segment_is_below_the_mount_at_that_segment(string studioPath, string expected)
    {
        Rebased(typeof(KitHomePage), "/kit", studioPath, "served").Should().Be(expected);
    }

    [Theory]
    [InlineData("/studio", "/studio/served/objects/{Alias}")]
    [InlineData("", "/served/objects/{Alias}")]
    public void A_pages_route_parameters_are_kept(string studioPath, string expected)
    {
        Rebased(typeof(KitObjectPage), "/kit/objects/{Alias}", studioPath, "served").Should().Be(expected);
    }

    [Theory]
    [InlineData("/studio")]
    [InlineData("")]
    public void No_page_is_served_at_its_compile_time_root_once_it_is_served_elsewhere(string studioPath)
    {
        string? pattern = Rebased(typeof(KitObjectPage), "/kit/objects/{Alias}", studioPath, "served");

        pattern.Should().NotStartWith(studioPath + "/kit");
    }

    [Theory]
    [InlineData("/studio", "/studio/kit")]
    [InlineData("", "/kit")]
    public void A_page_with_no_served_segment_is_where_its_root_puts_it(string studioPath, string expected)
    {
        Rebased(typeof(KitHomePage), "/kit", studioPath, servedAt: null).Should().Be(expected);
    }
}
