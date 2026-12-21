using DataStudio.Marten.Services;
using AngleSharp.Dom;

using Bunit;

using DataStudio.Marten.Services.Projections;
using DataStudio.Marten.Tests.Components;

using Page = DataStudio.StoreKit.Components.Pages.Projections.Projections;

namespace DataStudio.Marten.Tests.Projections;

/// <summary>An event the member projections below start from.</summary>
/// <param name="Name">Anything.</param>
public sealed record MemberStarted(string Name);

/// <summary>The first member's document.</summary>
public sealed class FirstMemberDoc
{
    /// <summary>The stream id.</summary>
    public Guid Id { get; set; }
}

/// <summary>The second member's document.</summary>
public sealed class SecondMemberDoc
{
    /// <summary>The stream id.</summary>
    public Guid Id { get; set; }
}

/// <summary>A plain projection's document.</summary>
public sealed class SoloDoc
{
    /// <summary>The stream id.</summary>
    public Guid Id { get; set; }
}

/// <summary>A composite's first-stage member.</summary>
public sealed partial class FirstMemberProjection : global::Marten.Events.Aggregation.SingleStreamProjection<FirstMemberDoc, Guid>
{
    /// <summary>Named.</summary>
    public FirstMemberProjection() => Name = "FirstMember";

    /// <summary>Starts one.</summary>
    public static FirstMemberDoc Create(MemberStarted started) => new();
}

/// <summary>A composite's second-stage member.</summary>
public sealed partial class SecondMemberProjection : global::Marten.Events.Aggregation.SingleStreamProjection<SecondMemberDoc, Guid>
{
    /// <summary>Named.</summary>
    public SecondMemberProjection() => Name = "SecondMember";

    /// <summary>Starts one.</summary>
    public static SecondMemberDoc Create(MemberStarted started) => new();
}

/// <summary>A projection that is nobody's member.</summary>
public sealed partial class SoloProjection : global::Marten.Events.Aggregation.SingleStreamProjection<SoloDoc, Guid>
{
    /// <summary>Named.</summary>
    public SoloProjection() => Name = "Solo";

    /// <summary>Starts one.</summary>
    public static SoloDoc Create(MemberStarted started) => new();
}

/// <summary>
/// A composite projection's members on the projections screen: their rows are drawn under the composite, once each, and
/// their identities follow the composite's own rule.
/// </summary>
public class CompositeMemberRowsTests
{
    // ---- A composite's members (pre-existing, every version) -----------------------------------------------------

    /// <summary>
    /// A composite's member rows are the composite's: drawn under it, marked as members, and not listed as unregistered.
    /// </summary>
    [Fact]
    public async Task A_composites_member_rows_are_drawn_under_it()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData
            .WithProjection("OrderComposite")
            .WithCompositeMember("OrderComposite", "CompositeOrderTally:All");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        IElement member = page.WaitForElement("[data-shard='CompositeOrderTally:All']");
        member.QuerySelector(".ms-shard-composite-member").Should().NotBeNull();

        page.Find("[data-shard='OrderComposite:All']").QuerySelector(".ms-shard-composite-member").Should().BeNull("the composite's own shard is the agent");
        page.FindAll("[data-unregistered-shard]").Should().BeEmpty();
    }

    /// <summary>
    /// Every shard name once, because the names are <c>@key</c>s and two siblings with one key end the circuit (issue #1).
    /// Neither JasperFx nor Marten refuses a composite member named like a top-level projection, and here the composite
    /// sorts first: the top-level projection's own shard wins, the member is not drawn a second time, and a member two
    /// composites share is drawn once.
    /// </summary>
    [Fact]
    public void A_composite_member_named_like_a_projection_that_sorts_after_it_is_drawn_once_as_that_projections_own()
    {
        ProjectionInfo alpha = new("Alpha", JasperFx.Events.Projections.ProjectionLifecycle.Async, "CompositeProjection", 1, "CompositeProjection", ["Alpha:All"])
        {
            MemberShardNames = ["Zed:All", "Shared:All"],
        };
        ProjectionInfo beta = new("Beta", JasperFx.Events.Projections.ProjectionLifecycle.Async, "CompositeProjection", 1, "CompositeProjection", ["Beta:All"])
        {
            MemberShardNames = ["shared:all"],
        };
        ProjectionInfo zed = new("Zed", JasperFx.Events.Projections.ProjectionLifecycle.Async, "Projection", 1, "ZedProjection", ["Zed:All"]);

        JasperFx.Events.Projections.ShardState[] stored =
        [
            new("Alpha:All", 10), new("Beta:All", 10), new("Zed:All", 20), new("Shared:All", 30), new("Orphan:All", 5),
        ];

        List<ShardProgress> rows = ProjectionDataService.MergeProgress(
            [alpha, beta, zed], stored, new Dictionary<string, JasperFx.Events.Projections.ShardState>(), 100, null);

        rows.Select(static x => x.ShardName.ToUpperInvariant()).Should().OnlyHaveUniqueItems("a key is compared as the page compares names");
        rows.Should().HaveCount(5);

        ShardProgress own = rows.Single(static x => x.ShardName == "Zed:All");
        own.ProjectionName.Should().Be("Zed", "the top-level projection is the agent that row belongs to");
        own.IsCompositeMember.Should().BeFalse();
        own.IsRegistered.Should().BeTrue();

        ShardProgress shared = rows.Single(static x => string.Equals(x.ShardName, "Shared:All", StringComparison.OrdinalIgnoreCase));
        shared.IsCompositeMember.Should().BeTrue();
        shared.ProjectionName.Should().Be("Alpha", "the first composite to claim it");

        rows.Single(static x => x.ShardName == "Orphan:All").IsRegistered.Should().BeFalse();
    }

    /// <summary>The member identities follow the composite's own rule, at the floor's JasperFx and the latest's alike.</summary>
    [Fact]
    public void A_composites_member_identities_are_its_stages_projections_by_name_and_version()
    {
        var options = new global::Marten.StoreOptions();
        options.Projections.CompositeProjectionFor("OrderComposite", static composite =>
        {
            composite.Add(new FirstMemberProjection());
            composite.Add(new SecondMemberProjection(), 2);
        });
        options.Projections.Add(new SoloProjection(), JasperFx.Events.Projections.ProjectionLifecycle.Async);

        IReadOnlyList<JasperFx.Events.Subscriptions.ISubscriptionSource> sources =
            ((global::Marten.IReadOnlyStoreOptions) options).Events.Projections();
        JasperFx.Events.Subscriptions.ISubscriptionSource composite = sources.Single(static x => x.Name == "OrderComposite");

        ProjectionDataService.CompositeMemberIdentities(composite).Should().BeEquivalentTo(["FirstMember:All", "SecondMember:All"]);
        composite.ShardNames().Select(static x => x.Identity).Should().Equal(["OrderComposite:All"],
            "the composite lists only its own shard, which is why its members' rows read as unregistered before");

        ProjectionDataService.CompositeMemberIdentities(sources.Single(static x => x.Name == "Solo"))
            .Should().BeEmpty("a projection that is not a composite has no members");
    }
}
