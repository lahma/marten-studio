using System.Data.Common;

using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird.Tests.Console;

/// <summary>
/// The read of the monitoring tables comes after a statement's rows are in hand, so no failure of it may lose them: only the visitor's own cancel stops the run there.
/// </summary>
public class FirebirdConsoleFiguresTests
{
    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(TimeoutException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(NullReferenceException))]
    [InlineData(typeof(OperationCanceledException))]
    public async Task A_failed_read_of_the_figures_gives_none_and_throws_nothing(Type failure)
    {
        var (reads, plan) = await FirebirdConsoleRunner.ReadStatementAsync(
            _ => Task.FromException<DbDataReader>((Exception) Activator.CreateInstance(failure)!), withPlan: true, CancellationToken.None, CancellationToken.None);

        reads.Should().BeNull();
        plan.Should().BeNull();
    }

    [Fact]
    public async Task A_time_limit_that_passes_at_the_figures_gives_none_and_keeps_the_run()
    {
        using CancellationTokenSource limit = new();
        await limit.CancelAsync();

        var (reads, _) = await FirebirdConsoleRunner.ReadStatementAsync(
            static token => Task.FromCanceled<DbDataReader>(token), withPlan: false, limit.Token, CancellationToken.None);

        reads.Should().BeNull();
    }

    [Fact]
    public async Task The_visitors_own_cancel_still_stops_the_run()
    {
        using CancellationTokenSource visitor = new();
        await visitor.CancelAsync();

        Func<Task> read = () => FirebirdConsoleRunner.ReadStatementAsync(
            static token => Task.FromCanceled<DbDataReader>(token), withPlan: false, visitor.Token, visitor.Token);

        await read.Should().ThrowAsync<OperationCanceledException>();
    }
}
