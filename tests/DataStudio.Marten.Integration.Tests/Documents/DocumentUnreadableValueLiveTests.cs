using DataStudio.Marten.Services.Query;
using DataStudio.Postgres.Services.Query;
using DataStudio.Marten.Services.Documents;

using Marten;
using Marten.Schema;

using Npgsql;

namespace DataStudio.Marten.Integration.Tests.Documents;

/// <summary>A document of two tenants, one document of which holds values its members' types cannot read.</summary>
public sealed class UnreadableDoc
{
    public Guid Id { get; set; }

    public DateTime Born { get; set; }

    public decimal Amount { get; set; }

    public bool Flag { get; set; }

    public int Count { get; set; }
}

/// <summary>A document whose <c>Version</c> Marten keeps in <c>mt_version</c>.</summary>
public sealed class VersionedDoc
{
    public Guid Id { get; set; }

    [Version]
    public Guid Version { get; set; }

    public string Name { get; set; } = string.Empty;
}

/// <summary>
/// REVIEW-PL-7 F2 and N2: a comparison that meets a stored value it cannot read as its type is answered with a sentence naming the term and the
/// type, never with Postgres' message, which quotes the value from whichever document it was reading; and a <c>json:</c> sort on a member Marten
/// stores in a metadata column orders by that column.
/// </summary>
public class DocumentUnreadableValueLiveTests(DocumentUnreadableValueLiveTests.Fixture fixture)
    : MartenTestBase(fixture), IClassFixture<DocumentUnreadableValueLiveTests.Fixture>
{
    private const int PerTenant = 20;
    private const int VersionedCount = 200;

    /// <summary>The store: two tenants of twenty documents, one of tenant b patched, and two hundred versioned documents.</summary>
    /// <param name="postgres">The assembly's container.</param>
    public sealed class Fixture(PostgresFixture postgres) : MartenClassFixture(postgres)
    {
        /// <inheritdoc />
        protected override bool SeedSampleData => false;

        /// <inheritdoc />
        protected override void ConfigureStore(StoreOptions options)
        {
            options.Schema.For<UnreadableDoc>().MultiTenanted();
            options.Schema.For<VersionedDoc>();
        }

        /// <inheritdoc />
        protected override async Task SeedAsync()
        {
            foreach (string tenant in new[] { "a", "b" })
            {
                await using IDocumentSession session = Marten.Store.LightweightSession(tenant);

                for (var i = 0; i < PerTenant; i++)
                {
                    session.Store(new UnreadableDoc { Id = Guid.NewGuid(), Born = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(i), Amount = i, Flag = i % 2 == 0, Count = i });
                }

                await session.SaveChangesAsync();
            }

            await using (IDocumentSession session = Marten.Store.LightweightSession())
            {
                for (var i = 0; i < VersionedCount; i++)
                {
                    session.Store(new VersionedDoc { Id = Guid.NewGuid(), Name = "v" + i });
                }

                await session.SaveChangesAsync();
            }

            await using NpgsqlConnection connection = await Postgres.OpenAsync();
            await using NpgsqlCommand patch = new(
                $"update \"{Schema}\".mt_doc_unreadabledoc set data = jsonb_set(jsonb_set(jsonb_set(jsonb_set(data, '{{Born}}', '\"abc\"'), '{{Amount}}', '\"n/a\"'), '{{Flag}}', '\"maybe\"'), '{{When}}', '\"abc\"') " +
                $"where id = (select id from \"{Schema}\".mt_doc_unreadabledoc where tenant_id = 'b' order by id limit 1)",
                connection);

            (await patch.ExecuteNonQueryAsync()).Should().Be(1);

            await using NpgsqlCommand analyze = new(
                $"analyze \"{Schema}\".mt_doc_unreadabledoc; analyze \"{Schema}\".mt_doc_versioneddoc", connection);

            await analyze.ExecuteNonQueryAsync();
        }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string KeyOf(string path) => DocumentColumnKeys.KeyFor(new DocumentColumn.JsonPath(path.Split('.')));

    private async Task<DocumentPage> SearchAsync(string search, string? tenant)
    {
        using var documents = Documents();

        return await documents.Service.ListAsync(
            tenant is null ? Scope : MartenFixture.ScopeFor(tenant),
            "unreadabledoc",
            new DocumentListRequest { Search = search, PageSize = 100, RunAnyway = true },
            Token);
    }

    private static void AssertSentence(DocumentPage page, string expected)
    {
        page.State.Should().Be(DocumentListState.Failed);
        page.Error.Should().Be(expected);

        var everything = string.Join(
            '\n',
            new[] { page.Error, page.Suggestion, page.Sql }
                .Concat(page.Verdict.Chips.SelectMany(static x => new[] { x.Text, x.Reason, x.Suggestion })));

        everything.Should().NotContain("abc").And.NotContain("n/a").And.NotContain("maybe")
            .And.NotContain("invalid input syntax").And.NotContain("timestamp with time zone");
    }

    private static string One(string member, string kind, string term) =>
        "A document holds a value of " + member + " that is not " + kind + ", so the term \"" + term + "\" could not compare it and the search did not run. "
        + "The value is not shown: Postgres may have read it in a document this page does not list. "
        + "To find such documents, match " + member + " as text (" + member + " ~ …), or leave the term out.";

    /// <summary>(a) Site 1 on 2.0: a mapped member is compared as text there (there is no typed form to fall back from), and the page names the term.</summary>
    [PostgresFact]
    public async Task A_date_search_over_a_value_that_is_not_a_date_names_the_term_and_never_the_value()
    {
        DocumentPage page = await SearchAsync("Born >= 2026-01-01", "b");

        // The chip's own text is what the sentence quotes.
        var term = DocumentDataService.DescribePredicate(SearchGrammar.Parse("Born >= 2026-01-01").Predicates[0]);

        AssertSentence(page, One("Born", "a date and time", term));

        // Pasted into the report.
        TestContext.Current.SendDiagnosticMessage("(a) page.Error = " + page.Error);
    }

    /// <summary>(b) A number and a boolean.</summary>
    [PostgresFact]
    public async Task A_number_search_and_a_boolean_search_are_named_the_same_way()
    {
        AssertSentence(await SearchAsync("Amount > 5", "b"), One("Amount", "a number", "Amount > 5"));
        AssertSentence(await SearchAsync("Flag = true", "b"), One("Flag", "true or false", "Flag = true"));
    }

    /// <summary>(c) Site 1: a text-form statement with no typed form to fall back from.</summary>
    [PostgresFact]
    public async Task A_text_form_statement_with_no_typed_form_is_answered_at_the_first_read()
    {
        var term = DocumentDataService.DescribePredicate(SearchGrammar.Parse("When >= 2026-01-01").Predicates[0]);

        AssertSentence(await SearchAsync("When >= 2026-01-01", "b"), One("When", "a date and time", term));
    }

    /// <summary>(d) Two casting terms.</summary>
    [PostgresFact]
    public async Task Two_casting_terms_are_named_together()
    {
        var born = DocumentDataService.DescribePredicate(SearchGrammar.Parse("Born >= 2026-01-01").Predicates[0]);

        AssertSentence(
            await SearchAsync("Born >= 2026-01-01 Amount > 5", "b"),
            "A document holds a value that one of the terms \"" + born + "\", \"Amount > 5\" cannot read as the type it compares, so the search did not run. "
            + "The value is not shown: Postgres may have read it in a document this page does not list. "
            + "Leave the terms out one at a time to find which one.");
    }

    /// <summary>(e) With no tenant in scope the store as a whole gives the same sentence, and a tenant whose documents are all readable does not fail.</summary>
    [PostgresFact]
    public async Task The_store_as_a_whole_gives_the_same_sentence()
    {
        var term = DocumentDataService.DescribePredicate(SearchGrammar.Parse("Born >= 2026-01-01").Predicates[0]);

        AssertSentence(await SearchAsync("Born >= 2026-01-01", null), One("Born", "a date and time", term));

        DocumentPage readable = await SearchAsync("Born >= 2026-01-01", "a");

        readable.Error.Should().BeNull();
        readable.Rows.Should().HaveCount(PerTenant);
    }

    /// <summary>(f) N2: a <c>json:</c> sort on a member Marten stores in <c>mt_version</c> orders by that column and walks exactly.</summary>
    [PostgresFact]
    public async Task A_sort_on_a_member_stored_in_a_metadata_column_orders_by_that_column()
    {
        using var documents = Documents();
        var key = KeyOf("Version");

        DocumentPage first = await documents.Service.ListAsync(
            Scope, "versioneddoc", new DocumentListRequest { SortKey = key, Direction = SortDirection.Ascending, PageSize = 50, RunAnyway = true }, Token);

        first.Error.Should().BeNull();
        first.SortKey.Should().Be(key);

        string slice = first.Sql[first.Sql.IndexOf("order by", StringComparison.Ordinal)..first.Sql.IndexOf("limit", StringComparison.Ordinal)];

        slice.Should().Contain("d.\"mt_version\"").And.NotContain("#>>");
        first.Verdict.Chips.Last(static x => x.Kind == SearchChipKind.Sort).Reason.Should().Contain("mt_version");

        List<string> walked = [];
        DocumentKeysetCursor? cursor = null;

        for (var i = 0; i < 20; i++)
        {
            DocumentPage page = await documents.Service.ListAsync(
                Scope, "versioneddoc", new DocumentListRequest { SortKey = key, Direction = SortDirection.Ascending, PageSize = 50, Cursor = cursor, RunAnyway = true }, Token);

            page.Error.Should().BeNull();
            page.SortKey.Should().Be(key);
            walked.AddRange(page.Rows.Select(static x => x.Id));

            if (!page.HasMore)
            {
                break;
            }

            cursor = page.NextCursor;
        }

        walked.Should().HaveCount(VersionedCount);
        walked.Should().OnlyHaveUniqueItems();

        List<string> expected = [];

        await using (NpgsqlConnection connection = await Postgres.OpenAsync(Token))
        {
            await using NpgsqlCommand select = new($"select id from \"{Schema}\".mt_doc_versioneddoc order by mt_version, id", connection);
            await using NpgsqlDataReader reader = await select.ExecuteReaderAsync(Token);

            while (await reader.ReadAsync(Token))
            {
                expected.Add(reader.GetGuid(0).ToString("D"));
            }
        }

        walked.Select(static x => Guid.Parse(x).ToString("D")).Should().Equal(expected);
    }
}
