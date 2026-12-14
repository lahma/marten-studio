using DataStudio.Marten.Tests.Components;
using DataStudio.Marten.Tests.Support;

using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Relationships;

using GraphModel = DataStudio.Database.Services.Relationships.RelationshipGraph;
using RelationshipsPage = DataStudio.Database.Components.Pages.Relationships.Relationships;

namespace DataStudio.Marten.Tests.Relationships;

/// <summary>
/// D55 rule 1: every settled state of the Relationships page has exactly one <c>data-ms-main</c>: the picture and its table, or the error, the refusal and the empty state that stand in for them,
/// so a host whose store has no foreign keys still has a main content. The loading line has none.
/// </summary>
public class RelationshipsSettledStatesTests
{
    private static StudioComponentContext NewContext(out FakeRelationshipDataService relationships, bool withScope = true)
    {
        FakeRelationshipDataService fake = new();
        StudioComponentContext context = new(services => services.AddSingleton<IRelationshipDataService>(fake));

        if (withScope)
        {
            context.WithStores("default");
        }

        relationships = fake;
        return context;
    }

    [Fact]
    public void A_graph_that_could_not_be_read_is_one_main()
    {
        using StudioComponentContext context = NewContext(out FakeRelationshipDataService relationships);
        relationships.Graph = GraphModel.Failed("57014: canceling statement due to statement timeout", DateTimeOffset.UtcNow);

        IRenderedComponent<RelationshipsPage> page = context.Render<RelationshipsPage>();

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.QuerySelector(".ms-error-alert").Should().NotBeNull("the error stands in for the picture");
    }

    [Fact]
    public void A_store_with_no_foreign_keys_is_one_main()
    {
        using StudioComponentContext context = NewContext(out FakeRelationshipDataService relationships);
        relationships.Graph = FakeRelationshipDataService.WithoutKeys();

        IRenderedComponent<RelationshipsPage> page = context.Render<RelationshipsPage>();

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-empty");
    }

    [Fact]
    public void A_store_whose_tables_have_no_foreign_keys_is_one_main()
    {
        using StudioComponentContext context = NewContext(out FakeRelationshipDataService relationships);
        relationships.Graph = FakeRelationshipDataService.WithoutKeys() with { Tables = [FakeRelationshipDataService.Table("legacy", "audit_log")] };

        IRenderedComponent<RelationshipsPage> page = context.Render<RelationshipsPage>();

        page.Find(".ms-empty-title").TextContent.Should().Contain("No foreign keys connect the document types and tables you can see");
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-empty");
    }

    [Fact]
    public void A_visitor_with_nothing_in_scope_is_one_main()
    {
        using StudioComponentContext context = NewContext(out _, withScope: false);

        IRenderedComponent<RelationshipsPage> page = context.Render<RelationshipsPage>();

        page.Find(".ms-empty-title").TextContent.Should().StartWith("No ");
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-empty");
    }

    [Fact]
    public void A_graph_with_foreign_keys_is_still_one_main_and_it_holds_the_table()
    {
        using StudioComponentContext context = NewContext(out _);

        IRenderedComponent<RelationshipsPage> page = context.Render<RelationshipsPage>();

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.QuerySelector("table.ms-graph-table").Should().NotBeNull();
    }
}
