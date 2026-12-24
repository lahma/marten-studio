using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Postgres.Services.Database;

using Npgsql;

namespace DataStudio.Postgres.Tests.Database;

/// <summary>
/// What the shared kit's SQLite-driven features must never change for Postgres (REVIEW-2E R7): the locator is <c>ctid</c> and it never opens a row - a row moves with every update, so a link to
/// one names nothing for long - and a key, as the engine carries and shows it, is the text it always was, in every place the kit asks.
/// </summary>
public class EngineInvariantsTests
{
    private static readonly PostgresEngine Engine = PostgresEngine.ForRole();

    private static CatalogRelation Relation(DatabaseObjectKind kind) =>
        new(1, "legacy", "things", kind, 10, 8192, false, true, false, true, 0, null, null, false);

    [Theory]
    [InlineData("Table")]
    [InlineData("MaterializedView")]
    public void The_locator_is_ctid_and_a_ctid_never_opens_a_row(string kind)
    {
        RowLocator locator = Engine.LocatorFor(Relation(Enum.Parse<DatabaseObjectKind>(kind)))!;

        locator.Name.Should().Be("ctid");
        Engine.LocatorName.Should().Be("ctid");
        locator.Stable.Should().BeFalse();
        locator.OpensRows.Should().BeFalse("a ctid moves with every update: a row page, its cells and its references would name the wrong row after one");
    }

    [Theory]
    [InlineData("View")]
    [InlineData("PartitionedTable")]
    [InlineData("ForeignTable")]
    public void A_relation_that_is_not_a_plain_table_has_no_locator_at_all(string kind) =>
        Engine.LocatorFor(Relation(Enum.Parse<DatabaseObjectKind>(kind))).Should().BeNull();

    [Theory]
    [InlineData("")]
    [InlineData("5")]
    [InlineData("i:5")]
    [InlineData("t:x'00ff'")]
    [InlineData("x'00ff'")]
    [InlineData("(0,1)")]
    [InlineData("QuartzScheduler")]
    [InlineData("a b \"c\" 'd'")]
    public void A_key_value_is_whatever_it_is_and_is_shown_and_written_in_a_filter_exactly_as_it_is(string key)
    {
        Engine.IsKeyValue(key).Should().BeTrue("Postgres binds a key by the column's own type, so no text is a stranger to it");
        Engine.PresentKey(key).Should().Be(new KeyPresentation(key, false), "no storage class to strip and nothing to quote");
    }

    [Theory]
    [InlineData("42", "Number")]
    [InlineData("2.5", "Number")]
    [InlineData("Inf", "Number")]
    [InlineData("true", "Boolean")]
    [InlineData("x'cafe' (2 bytes)", "Text")]
    [InlineData("hello", "Text")]
    public void A_cells_key_is_its_text_as_it_is(string text, string kindName)
    {
        SqlCellKind kind = Enum.Parse<SqlCellKind>(kindName);

        Engine.KeyFromCell(new SqlCell(text, kind, false, text.Length)).Should().Be(text);

        // A cell that carries an exact value (an engine whose print is shorter than the value) does not change what Postgres says: its text is exact.
        Engine.KeyFromCell(new SqlCell(text, kind, false, text.Length, Exact: "0.30000000000000004")).Should().Be(text);
    }

    [Theory]
    [InlineData("55000", false, "Never refreshed")]
    [InlineData("42501", false, "No privilege to read these rows")]
    [InlineData("57014", false, "The read timed out")]
    [InlineData("42704", true, "Row-level security stopped the read")]
    [InlineData("42704", false, "The read failed")]
    [InlineData("55P03", false, "The table is locked")]
    [InlineData("42P01", false, "The table changed under this page")]
    [InlineData("42703", false, "The table changed under this page")]
    [InlineData("22003", false, "A value does not fit its column")]
    [InlineData("22P02", true, "A value does not fit its column")]
    [InlineData("XX000", false, "The read failed")]
    [InlineData("", false, "The read failed")]
    public void A_failed_reads_headline_is_what_it_was_before_the_engine_said_it(string sqlState, bool rowSecurity, string title) =>
        Engine.FailureTitle(new TableRowError(sqlState, "a sentence", null), rowSecurity).Should().Be(title);

    /// <summary>
    /// What the browser says of a read of the catalog that failed: the server's sentence with its code and the driver's, both without the schemas the visitor may not see;
    /// the studio's own as it is; and of anything else the type, for the words of the application's code can hold a connection string.
    /// </summary>
    [Fact]
    public void A_failure_of_the_catalog_is_said_in_the_databases_words_the_studios_or_by_its_type()
    {
        HashSet<string> withheld = ["payroll"];
        PostgresException refused = new("permission denied for schema payroll", "ERROR", "ERROR", "42501");

        Engine.DescribeCatalogFailure(refused, null).Should().Be("42501 permission denied for schema payroll");
        Engine.DescribeCatalogFailure(refused, withheld).Should().StartWith("42501 permission denied").And.NotContain("payroll");
        Engine.DescribeCatalogFailure(new NpgsqlException("Failed to connect"), withheld).Should().Be("Failed to connect");
        Engine.DescribeCatalogFailure(new StudioSourceTimeoutException("stopped within 30 s", new OperationCanceledException()), withheld).Should().Be("stopped within 30 s");

        foreach (IReadOnlySet<string>? gate in new[] { null, withheld })
        {
            Engine.DescribeCatalogFailure(new InvalidOperationException("Host=db;Password=pg-secret"), gate).Should().Be("InvalidOperationException was thrown");
            Engine.DescribeCatalogFailure(new TimeoutException("Host=db;Password=pg-secret"), gate).Should().Be("TimeoutException was thrown");
        }
    }
}
