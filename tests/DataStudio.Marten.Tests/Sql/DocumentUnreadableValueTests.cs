using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Documents;
using DataStudio.Marten.Services.Query;

using Marten.Schema;

using Npgsql;

namespace DataStudio.Marten.Tests.Sql;

/// <summary>A document with one of each kind a comparison casts, a duplicated int and a <c>[Version]</c> member the store keeps in a metadata column.</summary>
internal class UnreadableValueDoc
{
    public Guid Id { get; set; }

    [Version]
    public Guid Version { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Number { get; set; }

    public decimal Amount { get; set; }

    public DateTime Born { get; set; }

    public bool Flag { get; set; }
}

/// <summary>
/// REVIEW-PL-7 F2: a comparison that meets a stored value it cannot read as its type is answered with a sentence naming the term and the type, never
/// with Postgres' message, which quotes the value from whichever document it was reading.
/// </summary>
public class DocumentUnreadableValueTests
{
    private static readonly DocumentTableInfo Table = DocumentTableInfo.FromDocumentType(
        SqlTestStore
            .DocumentType<UnreadableValueDoc>(options =>
                options.Schema.For<UnreadableValueDoc>().Duplicate(x => x.Number).SoftDeleted().MultiTenanted())
            .WithLinqSearchAliasFor("mt_version", nameof(UnreadableValueDoc.Version)));

    private static IReadOnlyList<DocumentPredicate> Parse(string search) => SearchGrammar.Parse(search).Predicates;

    private static string[] Casting(string search) =>
        [.. DocumentQueryBuilder.CastingTerms(Table, Parse(search)).Select(DocumentDataService.DescribePredicate)];

    [Theory]
    [InlineData("Born >= 2026-01-01", true)]
    [InlineData("Flag = true", true)]
    [InlineData("Amount > 3.5", true)]
    [InlineData("Number > 5", false)]
    [InlineData("Number > 3.5", true)]
    [InlineData("Name = Bob", false)]
    [InlineData("Name ~ bo", false)]
    [InlineData("Number = null", false)]
    [InlineData("is:deleted", false)]
    [InlineData("tenant:a", false)]
    [InlineData("id:6d1c5a58-2a09-4a4c-a9b8-5c5f3e4a1b11", false)]
    [InlineData("Version = 6d1c5a58-2a09-4a4c-a9b8-5c5f3e4a1b11", false)]
    [InlineData("Born >= 2026-01-01 Number > 5 Amount < 2", true)]
    public void A_term_is_a_casting_term_exactly_when_the_text_form_casts_it(string search, bool casts)
    {
        IReadOnlyList<DocumentPredicate> predicates = Parse(search);

        using NpgsqlCommand command = DocumentQueryBuilder.BuildList(Table, new DocumentListQuery { Predicates = predicates });
        var sql = command.CommandText;
        var sqlCasts = sql.Contains("::numeric", StringComparison.Ordinal)
            || sql.Contains("::timestamptz", StringComparison.Ordinal)
            || sql.Contains("::boolean", StringComparison.Ordinal);

        (DocumentQueryBuilder.CastingTerms(Table, predicates).Count > 0).Should().Be(casts);
        sqlCasts.Should().Be(casts, "CastingTerms mirrors what Comparison writes with no members: " + sql);
    }

    [Fact]
    public void The_casting_terms_are_kept_in_the_order_they_were_typed()
    {
        Casting("Flag = true Number > 5 Born >= 2026-01-01 Amount > 3.5")
            .Should().Equal("Flag = true", "Born >= " + DocumentDataService.DescribePredicate(Parse("Born >= 2026-01-01")[0]).Split(">= ")[1], "Amount > 3.5");
    }

    [Theory]
    [InlineData("Amount > 3.5", "A document holds a value of Amount that is not a number, so the term \"Amount > 3.5\" could not compare it and the search did not run. The value is not shown: Postgres may have read it in a document this page does not list. To find such documents, match Amount as text (Amount ~ …), or leave the term out.")]
    [InlineData("Flag = true", "A document holds a value of Flag that is not true or false, so the term \"Flag = true\" could not compare it and the search did not run. The value is not shown: Postgres may have read it in a document this page does not list. To find such documents, match Flag as text (Flag ~ …), or leave the term out.")]
    public void One_casting_term_is_named_with_its_type(string search, string expected) =>
        DocumentDataService.UnreadableValueMessage(Table, Parse(search)).Should().Be(expected);

    [Fact]
    public void A_date_term_is_named_as_a_date_and_time()
    {
        IReadOnlyList<DocumentPredicate> predicates = Parse("Born >= 2026-01-01");
        var chip = DocumentDataService.DescribePredicate(predicates[0]);

        DocumentDataService.UnreadableValueMessage(Table, predicates).Should().Be(
            "A document holds a value of Born that is not a date and time, so the term \"" + chip + "\" could not compare it and the search did not run. "
            + "The value is not shown: Postgres may have read it in a document this page does not list. "
            + "To find such documents, match Born as text (Born ~ …), or leave the term out.");
    }

    [Fact]
    public void Two_casting_terms_are_named_together()
    {
        IReadOnlyList<DocumentPredicate> predicates = Parse("Born >= 2026-01-01 Amount > 5");
        var born = DocumentDataService.DescribePredicate(predicates[0]);

        DocumentDataService.UnreadableValueMessage(Table, predicates).Should().Be(
            "A document holds a value that one of the terms \"" + born + "\", \"Amount > 5\" cannot read as the type it compares, so the search did not run. "
            + "The value is not shown: Postgres may have read it in a document this page does not list. "
            + "Leave the terms out one at a time to find which one.");
    }

    [Fact]
    public void No_casting_term_is_the_general_sentence()
    {
        DocumentDataService.UnreadableValueMessage(Table, Parse("Name = Bob")).Should().Be(
            "A document holds a value that this read could not convert to the type it compares, so it did not run. "
            + "The value is not shown: Postgres may have read it in a document this page does not list.");
        DocumentDataService.UnreadableValueMessage(Table, []).Should().Be(DocumentDataService.UnreadableValueSentence);
    }

    private static PostgresException Failure(string sqlState) =>
        new("invalid input syntax for type integer: \"abc\"", "ERROR", "ERROR", sqlState);

    [Theory]
    [InlineData("22P02")]
    [InlineData("22003")]
    [InlineData("22007")]
    [InlineData("22008")]
    public void A_value_failure_never_reaches_the_page_as_postgres_text(string sqlState)
    {
        PostgresException failure = Failure(sqlState);

        DocumentPage page = DocumentDataService.FromPostgres(failure);

        page.Error.Should().Be(DocumentDataService.UnreadableValueSentence);
        page.Error.Should().NotContain("abc").And.NotContain("invalid input syntax");
        DocumentDataService.Describe(failure).Should().Be(DocumentDataService.UnreadableValueSentence);
    }

    [Fact]
    public void Other_failures_keep_their_text()
    {
        DocumentDataService.FromPostgres(Failure("57014")).Error.Should().Contain("query timeout");
        DocumentDataService.FromPostgres(Failure("42P01")).Error.Should().Be("42P01: invalid input syntax for type integer: \"abc\"");
        DocumentDataService.Describe(Failure("42P01")).Should().Be("42P01: invalid input syntax for type integer: \"abc\"");
    }
}
