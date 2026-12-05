using DataStudio.Database.Services.Query;
using DataStudio.Sqlite.Services.Database;

namespace DataStudio.Sqlite.Tests.SqlConsole;

/// <summary>What a visitor reads of an error (P205B): SQLite's own message for the codes that are the visitor's own words, a sentence only for every code a path or a name could ride in.</summary>
public class SqliteConsoleErrorTests
{
    private const string Secret = "unable to open database file: /srv/private/customers.db";

    [Theory]
    [InlineData(1, "SQLITE_ERROR")]
    [InlineData(9, "SQLITE_INTERRUPT")]
    [InlineData(18, "SQLITE_TOOBIG")]
    [InlineData(23, "SQLITE_AUTH")]
    public void The_codes_that_are_the_visitors_own_words_say_sqlites_message(int code, string state)
    {
        SqlError error = SqliteConsoleErrors.From(code, "near \"selec\": syntax error");

        error.SqlState.Should().Be(state);
        error.MessageText.Should().Be("near \"selec\": syntax error");
    }

    [Theory]
    [InlineData(14, "SQLITE_CANTOPEN", "The database file could not be opened.")]
    [InlineData(26, "SQLITE_NOTADB", "SQLite says the database file is damaged or is not a database.")]
    [InlineData(11, "SQLITE_CORRUPT", "SQLite says the database file is damaged or is not a database.")]
    [InlineData(10, "SQLITE_IOERR", "SQLite hit an input or output error reading the database file.")]
    [InlineData(5, "SQLITE_BUSY", "The database file stayed locked by another connection for the 2 s the studio waits, so the read gave up.")]
    [InlineData(6, "SQLITE_LOCKED", "A table of this shared-cache database is locked by another connection, so the read gave up.")]
    [InlineData(13, "SQLITE_FULL", "SQLite could not run the statement (SQLITE_FULL).")]
    [InlineData(19, "SQLITE_CONSTRAINT", "SQLite could not run the statement (SQLITE_CONSTRAINT).")]
    [InlineData(266, "SQLITE_IOERR", "SQLite hit an input or output error reading the database file.")]
    public void Every_other_code_says_a_sentence_only_because_a_path_or_a_name_can_ride_in_sqlites_message(int code, string state, string sentence)
    {
        SqlError error = SqliteConsoleErrors.From(code, Secret);

        error.MessageText.Should().Be(sentence);
        error.MessageText.Should().NotContain("/srv").And.NotContain("customers");
        error.SqlState.Should().Be(state);
    }

    [Fact]
    public void A_connection_that_could_not_be_made_says_a_sentence_whatever_sqlite_said()
    {
        SqlError error = SqliteConsoleErrors.FromConnection(14);

        error.SqlState.Should().Be("SQLITE_CANTOPEN");
        error.MessageText.Should().Be("The database could not be opened for the statement (SQLITE_CANTOPEN).");
    }

    [Fact]
    public void A_message_is_bounded_because_a_token_of_a_statement_can_be_as_long_as_the_statement()
    {
        SqlError error = SqliteConsoleErrors.From(1, "unrecognized token: \"" + new string('x', 50_000));

        error.MessageText.Length.Should().BeLessThanOrEqualTo(1001);
        error.MessageText.Should().EndWith("…");
    }

    [Fact]
    public void An_empty_message_of_a_code_that_says_it_is_a_sentence_too()
    {
        SqliteConsoleErrors.From(1, "  ").MessageText.Should().Be("SQLite could not run the statement (SQLITE_ERROR).");
    }
}
