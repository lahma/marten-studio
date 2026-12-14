using Bunit;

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

        public int Reads => Volatile.Read(ref reads);

        public IReadOnlyList<KafkaClusterEntry> Entries
        {
            get
            {
                Interlocked.Increment(ref reads);
                return Fail ? throw new InvalidOperationException("the entry source failed") : [KafkaHarness.Primary];
            }
        }
    }
}
