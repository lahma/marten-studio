using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Npgsql;

using DataStudio.Postgres.Tests.Components;

namespace DataStudio.Postgres.Tests.Database;

/// <summary>
/// What a page says of a failure it did not expect, and what the server log then has: the exception whole, under event 9238, whenever the sentence withholds its words,
/// a Warning once per window and Debug in between.
/// </summary>
public sealed class PageFailuresTests : IAsyncDisposable
{
    private const string Secret = "Host=db;Password=pg-secret did not answer";

    private readonly PostgresComponentContext context = new();
    private readonly CapturedLog log = new();
    private readonly PageFailures failures;

    public PageFailuresTests() => failures = new PageFailures(context.Services.GetRequiredService<IDatabaseSettings>(), log, new StudioLogThrottle());

    public ValueTask DisposeAsync() => context.DisposeAsync();

    [Fact]
    public void An_exception_of_the_applications_code_is_said_by_its_type_and_logged_whole()
    {
        InvalidOperationException host = new(Secret);

        failures.Words("Tables", host).Should().Be("InvalidOperationException was thrown; event 9238 in the server log says why");

        Line line = log.Lines.Should().ContainSingle().Subject;
        line.Exception.Should().BeSameAs(host);
        line.Level.Should().Be(LogLevel.Warning);
        line.EventId.Should().Be(9238);
        line.Text.Should().Contain("Tables").And.NotContain("pg-secret", "the template says where, and the exception beside it what");
    }

    [Fact]
    public void A_refusal_of_the_database_is_said_by_its_code_and_logged_whole()
    {
        PostgresException refusal = new("relation \"payroll.salaries\" does not exist", "ERROR", "ERROR", "42P01");

        failures.Words("Tables", refusal).Should().Contain("(42P01)").And.NotContain("payroll");
        failures.Words("Tables", new ArgumentException("payroll", refusal)).Should().Be("ArgumentException (42P01) was thrown; event 9238 in the server log says why");

        failures.Words("Tables", new NpgsqlException("Failed to connect to 10.0.0.7:5432")).Should().Be("The database could not be reached");

        log.Lines.Should().HaveCount(3).And.OnlyContain(static x => x.EventId == 9238);
    }

    [Fact]
    public void A_sentence_of_the_studios_is_said_as_it_is_and_not_logged()
    {
        failures.Words("Tables", new StudioRefusedException("Choose a tenant first.")).Should().Be("Choose a tenant first.");
        failures.Words("Tables", StudioSentence.NotFound("No data source is registered under 'x'.")).Should().Be("No data source is registered under 'x'.");

        log.Lines.Should().BeEmpty("what throws a sentence has logged or audited what there is to say");
    }

    [Fact]
    public void A_page_that_polls_warns_once_and_another_page_or_kind_of_failure_warns_for_itself()
    {
        failures.Words("Tables", new InvalidOperationException(Secret));
        failures.Words("Tables", new InvalidOperationException(Secret));
        failures.Words("Tables", new ArgumentException(Secret));
        failures.Words("Sessions", new InvalidOperationException(Secret));

        log.Lines.Select(static x => x.Level).Should().Equal(LogLevel.Warning, LogLevel.Debug, LogLevel.Warning, LogLevel.Warning);
    }

    private sealed record Line(int EventId, LogLevel Level, string Text, Exception? Exception);

    private sealed class CapturedLog : ILogger<PageFailures>
    {
        public List<Line> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(new Line(eventId.Id, logLevel, formatter(state, exception), exception));
    }
}
