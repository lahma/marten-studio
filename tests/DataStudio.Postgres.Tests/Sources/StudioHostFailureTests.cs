using System.Data.Common;

using DataStudio.Database.Services;
using DataStudio.Postgres.Services.Postgres;

using Npgsql;

namespace DataStudio.Postgres.Tests.Sources;

/// <summary>
/// H1b's rule for a host's own failure, now written over <c>DbException</c> and the module's own words (<c>DatabaseText.HostRefusedReadLead</c>), so that a module
/// on another driver says it too: a failure that carries a SQLSTATE says the lead and the state and withholds the rest; any other database failure says the
/// connection failed; the studio's own timeout sentence is said as it is; and anything else is the host's own sentence, escaped and bounded.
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
    public void Anything_else_is_the_hosts_own_sentence_escaped_and_bounded()
    {
        KeyNotFoundException host = new(new string('x', 10_000) + "\r\nforged");

        string said = StudioHostFailure.Words(host, PostgresText.Instance);

        said.Should().Be(StudioLogValue.CapText(host.Message));
        said.Length.Should().BeLessThan(host.Message.Length);
        said.Should().NotContain("\r").And.NotContain("\n");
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

    /// <summary>A driver failure of no known driver: it may carry a SQLSTATE, or none.</summary>
    private sealed class FakeDbException(string? sqlState, string message) : DbException(message)
    {
        public override string? SqlState => sqlState;
    }
}
