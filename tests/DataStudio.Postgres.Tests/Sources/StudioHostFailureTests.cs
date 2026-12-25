using System.Data.Common;
using System.Net.Sockets;

using DataStudio.Database.Services;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services;
using DataStudio.Postgres.Services.Postgres;

using Microsoft.Extensions.Logging;

using Npgsql;

namespace DataStudio.Postgres.Tests.Sources;

/// <summary>
/// H1b's rule for a host's own failure, now written over <c>DbException</c> and the module's own words (<c>DatabaseText.HostRefusedReadLead</c>), so that a module
/// on another driver says it too: a failure that carries a SQLSTATE says the lead and the state and withholds the rest; any other database failure says the
/// connection failed; the studio's own sentences are said as they are; and of anything else the type alone.
/// </summary>
public class StudioHostFailureTests
{
    private const string Schema = "tenant_directory";

    [Fact]
    public void A_postgres_refusal_says_its_lead_and_state_and_withholds_its_own_words()
    {
        PostgresException refusal = new("relation \"" + Schema + ".salaries\" does not exist", "ERROR", "ERROR", "42P01");

        string said = StudioHostFailure.Words(refusal, PostgresText.Instance);

        said.Should().Be("Postgres refused a read (42P01); its own words are withheld: the schemas they may name could not be checked for you");
        said.Should().NotContain(Schema);
    }

    [Fact]
    public void Any_database_failure_that_carries_a_state_says_the_lead_of_the_words_it_is_given()
    {
        string said = StudioHostFailure.Words(new FakeDbException("23505", "duplicate key in " + Schema), PostgresText.Instance);

        said.Should().StartWith(PostgresText.Instance.HostRefusedReadLead + " (23505); its own words are withheld");
        said.Should().NotContain(Schema);
    }

    [Fact]
    public void A_plain_database_failure_with_no_state_says_the_connection_failed()
    {
        string said = StudioHostFailure.Words(new FakeDbException(null, "could not connect to " + Schema), PostgresText.Instance);

        said.Should().Be("the database could not be reached");
    }

    [Fact]
    public void A_driver_failure_that_is_not_a_refusal_says_the_connection_failed()
    {
        StudioHostFailure.Words(new NpgsqlException("connection reset by " + Schema), PostgresText.Instance)
            .Should().Be("the database could not be reached");
    }

    [Fact]
    public void The_studios_own_timeout_sentence_is_said_as_it_is()
    {
        StudioSourceTimeoutException timeout = new("The host's list of databases did not answer in 5 seconds.", new OperationCanceledException());

        StudioHostFailure.Words(timeout, PostgresText.Instance).Should().Be(timeout.Message);
    }

    [Fact]
    public void Of_anything_else_the_type_alone_is_said_and_the_event_where_one_is_logged()
    {
        KeyNotFoundException host = new("The given key 'Host=db;Password=pg-secret' was not present in the dictionary.");

        StudioHostFailure.Words(host, PostgresText.Instance).Should().Be("KeyNotFoundException was thrown");
        StudioHostFailure.Words(host, PostgresText.Instance, loggedAs: 9213).Should().Be("KeyNotFoundException was thrown; event 9213 in the server log says why");
    }

    [Fact]
    public void An_exception_that_wraps_a_refusal_is_said_by_its_type_and_the_state_of_the_refusal()
    {
        PostgresException refusal = new("duplicate key value violates \"" + Schema + "_pk\"", "ERROR", "ERROR", "23505");
        InvalidOperationException wrap = new("Saving to " + Schema + " failed", new InvalidOperationException("and again", refusal));

        StudioHostFailure.Words(wrap, PostgresText.Instance, loggedAs: 9238).Should().Be("InvalidOperationException (23505) was thrown; event 9238 in the server log says why");
    }

    /// <summary>What was not a read is no refused read: the audit names the type, with the code where the exception is the database's refusal itself.</summary>
    [Fact]
    public void Of_what_was_not_a_read_the_type_and_the_code_are_said()
    {
        PostgresException refusal = new("duplicate key value violates \"" + Schema + "_pk\"", "ERROR", "ERROR", "23505");

        StudioHostFailure.Thrown(refusal, PostgresText.Instance, loggedAs: 9201).Should().Be("PostgresException (23505) was thrown; event 9201 in the server log says why");
        StudioHostFailure.Thrown(new NpgsqlException("connection reset by " + Schema), PostgresText.Instance, loggedAs: null).Should().Be("NpgsqlException was thrown");
    }

    /// <summary>A service that catches whatever comes says the type, and event 9239 has the words: a Warning once in the window, with the names of the address bounded.</summary>
    [Fact]
    public void A_service_says_the_type_and_logs_the_exception_as_9239_a_warning_once_in_the_window()
    {
        CapturedLog log = new();
        StudioLogThrottle throttle = new();
        InvalidOperationException host = new("Host=db;Password=pg-secret");

        string Said(string store) => StudioHostFailure.LoggedWords(host, PostgresText.Instance, log, throttle, "list the streams", store, "main");

        Said("default").Should().Be("InvalidOperationException was thrown; event 9239 in the server log says why");
        Said("default");
        Said("other\nstore");

        log.Lines.Select(static x => (x.EventId, x.Level)).Should().Equal((9239, LogLevel.Warning), (9239, LogLevel.Debug), (9239, LogLevel.Warning));
        log.Lines.Should().OnlyContain(x => ReferenceEquals(x.Exception, host));
        log.Lines[0].Text.Should().Be("Data Studio could not list the streams in source default, database main");
        log.Lines[2].Text.Should().NotContain("\n", "a name of the address is escaped before the log has it");
    }

    [Fact]
    public void A_service_says_the_studios_own_sentence_as_it_is_and_logs_nothing()
    {
        CapturedLog log = new();

        StudioHostFailure.LoggedWords(new StudioSentenceException("A sentence of the studio's."), PostgresText.Instance, log, throttle: null, "list the streams", "default", "main")
            .Should().Be("A sentence of the studio's.");

        log.Lines.Should().BeEmpty();
    }

    [Fact]
    public void Words_that_follow_a_colon_are_a_line_of_their_own_with_a_capital() =>
        StudioHostFailure.AsLine("the database could not be reached").Should().Be("The database could not be reached");

    /// <summary>Where a page shows Postgres' and the driver's own words, it shows those and no others: what the application's own connection code threw is still said by its type.</summary>
    [Fact]
    public void The_words_a_statements_page_shows_are_the_drivers_and_the_sockets_alone()
    {
        PostgresFailure.Words(new PostgresException("relation \"x\" does not exist", "ERROR", "ERROR", "42P01"), PostgresText.Instance).Should().Be("42P01: relation \"x\" does not exist");
        PostgresFailure.Words(new NpgsqlException("Failed to connect to 10.0.0.1:5432"), PostgresText.Instance).Should().Be("Failed to connect to 10.0.0.1:5432");
        PostgresFailure.Words(new SocketException((int) SocketError.HostNotFound), PostgresText.Instance).Should().NotContain("SocketException");
        PostgresFailure.Words(new InvalidOperationException("Host=db;Password=pg-secret"), PostgresText.Instance, loggedAs: 9237)
            .Should().Be("InvalidOperationException was thrown; event 9237 in the server log says why");
    }

    [Fact]
    public void The_studios_own_sentences_are_said_as_they_are_whatever_their_type()
    {
        StudioHostFailure.Words(new StudioSentenceException("A sentence of the studio's."), PostgresText.Instance, loggedAs: 9213).Should().Be("A sentence of the studio's.");
        StudioHostFailure.Words(StudioSentence.NotFound("No data source is registered under 'x'."), PostgresText.Instance).Should().Be("No data source is registered under 'x'.");
    }

    [Fact]
    public void A_sentence_of_the_studios_that_is_a_drivers_exception_by_type_is_said_as_it_is()
    {
        StudioConnectionsBusyException busy = new(4, TimeSpan.FromSeconds(2));

        StudioHostFailure.Words(busy, PostgresText.Instance).Should().Be(busy.Message).And.NotBe("the database could not be reached");
    }

    [Fact]
    public void Unwrap_gives_the_host_failure_a_wrap_carries_and_leaves_a_timeout_wrapped()
    {
        KeyNotFoundException host = new("its own words");

        StudioHostFailure.Unwrap(new StudioStoreUnavailableException("tenants", "could not list", "data source", host)).Should().BeSameAs(host);

        StudioStoreUnavailableException timeoutWrap = new(
            "tenants", "timed out", "data source", new StudioSourceTimeoutException("slow", new OperationCanceledException()));

        StudioHostFailure.Unwrap(timeoutWrap).Should().BeSameAs(timeoutWrap);
        StudioHostFailure.Unwrap(host).Should().BeSameAs(host);
    }

    private sealed record Line(int EventId, LogLevel Level, string Text, Exception? Exception);

    private sealed class CapturedLog : ILogger
    {
        public List<Line> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(new Line(eventId.Id, logLevel, formatter(state, exception), exception));
    }

    /// <summary>A driver failure of no known driver: it may carry a SQLSTATE, or none.</summary>
    private sealed class FakeDbException(string? sqlState, string message) : DbException(message)
    {
        public override string? SqlState => sqlState;
    }
}
