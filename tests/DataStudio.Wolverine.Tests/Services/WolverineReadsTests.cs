using System.Net.Sockets;

using DataStudio.Database.Services;
using DataStudio.Marten.Tests.Support;
using DataStudio.Postgres.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>The read runner (D57): the query timeout, the kinds of failure as values of the result, the caller's cancellation, and event 9721 once per window per store and kind.</summary>
public class WolverineReadsTests
{
    private const string Store = "wolverinedb://postgresql/localhost/app/wolverine";

    private static WolverineReads Runner(CapturingLoggerProvider log, ManualTimeProvider? clock = null, TimeSpan? timeout = null) =>
        new(
            Options.Create(new WolverineModuleOptions { QueryTimeout = timeout ?? TimeSpan.FromSeconds(30) }),
            log.CreateFactory().CreateLogger<WolverineReads>(),
            new StudioLogThrottle(clock ?? new ManualTimeProvider()));

    [Fact]
    public async Task A_read_that_answers_is_a_value_and_logs_nothing()
    {
        using CapturingLoggerProvider log = new();

        WolverineReadResult<int> result = await Runner(log).RunAsync(Store, static _ => Task.FromResult(7), TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeTrue();
        result.Value.Should().Be(7);
        result.Failure.Should().BeNull();
        log.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task A_read_that_outlasts_the_query_timeout_is_timed_out_and_its_token_is_cancelled()
    {
        using CapturingLoggerProvider log = new();
        CancellationToken seen = default;

        WolverineReadResult<int> result = await Runner(log, timeout: TimeSpan.FromMilliseconds(50)).RunAsync<int>(
            Store,
            async token =>
            {
                seen = token;
                await Task.Delay(Timeout.Infinite, token);
                return 0;
            },
            TestContext.Current.CancellationToken);

        result.Failure.Should().Be(WolverineReadFailure.TimedOut);
        seen.IsCancellationRequested.Should().BeTrue();
        log.Entries.Should().ContainSingle().Which.EventId.Id.Should().Be(9721);
    }

    [Fact]
    public async Task A_member_that_takes_no_token_is_waited_on_under_the_timeout()
    {
        using CapturingLoggerProvider log = new();
        TaskCompletionSource never = new();

        // The shape of IMessageStoreAdmin.FetchCountsAsync: a task the runner cannot cancel, waited on with WaitAsync.
        WolverineReadResult<int> result = await Runner(log, timeout: TimeSpan.FromMilliseconds(50)).RunAsync<int>(
            Store,
            async token =>
            {
                await never.Task.WaitAsync(token);
                return 0;
            },
            TestContext.Current.CancellationToken);

        result.Failure.Should().Be(WolverineReadFailure.TimedOut);
    }

    public static TheoryData<string, Func<Exception>, string> Failures => new()
    {
        { "missing tables", static () => new FakeDbException("42P01"), "MissingTables" },
        { "missing tables, wrapped", static () => new InvalidOperationException("wrapped", new FakeDbException("42P01")), "MissingTables" },
        { "a socket error", static () => new SocketException(10061), "Unreachable" },
        { "a database error with no SQLSTATE", static () => new FakeDbException(null), "Unreachable" },
        { "a command that ran out of time", static () => new FakeDbException(null, new TimeoutException()), "TimedOut" },
        { "another SQLSTATE", static () => new FakeDbException("42501"), "Failed" },
        { "anything else", static () => new InvalidOperationException("boom"), "Failed" },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task A_failure_is_a_value_with_its_kind_and_never_an_exception(string case_, Func<Exception> thrown, string expected)
    {
        using CapturingLoggerProvider log = new();

        WolverineReadResult<int> result = await Runner(log).RunAsync<int>(Store, _ => throw thrown(), TestContext.Current.CancellationToken);

        result.Failure.Should().Be(Enum.Parse<WolverineReadFailure>(expected), case_);
        result.Succeeded.Should().BeFalse();
        log.Entries.Should().ContainSingle().Which.EventId.Id.Should().Be(9721);
    }

    [Fact]
    public async Task The_callers_own_cancellation_propagates_and_is_not_a_failure()
    {
        using CapturingLoggerProvider log = new();
        using CancellationTokenSource caller = new();
        await caller.CancelAsync();

        await FluentActions.Awaiting(() => Runner(log).RunAsync(Store, static _ => Task.FromResult(1), caller.Token)).Should().ThrowAsync<OperationCanceledException>();

        using CancellationTokenSource later = new();
        Task<WolverineReadResult<int>> running = Runner(log).RunAsync<int>(
            Store,
            async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return 0;
            },
            later.Token);

        await later.CancelAsync();

        await FluentActions.Awaiting(() => running).Should().ThrowAsync<OperationCanceledException>();
        log.Entries.Should().BeEmpty("the visitor leaving is not a failure of the store");
    }

    [Fact]
    public async Task A_failure_is_a_warning_once_per_window_per_store_and_kind_and_debug_between()
    {
        using CapturingLoggerProvider log = new();
        ManualTimeProvider clock = new();
        WolverineReads runner = Runner(log, clock);

        for (int i = 0; i < 3; i++)
        {
            await runner.RunAsync<int>(Store, static _ => throw new FakeDbException("42P01"), TestContext.Current.CancellationToken);
        }

        // Another store, and another kind, are told in their own right.
        await runner.RunAsync<int>("wolverinedb://postgresql/localhost/other/wolverine", static _ => throw new FakeDbException("42P01"), TestContext.Current.CancellationToken);
        await runner.RunAsync<int>(Store, static _ => throw new InvalidOperationException("boom"), TestContext.Current.CancellationToken);

        log.Entries.Select(static x => x.Level).Should().Equal(LogLevel.Warning, LogLevel.Debug, LogLevel.Debug, LogLevel.Warning, LogLevel.Warning);

        clock.Advance(StudioLogThrottle.Window + TimeSpan.FromSeconds(1));
        await runner.RunAsync<int>(Store, static _ => throw new FakeDbException("42P01"), TestContext.Current.CancellationToken);

        log.Entries[^1].Level.Should().Be(LogLevel.Warning);
        log.Entries.Should().OnlyContain(static x => x.EventId.Id == 9721);
        log.Entries[0].Message.Should().Contain(Store).And.Contain("MissingTables");
    }
}
