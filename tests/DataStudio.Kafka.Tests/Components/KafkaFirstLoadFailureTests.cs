using Bunit;

using DataStudio.Kafka.Components.Layout;
using DataStudio.Kafka.Components.Shared;
using DataStudio.Kafka.Services;
using DataStudio.Kafka.Tests.Support;

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>
/// Packet 960-H, decision 3 and 4: a faulted first load of the circuit's clusters is not kept for the circuit's life - the next ask loads again - and the
/// page frame, whose question about the cluster in scope failed, closes the page (Denied) and does not keep the previous answer, then opens it when the
/// next load succeeds.
/// </summary>
public class KafkaFirstLoadFailureTests
{
    private static CancellationToken Ct => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_first_load_that_faulted_is_asked_again_by_the_next_call()
    {
        FlakyEntries entries = new() { Fail = true };
        using KafkaHarness harness = new(null, container => Replace(container, entries), [KafkaHarness.Primary]);
        KafkaState state = harness.State;

        Func<Task> first = () => state.EnsureInitializedAsync(Ct);
        await first.Should().ThrowAsync<InvalidOperationException>();

        entries.Fail = false;
        await state.EnsureInitializedAsync(Ct);

        state.AvailableClusters.Should().Equal(KafkaHarness.Primary);
        state.ActiveCluster.Should().Be(KafkaHarness.Primary);
    }

    [Fact]
    public async Task A_load_that_succeeded_is_kept_and_not_repeated()
    {
        FlakyEntries entries = new();
        using KafkaHarness harness = new(null, container => Replace(container, entries), [KafkaHarness.Primary]);

        await harness.State.EnsureInitializedAsync(Ct);
        await harness.State.EnsureInitializedAsync(Ct);

        entries.Reads.Should().Be(1, "only a faulted load is asked for again");
    }

    [Fact]
    public async Task A_frame_whose_first_load_faulted_closes_the_page_and_opens_it_when_the_next_load_succeeds()
    {
        FlakyEntries entries = new() { Fail = true };
        using KafkaHarness harness = new(null, container => Replace(container, entries), [KafkaHarness.Primary]);
        RenderFragment body = builder => builder.AddMarkupContent(0, "<p id=\"body-marker\">the page</p>");

        IRenderedComponent<KafkaPageFrame> frame = harness.Context.Render<KafkaPageFrame>(p => p.Add(x => x.ChildContent, body));

        frame.WaitForAssertion(() => frame.FindAll(".ms-empty-title").Should().ContainSingle());
        frame.FindAll("#body-marker").Should().BeEmpty("the page is closed while the cluster's question has no answer");

        // The next navigation: a page's frame asks again, and the circuit's state loads again.
        entries.Fail = false;
        IRenderedComponent<KafkaPageFrame> next = harness.Context.Render<KafkaPageFrame>(p => p.Add(x => x.ChildContent, body));

        next.WaitForAssertion(() => next.FindAll("#body-marker").Should().ContainSingle("the next navigation asked again"));
    }

    /// <summary>When a load that faulted is retried and succeeds, the state notifies as for a cluster change, so the selector draws the clusters.</summary>
    [Fact]
    public async Task A_retry_that_succeeds_after_a_fault_announces_itself_and_the_selector_lists_the_clusters()
    {
        FlakyEntries entries = new() { Fail = true, Second = true };
        using KafkaHarness harness = new(null, container => Replace(container, entries), [KafkaHarness.Primary, KafkaHarness.Secondary]);
        int announced = 0;
        harness.State.ClusterChanged += () =>
        {
            announced++;
            return Task.CompletedTask;
        };

        IRenderedComponent<ClusterSelector> selector = harness.Context.Render<ClusterSelector>();
        selector.FindAll("#ms-cluster-select").Should().BeEmpty("the load faulted: nothing to pick from");

        entries.Fail = false;
        await selector.InvokeAsync(() => harness.State.EnsureInitializedAsync(Ct));

        announced.Should().Be(1, "only the call that started the retry announces it");
        selector.WaitForAssertion(() => selector.FindAll("#ms-cluster-select option").Select(static x => x.GetAttribute("value")).Should().Equal("primary", "secondary"));

        await harness.State.EnsureInitializedAsync(Ct);
        announced.Should().Be(1, "a load that was never faulted announces nothing");
    }

    /// <summary>The frame was granted for one cluster and the question for the next throws: the not-authorized frame replaces the previous body.</summary>
    [Fact]
    public async Task A_frame_granted_for_one_cluster_closes_when_the_question_for_the_next_throws()
    {
        using KafkaHarness harness = new(static o => o.ClusterAuthorizationPolicy = "kafka-topics", KafkaHarness.Primary, KafkaHarness.Secondary);
        RenderFragment body = builder => builder.AddMarkupContent(0, "<p id=\"body-marker\">the page</p>");

        IRenderedComponent<KafkaPageFrame> frame = harness.Context.Render<KafkaPageFrame>(p => p.Add(x => x.ChildContent, body));
        frame.WaitForAssertion(() => frame.FindAll("#body-marker").Should().ContainSingle("the premise: granted for the first cluster"));

        harness.Authorization.AllowKafka(static r => r.Cluster == "secondary" ? throw new InvalidOperationException("the host's handler failed") : true);
        await frame.InvokeAsync(() => harness.State.SetClusterAsync("secondary"));

        frame.WaitForAssertion(() => frame.FindAll("#body-marker").Should().BeEmpty("the previous cluster's body must not stay on screen"));
        frame.Find(".ms-empty-title").TextContent.Should().Be("Not authorized");
        frame.Markup.Should().NotContain("the host's handler failed");
    }

    private static void Replace(IServiceCollection container, FlakyEntries entries)
    {
        container.RemoveAll<IKafkaClusterEntrySource>();
        container.AddSingleton<IKafkaClusterEntrySource>(entries);
    }

    /// <summary>Entries whose source throws while <see cref="Fail" /> is set.</summary>
    private sealed class FlakyEntries : IKafkaClusterEntrySource
    {
        private int reads;

        public bool Fail { get; set; }

        /// <summary>Lists the secondary cluster as well.</summary>
        public bool Second { get; set; }

        public int Reads => Volatile.Read(ref reads);

        public IReadOnlyList<KafkaClusterEntry> Entries
        {
            get
            {
                Interlocked.Increment(ref reads);
                return Fail ? throw new InvalidOperationException("the entry source failed") : Second ? [KafkaHarness.Primary, KafkaHarness.Secondary] : [KafkaHarness.Primary];
            }
        }
    }
}
