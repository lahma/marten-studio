using Bunit;
using TestContext = Xunit.TestContext;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Wolverine.Logging;
using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Components;

/// <summary>
/// A page that could not draw what it read (D57, event 9722): the frame's listing of stores or the body's read threw. The page says so in one main content, in the words of a failed read, the log has the failure
/// once per window per page and kind, and a failure of a store's read, which the runner turns into a value, is not this.
/// </summary>
public class WolverinePageFailureTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";

    private const string ReadFailed = "Could not read the message stores. The application's log has the reason.";

    /// <summary>What the runtime holds, except that asking for the main store throws: Wolverine's own listing of what it holds failing.</summary>
    private sealed class ThrowingParts : IWolverineStoreParts
    {
        public WolverineHostState State => WolverineHostState.Started;

        public IMessageStore? Main => throw new InvalidOperationException("the runtime is broken");

        public IReadOnlyList<WolverineTenantedParts> MultiTenanted => [];

        public IReadOnlyList<IMessageStore> Ancillary => [];

        public IReadOnlyList<IMessageStore> Registered => [];
    }

    [Fact]
    public void A_listing_of_stores_that_throws_is_a_page_that_says_so_with_one_main_and_is_logged_once_per_window()
    {
        using WolverineShellContext context = new(new ThrowingParts());
        context.Navigate("studio/wolverine");

        IRenderedComponent<WolverineHome> page = context.Render<WolverineHome>();

        page.WaitForAssertion(() => page.Find("[data-ms-main]").TextContent.Trim().Should().Be(ReadFailed));
        page.FindAll("[data-ms-main]").Should().ContainSingle();
        page.FindAll("table").Should().BeEmpty();
        context.Log.Entries.Where(static x => x.EventId.Id == 9722).Should().ContainSingle().Which.Should().Match<DataStudio.Marten.Tests.Support.CapturedLogEntry>(
            static x => x.Level == LogLevel.Warning && x.Message.Contains("Message stores", StringComparison.Ordinal) && x.Message.Contains("InvalidOperationException", StringComparison.Ordinal) && !x.Message.Contains("broken", StringComparison.Ordinal));

        // A second page of the same kind of failure, in the window, is Debug.
        IRenderedComponent<WolverineHome> again = context.Render<WolverineHome>();
        again.WaitForAssertion(() => again.Find("[data-ms-main]").TextContent.Trim().Should().Be(ReadFailed));

        context.Log.Entries.Where(static x => x.EventId.Id == 9722).Select(static x => x.Level).Should().Equal(LogLevel.Warning, LogLevel.Debug);
    }

    [Fact]
    public void A_body_whose_read_throws_is_a_page_that_says_so_with_one_main_and_is_logged_as_9722_and_not_9721()
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeMessageStore.Counts(store, new PersistedCounts());

        // A read that fails outside the runner: the snapshot cache's own settings throw.
        using WolverineShellContext context = new(
            new FakeStoreParts { Main = store },
            replaceServices: static services =>
            {
                services.RemoveAll<WolverineSnapshotCache>();
                services.AddSingleton(new WolverineSnapshotCache(new FakeShellSettings { ThrowOnRefreshInterval = true }));
            });
        context.Navigate("studio/wolverine");

        IRenderedComponent<WolverineHome> page = context.Render<WolverineHome>();

        page.WaitForAssertion(() => page.Find("[data-ms-main]").TextContent.Should().Contain(ReadFailed));
        page.FindAll("[data-ms-main]").Should().ContainSingle();
        context.Log.Entries.Where(static x => x.EventId.Id == 9722 && x.Level == LogLevel.Warning).Should().ContainSingle();
        context.Log.Entries.Should().NotContain(static x => x.EventId.Id == 9721, "a failure of a store's read is a value of the runner, and this is not one");
        FakeMessageStore.FetchCalls(store).Should().Be(0);
    }

    [Fact]
    public async Task A_read_abandoned_at_the_timeout_that_faults_later_is_observed()
    {
        TaskCompletionSource<PersistedCounts> late = new();
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeMessageStore.Counts(store, () => late.Task);
        string marker = "late failure " + Guid.NewGuid().ToString("N");
        List<string> unobserved = [];

        void Record(object? sender, UnobservedTaskExceptionEventArgs args) => unobserved.AddRange(args.Exception.Flatten().InnerExceptions.Select(static x => x.Message));

        TaskScheduler.UnobservedTaskException += Record;

        try
        {
            using WolverineShellContext context = new(new FakeStoreParts { Main = store }, static o => o.QueryTimeout = TimeSpan.FromMilliseconds(50));
            WolverineStoreEntry entry = context.Services.GetRequiredService<WolverineStoreCatalog>().Stores().Stores.Should().ContainSingle().Which;

            IReadOnlyList<WolverineStoreRow> rows = await context.Services.GetRequiredService<WolverineStoresService>().ReadAsync([entry], null, TestContext.Current.CancellationToken);

            rows.Should().ContainSingle().Which.Failure.Should().Be(WolverineReadFailure.TimedOut);

            late.SetException(new InvalidOperationException(marker));
            await Task.Delay(50, TestContext.Current.CancellationToken);

            for (int i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            unobserved.Should().NotContain(marker, "the abandoned read's failure was observed, so the finalizer has nothing to raise");
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Record;
        }
    }
}
