using System.Data.Common;

using DataStudio.Database.Services;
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
    public void What_a_page_says_the_type_of_goes_to_the_log_whole()
    {
        InvalidOperationException host = new("Host=db;Password=pg-secret did not answer");
        DebugLog log = new();

        StudioHostFailure.Words(host, PostgresText.Instance, log).Should().Be("InvalidOperationException was thrown");
        log.Exceptions.Should().ContainSingle().Which.Should().BeSameAs(host);
    }

    [Fact]
    public void The_studios_own_sentences_are_said_as_they_are_whatever_their_type()
    {
        StudioHostFailure.Words(new StudioSentenceException("A sentence of the studio's."), PostgresText.Instance, loggedAs: 9213).Should().Be("A sentence of the studio's.");
        StudioHostFailure.Words(StudioSentence.NotFound("No data source is registered under 'x'."), PostgresText.Instance).Should().Be("No data source is registered under 'x'.");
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

    /// <summary>The exceptions logged at Debug.</summary>
    private sealed class DebugLog : ILogger
    {
        public List<Exception?> Exceptions { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Debug)
            {
                Exceptions.Add(exception);
            }
        }
    }

    /// <summary>A driver failure of no known driver: it may carry a SQLSTATE, or none.</summary>
    private sealed class FakeDbException(string? sqlState, string message) : DbException(message)
    {
        public override string? SqlState => sqlState;
    }
}
