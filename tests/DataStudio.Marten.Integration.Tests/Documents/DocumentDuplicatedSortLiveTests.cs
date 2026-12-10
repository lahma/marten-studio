using Marten;

using DataStudio.Marten.Services.Documents;
using DataStudio.Marten.Services.Query;
using DataStudio.Postgres.Services.Query;

using Npgsql;

namespace DataStudio.Marten.Integration.Tests.Documents;

/// <summary>
/// A <c>json:</c> sort on a member the store duplicates orders by the member's column, which its index serves.
/// </summary>
/// <remarks>
/// Before 2.0.7 the list sorted the JSON text (<c>d."data" #&gt;&gt; path</c>): numbers came in text order, no index served the
/// sort, and the index verdict called it indexed all the same. The page still reports the key the visitor asked for.
/// </remarks>
public class DocumentDuplicatedSortLiveTests(DocumentDuplicatedSortLiveTests.Fixture fixture)
    : MartenTestBase(fixture), IClassFixture<DocumentDuplicatedSortLiveTests.Fixture>
{
    private const int Total = 2_000;

    private static readonly string JsonKey = DocumentColumnKeys.KeyFor(new DocumentColumn.JsonPath(["Number"]));
    private static readonly string ColumnKey = DocumentColumnKeys.KeyFor(new DocumentColumn.Duplicated("number"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Two thousand documents whose <c>Number</c> is duplicated into an indexed column and repeats.</summary>
    /// <param name="postgres">The assembly's container.</param>
    public sealed class Fixture(PostgresFixture postgres) : MartenClassFixture(postgres)
    {
        /// <inheritdoc />
        protected override bool SeedSampleData => false;

        /// <inheritdoc />
        protected override void ConfigureStore(StoreOptions options) =>
            options.Schema.For<DupSortDoc>().Duplicate(x => x.Number);

        /// <inheritdoc />
        protected override async Task SeedAsync()
        {
            await using (IDocumentSession session = Marten.Store.LightweightSession())
            {
                for (var n = 0; n < Total; n++)
                {
                    session.Store(new DupSortDoc { Id = Guid.NewGuid(), Number = n % 100, Label = "l" + n });
                }

                await session.SaveChangesAsync();
            }

            await using NpgsqlConnection connection = await Postgres.OpenAsync();
            await using var analyze = new NpgsqlCommand($"analyze \"{Schema}\".\"mt_doc_dupsortdoc\"", connection);

            await analyze.ExecuteNonQueryAsync();
        }
    }

    [PostgresFact]
    public async Task A_json_sort_on_a_duplicated_member_orders_by_its_column_and_pages_like_marten()
    {
        using var documents = Documents();

        DocumentPage first = await documents.Service.ListAsync(
            Scope,
            "dupsortdoc",
            new DocumentListRequest { PageSize = 100, SortKey = JsonKey, Direction = SortDirection.Ascending },
            Token);

        first.State.Should().Be(DocumentListState.Loaded, first.Error);
        first.SortKey.Should().Be(JsonKey, "the page reports the key the visitor asked for");

        var orderBy = OrderBy(first.Sql);
        orderBy.Should().Contain("d.\"number\"").And.NotContain("#>>");

        SearchChip sortChip = first.Verdict.Chips.Last(x => x.Kind == SearchChipKind.Sort);
        sortChip.Level.Should().Be(IndexVerdictLevel.Green);

        List<string> walked = await WalkAsync(documents.Service, JsonKey, SortDirection.Ascending);

        await using IQuerySession query = Marten.Store.QuerySession();
        List<string> expected = [.. (await query.Query<DupSortDoc>().OrderBy(x => x.Number).ThenBy(x => x.Id).ToListAsync(Token))
            .Select(x => x.Id.ToString())];

        walked.Should().OnlyHaveUniqueItems().And.HaveCount(Total);
        walked.Should().Equal(expected);

        orderBy.Should().StartWith("order by d.\"number\" nulls last, d.\"id\"");
    }

    [PostgresFact]
    public async Task A_descending_json_sort_walks_like_marten()
    {
        using var documents = Documents();

        List<string> walked = await WalkAsync(documents.Service, JsonKey, SortDirection.Descending);

        await using IQuerySession query = Marten.Store.QuerySession();
        List<string> expected = [.. (await query.Query<DupSortDoc>().OrderByDescending(x => x.Number).ThenBy(x => x.Id).ToListAsync(Token))
            .Select(x => x.Id.ToString())];

        walked.Should().OnlyHaveUniqueItems().And.HaveCount(Total);
        walked.Should().Equal(expected);
    }

    [PostgresFact]
    public async Task Offset_paging_by_the_json_key_equals_the_walk()
    {
        using var documents = Documents();

        List<string> walked = await WalkAsync(documents.Service, JsonKey, SortDirection.Ascending);
        List<string> byOffset = [];

        for (var page = 0; page < 10; page++)
        {
            DocumentPage read = await documents.Service.ListAsync(
                Scope,
                "dupsortdoc",
                new DocumentListRequest
                {
                    PageSize = 100,
                    SortKey = JsonKey,
                    Direction = SortDirection.Ascending,
                    UseOffsetPaging = true,
                    Offset = page * 100,
                },
                Token);

            read.State.Should().Be(DocumentListState.Loaded, read.Error);
            byOffset.AddRange(read.Rows.Select(x => x.Id));
        }

        byOffset.Should().Equal(walked.Take(1_000));
    }

    [PostgresFact]
    public async Task The_columns_own_header_key_gives_the_same_ids_and_keeps_its_own_key()
    {
        using var documents = Documents();

        DocumentPage own = await documents.Service.ListAsync(
            Scope, "dupsortdoc", new DocumentListRequest { PageSize = 100, SortKey = ColumnKey }, Token);

        own.State.Should().Be(DocumentListState.Loaded, own.Error);
        own.SortKey.Should().Be(ColumnKey);

        List<string> viaJson = await WalkAsync(documents.Service, JsonKey, SortDirection.Ascending);
        List<string> viaColumn = await WalkAsync(documents.Service, ColumnKey, SortDirection.Ascending);

        viaColumn.Should().Equal(viaJson);
    }

    [PostgresFact]
    public async Task A_member_that_is_not_duplicated_keeps_the_json_text_sort()
    {
        using var documents = Documents();

        DocumentPage page = await documents.Service.ListAsync(
            Scope,
            "dupsortdoc",
            new DocumentListRequest { PageSize = 100, SortKey = DocumentColumnKeys.KeyFor(new DocumentColumn.JsonPath(["Label"])) },
            Token);

        page.State.Should().Be(DocumentListState.Loaded, page.Error);
        OrderBy(page.Sql).Should().Contain("#>>");
    }

    private static string OrderBy(string sql)
    {
        var at = sql.IndexOf("order by", StringComparison.OrdinalIgnoreCase);

        at.Should().BeGreaterThanOrEqualTo(0, sql);

        var end = sql.IndexOf("limit", at, StringComparison.OrdinalIgnoreCase);

        return end < 0 ? sql[at..] : sql[at..end];
    }

    private async Task<List<string>> WalkAsync(IDocumentDataService service, string sortKey, SortDirection direction)
    {
        List<string> ids = [];
        DocumentKeysetCursor? cursor = null;

        for (var page = 0; page < 30; page++)
        {
            DocumentPage read = await service.ListAsync(
                Scope,
                "dupsortdoc",
                new DocumentListRequest { PageSize = 100, SortKey = sortKey, Direction = direction, Cursor = cursor },
                Token);

            read.State.Should().Be(DocumentListState.Loaded, read.Error);
            ids.AddRange(read.Rows.Select(x => x.Id));

            if (!read.HasMore)
            {
                break;
            }

            cursor = read.NextCursor;
        }

        return ids;
    }
}

/// <summary>A document with a duplicated number and a label that is not.</summary>
public sealed class DupSortDoc
{
    /// <summary>The identity.</summary>
    public Guid Id { get; set; }

    /// <summary>Duplicated into a column of its own, with an index.</summary>
    public int Number { get; set; }

    /// <summary>Left in the JSON.</summary>
    public string Label { get; set; } = string.Empty;
}
