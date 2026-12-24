using Npgsql;

using DataStudio.Database.Services;
using DataStudio.Postgres.Tests.Support;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// The kit's <see cref="ScopedRead{TRead}" /> without a page, over the circuit's real scope selector and two sources: when it reads, which answer it keeps and what
/// ends with the page.
/// </summary>
public sealed class ScopedReadTests : IAsyncDisposable
{
    private readonly NpgsqlDataSource second = NpgsqlDataSource.Create(PostgresComponentContext.ConnectionString);
    private readonly PostgresComponentContext context;
    private readonly List<Pending> reads = [];
    private int renders;

    public ScopedReadTests()
    {
        context = new PostgresComponentContext();
        context.Options.AddDataSource("second", _ => second);
    }

    private StudioState State => context.State;

    public async ValueTask DisposeAsync()
    {
        await context.DisposeAsync();
        await second.DisposeAsync();
    }

    /// <summary>One read the helper has asked for, which the test answers when it wants to.</summary>
    private sealed class Pending(StudioScope scope, CancellationToken token)
    {
        private readonly TaskCompletionSource<string?> answer = new();

        public StudioScope Scope { get; } = scope;

        public CancellationToken Token { get; } = token;

        public Task<string?> Task => answer.Task;

        public void Answer(string value) => answer.SetResult(value);

        public void Fail(string message) => answer.SetException(new InvalidOperationException(message));

        public void Cancel() => answer.SetCanceled(Token);
    }

    private ScopedRead<string> Make(Action? scopeLeft = null) => new(
        State,
        context.Failures,
        (scope, token) =>
        {
            Pending pending = new(scope, token);
            reads.Add(pending);
            return pending.Task;
        },
        () =>
        {
            renders++;
            return Task.CompletedTask;
        },
        scopeLeft);

    /// <summary>The source of the two the selector is not on.</summary>
    private async Task<string> OtherSourceAsync()
    {
        await State.EnsureInitializedAsync(Xunit.TestContext.Current.CancellationToken);
        return State.AvailableStores.Select(static x => x.Key).Single(x => x != State.ActiveScope!.StoreKey);
    }

    private Task SwitchToAsync(string storeKey) => State.SetScopeAsync(storeKey, null, null, Xunit.TestContext.Current.CancellationToken);

    [Fact]
    public async Task Nothing_is_read_while_the_page_is_prerendered()
    {
        await State.EnsureInitializedAsync(Xunit.TestContext.Current.CancellationToken);
        await using ScopedRead<string> read = Make();

        await read.StartAsync(firstRender: false);
        await read.RefreshAsync();

        read.Started.Should().BeFalse();
        reads.Should().BeEmpty();
    }

    [Fact]
    public async Task The_first_read_waits_for_the_selector_and_reads_once_for_its_scope()
    {
        await using ScopedRead<string> read = Make();

        Task start = read.StartAsync(firstRender: true);
        State.ActiveScope.Should().NotBeNull("the selector is filled before the page reads");
        reads.Should().ContainSingle("the selector saying its scope moved is not a second read").Which.Scope.Should().Be(State.ActiveScope);
        read.Started.Should().BeTrue();
        read.Busy.Should().BeTrue();

        reads[0].Answer("one");
        await start;

        read.Value.Should().Be("one");
        read.Error.Should().BeNull();
        read.Busy.Should().BeFalse();
        renders.Should().BeGreaterThan(0);

        await read.StartAsync(firstRender: true);
        reads.Should().ContainSingle("the page starts once");
    }

    [Fact]
    public async Task A_refresh_reads_again_and_keeps_the_answer_until_the_new_one_is_in()
    {
        await using ScopedRead<string> read = Make();
        Task start = read.StartAsync(firstRender: true);
        reads[0].Answer("one");
        await start;

        Task refresh = read.RefreshAsync();
        read.Busy.Should().BeTrue();
        read.Value.Should().Be("one");

        reads[1].Answer("two");
        await refresh;

        read.Value.Should().Be("two");
        read.Busy.Should().BeFalse();
    }

    [Fact]
    public async Task A_refresh_while_a_read_runs_is_the_one_that_counts()
    {
        await using ScopedRead<string> read = Make();
        Task start = read.StartAsync(firstRender: true);
        Task refresh = read.RefreshAsync();
        reads.Should().HaveCount(2);

        reads[0].Answer("older");
        await start;
        read.Value.Should().BeNull("a later read is running");
        read.Busy.Should().BeTrue();

        reads[1].Answer("newer");
        await refresh;
        read.Value.Should().Be("newer");
        read.Busy.Should().BeFalse();
    }

    [Fact]
    public async Task An_answer_for_a_scope_the_visitor_has_left_is_dropped_even_when_it_comes_last()
    {
        string other = await OtherSourceAsync();
        int left = 0;
        await using ScopedRead<string> read = Make(() => left++);
        Task start = read.StartAsync(firstRender: true);

        Task switched = SwitchToAsync(other);
        left.Should().Be(1, "the page drops what else it holds for the scope");
        reads.Should().HaveCount(2);
        reads[1].Scope.StoreKey.Should().Be(other);

        reads[1].Answer("new");
        await switched;
        reads[0].Answer("old");
        await start;

        read.Value.Should().Be("new");
        read.Busy.Should().BeFalse();
    }

    [Fact]
    public async Task A_failure_for_a_scope_the_visitor_has_left_is_dropped()
    {
        string other = await OtherSourceAsync();
        await using ScopedRead<string> read = Make();
        Task start = read.StartAsync(firstRender: true);
        Task switched = SwitchToAsync(other);

        reads[0].Fail("of the old database");
        await start;

        read.Error.Should().BeNull();
        read.Busy.Should().BeTrue("the read of the scope on screen still runs");

        reads[1].Answer("new");
        await switched;
        read.Value.Should().Be("new");
    }

    [Fact]
    public async Task A_failure_is_a_sentence_and_the_next_answer_clears_it()
    {
        await using ScopedRead<string> read = Make();
        Task start = read.StartAsync(firstRender: true);
        reads[0].Fail("no");
        await start;

        read.Error.Should().Be("InvalidOperationException was thrown; event 9238 in the server log says why");
        read.Value.Should().BeNull();
        read.Busy.Should().BeFalse();

        Task refresh = read.RefreshAsync();
        reads[1].Answer("yes");
        await refresh;

        read.Error.Should().BeNull();
        read.Value.Should().Be("yes");
    }

    [Fact]
    public async Task A_second_read_the_visitor_starts_is_dropped_with_its_scope_and_fails_like_the_first()
    {
        string other = await OtherSourceAsync();
        await using ScopedRead<string> read = Make();
        Task start = read.StartAsync(firstRender: true);
        reads[0].Answer("one");
        await start;

        TaskCompletionSource<int> measured = new();
        List<int> taken = [];
        Task measure = read.ReadAlsoAsync((_, _) => measured.Task, taken.Add);
        Task switched = SwitchToAsync(other);
        measured.SetResult(5);
        await measure;
        reads[1].Answer("two");
        await switched;

        taken.Should().BeEmpty("the visitor left the scope it was measured for");

        await read.ReadAlsoAsync((_, _) => Task.FromResult(7), taken.Add);
        taken.Should().Equal(7);

        await read.ReadAlsoAsync<int>((_, _) => Task.FromException<int>(new InvalidOperationException("stopped")), taken.Add);
        read.Error.Should().Be("InvalidOperationException was thrown; event 9238 in the server log says why");
        read.Value.Should().Be("two");
    }

    [Fact]
    public async Task Leaving_the_scope_ends_a_read_the_visitor_asked_for_and_the_next_scope_can_ask_at_once()
    {
        string other = await OtherSourceAsync();
        string first = State.ActiveScope!.StoreKey;
        AskedRead<string> asked = new(static () => Task.CompletedTask);
        await using ScopedRead<string> read = new(State, context.Failures, static (_, _) => Task.FromResult<string?>("page"), static () => Task.CompletedTask, asked.Forget);
        await read.StartAsync(firstRender: true);

        List<Pending> measures = [];
        async Task<string> MeasureAsync(StudioScope scope, CancellationToken token)
        {
            Pending pending = new(scope, token);
            measures.Add(pending);
            return (await pending.Task.Bounded())!;
        }

        Task left = asked.RunAsync(read, MeasureAsync);
        await asked.RunAsync(read, MeasureAsync);
        measures.Should().ContainSingle("a second press does nothing");

        await SwitchToAsync(other);
        measures[0].Token.IsCancellationRequested.Should().BeTrue();
        asked.Running.Should().BeFalse("nothing runs for the scope on screen");

        // Back on the scope it was asked for: what ended there is neither an answer nor a failure of the page.
        await SwitchToAsync(first);
        Task again = asked.RunAsync(read, MeasureAsync);
        measures[0].Cancel();
        await left;
        read.Error.Should().BeNull();
        asked.Running.Should().BeTrue("the end of the first is not the end of the second");

        measures[1].Answer("sizes");
        await again;
        asked.Answer.Should().Be("sizes");
        asked.Running.Should().BeFalse();
    }

    [Fact]
    public async Task Leaving_the_page_while_it_reads_cancels_silently_and_reads_nothing_more()
    {
        string other = await OtherSourceAsync();
        ScopedRead<string> read = Make();
        Task start = read.StartAsync(firstRender: true);

        await read.DisposeAsync();
        await read.DisposeAsync();

        reads[0].Token.IsCancellationRequested.Should().BeTrue();
        int drawn = renders;
        reads[0].Cancel();
        await start;

        read.Error.Should().BeNull();
        renders.Should().Be(drawn, "a page that is gone is not drawn");

        await SwitchToAsync(other);
        await read.RefreshAsync();
        reads.Should().ContainSingle("it no longer listens, and it no longer reads");
    }
}
