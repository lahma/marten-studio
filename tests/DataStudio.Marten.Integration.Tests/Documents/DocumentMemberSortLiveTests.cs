using System.Text.RegularExpressions;

using DataStudio.Database.Services.Query;
using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Documents;

using Marten;
using Marten.Schema;

using Npgsql;

namespace DataStudio.Marten.Integration.Tests.Documents;

/// <summary>A nested member.</summary>
public sealed class MemberSortAddress
{
    public string City { get; set; } = string.Empty;
}

/// <summary>A document with a member of each shape the Documents list sorts by: indexed, not indexed, missing on half the documents.</summary>
public sealed class MemberSortDoc
{
    public Guid Id { get; set; }

    public int Number { get; set; }

    public DateTime Date { get; set; }

    public DateTime Born { get; set; }

    public string Name { get; set; } = string.Empty;

    public int? Opt { get; set; }

    public string Status { get; set; } = string.Empty;

    public MemberSortAddress Address { get; set; } = new();
}

/// <summary>A document the fall-back test patches, so no other test reads a value that is not of its member's type.</summary>
public sealed class MemberSortDirtyDoc
{
    public Guid Id { get; set; }

    public DateTime Born { get; set; }

    public int Count { get; set; }
}

/// <summary>A document whose <c>Number</c> the store duplicates into a column.</summary>
public sealed class MemberSortDupDoc
{
    public Guid Id { get; set; }

    public int Number { get; set; }
}

/// <summary>
/// zc9x: the Documents list sorts a member the store's mapping declares by its typed value, so the computed index the store declares serves an
/// ascending sort. Results are Marten's own (LINQ, in the test: the studio never runs it), keyset paging is exact, the plan uses the index, and a
/// value that is not of the member's type falls back to the text forms with a word to say so.
/// </summary>
public class DocumentMemberSortLiveTests(DocumentMemberSortLiveTests.Fixture fixture)
    : MartenTestBase(fixture), IClassFixture<DocumentMemberSortLiveTests.Fixture>
{
    private const int Count = 20_000;
    private const int PageSize = 100;
    private const int WalkPageSize = 400;

    private static readonly DateTime Origin = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>The store with every shape declared and 20,000 documents, analysed.</summary>
    /// <param name="postgres">The assembly's container.</param>
    public sealed class Fixture(PostgresFixture postgres) : MartenClassFixture(postgres)
    {
        /// <inheritdoc />
        protected override bool SeedSampleData => false;

        /// <inheritdoc />
        protected override void ConfigureStore(StoreOptions options)
        {
            options.Schema.For<MemberSortDoc>()
                .Index(x => x.Number)
                .Index(x => x.Date)
                .Index(x => x.Opt)
                .Index(x => x.Status)
                .Index(x => x.Address.City);

            options.Schema.For<MemberSortDirtyDoc>();
            options.Schema.For<MemberSortDupDoc>().Duplicate(x => x.Number);
        }

        /// <inheritdoc />
        protected override async Task SeedAsync()
        {
            await Marten.Store.BulkInsertAsync(
                [.. Enumerable.Range(0, Count).Select(static n => new MemberSortDoc
                {
                    Id = Guid.NewGuid(),
                    Number = n % 1000,
                    Date = Origin.AddMinutes(n * 5),
                    Born = Origin.AddMinutes(n * 7 % 100_000),
                    Name = "name" + n,
                    Opt = n % 2 == 0 ? n % 500 : null,
                    Status = "s" + n % 5,
                    Address = new MemberSortAddress { City = "city" + n % 2000 },
                })]);

            await Marten.Store.BulkInsertAsync(
                [.. Enumerable.Range(0, 30).Select(static n => new MemberSortDirtyDoc { Id = Guid.NewGuid(), Born = Origin.AddDays(n), Count = n })]);

            await Marten.Store.BulkInsertAsync(
                [.. Enumerable.Range(0, 2_000).Select(static n => new MemberSortDupDoc { Id = Guid.NewGuid(), Number = n % 100 })]);

            await using NpgsqlConnection connection = await Postgres.OpenAsync();
            await using NpgsqlCommand analyze = new(
                $"analyze \"{Schema}\".mt_doc_membersortdoc; analyze \"{Schema}\".mt_doc_membersortdirtydoc; analyze \"{Schema}\".mt_doc_membersortdupdoc", connection);

            await analyze.ExecuteNonQueryAsync();
        }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string KeyOf(string path) => DocumentColumnKeys.KeyFor(new DocumentColumn.JsonPath(path.Split('.')));

    private static SortDirection Of(bool descending) => descending ? SortDirection.Descending : SortDirection.Ascending;

    private static IEnumerable<(string Path, Func<IQueryable<MemberSortDoc>, IOrderedQueryable<MemberSortDoc>> Ascending, Func<IQueryable<MemberSortDoc>, IOrderedQueryable<MemberSortDoc>> Descending)> Members() =>
    [
        ("Number", static q => q.OrderBy(x => x.Number), static q => q.OrderByDescending(x => x.Number)),
        ("Date", static q => q.OrderBy(x => x.Date), static q => q.OrderByDescending(x => x.Date)),
        ("Born", static q => q.OrderBy(x => x.Born), static q => q.OrderByDescending(x => x.Born)),
        ("Name", static q => q.OrderBy(x => x.Name), static q => q.OrderByDescending(x => x.Name)),
        ("Status", static q => q.OrderBy(x => x.Status), static q => q.OrderByDescending(x => x.Status)),
        ("Address.City", static q => q.OrderBy(x => x.Address.City), static q => q.OrderByDescending(x => x.Address.City)),
        ("Opt", static q => q.OrderBy(x => x.Opt), static q => q.OrderByDescending(x => x.Opt)),
    ];

    public static TheoryData<int> MemberIndexes => [.. Enumerable.Range(0, 7)];

    /// <summary>Every member but <c>Opt</c>, which Marten's own descending order puts first and the list puts last.</summary>
    public static TheoryData<int> DescendingMemberIndexes => [.. Enumerable.Range(0, 6)];

    private async Task<List<string>> WalkAsync(string alias, string sortKey, SortDirection direction, int pages, int pageSize = PageSize, string? search = null)
    {
        using var documents = Documents();

        List<string> ids = [];
        DocumentKeysetCursor? cursor = null;

        for (var i = 0; i < pages; i++)
        {
            DocumentPage page = await documents.Service.ListAsync(
                Scope, alias, new DocumentListRequest { SortKey = sortKey, Direction = direction, Cursor = cursor, PageSize = pageSize, Search = search }, Token);

            page.Error.Should().BeNull();
            page.State.Should().Be(DocumentListState.Loaded);
            page.SortKey.Should().Be(sortKey);
            ids.AddRange(page.Rows.Select(static x => x.Id));

            if (!page.HasMore)
            {
                break;
            }

            cursor = page.NextCursor;
        }

        return ids;
    }

    /// <summary>(a) The first three keyset pages' ids, ascending, are Marten's own ordering with the id tie-break.</summary>
    [PostgresTheory]
    [MemberData(nameof(MemberIndexes))]
    public async Task Ascending_the_first_pages_are_the_order_Marten_gives(int index)
    {
        (string path, Func<IQueryable<MemberSortDoc>, IOrderedQueryable<MemberSortDoc>> ascending, _) = Members().ElementAt(index);

        List<string> actual = await WalkAsync("membersortdoc", KeyOf(path), SortDirection.Ascending, 3);

        await using IQuerySession session = Store.QuerySession();
        IReadOnlyList<Guid> expected = await ascending(session.Query<MemberSortDoc>()).ThenBy(x => x.Id).Take(3 * PageSize).Select(x => x.Id).ToListAsync(Token);

        actual.Select(Guid.Parse).Should().Equal(expected, path);
    }

    /// <summary>(a) Descending, on members every document has, is Marten's descending order with the id tie-break.</summary>
    [PostgresTheory]
    [MemberData(nameof(DescendingMemberIndexes))]
    public async Task Descending_the_first_pages_are_Martens_reversed_order(int index)
    {
        (string path, _, Func<IQueryable<MemberSortDoc>, IOrderedQueryable<MemberSortDoc>> descending) = Members().ElementAt(index);

        List<string> actual = await WalkAsync("membersortdoc", KeyOf(path), SortDirection.Descending, 3);

        await using IQuerySession session = Store.QuerySession();
        IReadOnlyList<Guid> expected = await descending(session.Query<MemberSortDoc>()).ThenBy(x => x.Id).Take(3 * PageSize).Select(x => x.Id).ToListAsync(Token);

        actual.Select(Guid.Parse).Should().Equal(expected, path);
    }

    /// <summary>(a) A descending sort keeps the documents without the member last, which Marten's own <c>OrderByDescending</c> does not.</summary>
    [PostgresFact]
    public async Task Descending_a_member_half_the_documents_lack_puts_the_missing_ones_last()
    {
        List<string> actual = await WalkAsync("membersortdoc", KeyOf("Opt"), SortDirection.Descending, 100, WalkPageSize);

        await using IQuerySession session = Store.QuerySession();
        IReadOnlyList<Guid> present = await session.Query<MemberSortDoc>().Where(x => x.Opt != null).OrderByDescending(x => x.Opt).ThenBy(x => x.Id).Select(x => x.Id).ToListAsync(Token);
        IReadOnlyList<Guid> missing = await session.Query<MemberSortDoc>().Where(x => x.Opt == null).OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(Token);

        missing.Should().HaveCount(Count / 2);
        actual.Select(Guid.Parse).Should().Equal([.. present, .. missing]);
    }

    /// <summary>(b) A keyset walk repeats no id and skips none, at a tie boundary, inside the NULLs and across into them; and equals offset paging.</summary>
    [PostgresTheory]
    [InlineData("Number", false)]
    [InlineData("Opt", false)]
    [InlineData("Date", true)]
    public async Task A_keyset_walk_visits_every_document_once_and_equals_offset_paging(string path, bool descending)
    {
        SortDirection direction = Of(descending);
        List<string> walked = await WalkAsync("membersortdoc", KeyOf(path), direction, 100, WalkPageSize);

        walked.Should().HaveCount(Count);
        walked.Should().OnlyHaveUniqueItems();

        // Offset paging, as far as the studio's offset cap goes.
        using var documents = Documents();
        List<string> offset = [];

        for (var start = 0; start < 10_000; start += WalkPageSize)
        {
            DocumentPage page = await documents.Service.ListAsync(
                Scope, "membersortdoc", new DocumentListRequest { SortKey = KeyOf(path), Direction = direction, PageSize = WalkPageSize, UseOffsetPaging = true, Offset = start }, Token);

            page.Error.Should().BeNull();
            offset.AddRange(page.Rows.Select(static x => x.Id));
        }

        offset.Should().Equal(walked.Take(10_000));
    }

    /// <summary>The statement the page builds for a JSON-path sort, as <c>ListAsync</c> does, for the plan.</summary>
    private async Task<(string Plan, string Sql)> ExplainAsync(string path, SortDirection direction)
    {
        IDocumentType mapping = Store.Options.FindOrResolveDocumentType(typeof(MemberSortDoc));
        var table = DocumentTableInfo.FromDocumentType(mapping);
        var sort = new DocumentColumn.JsonPath(path.Split('.'));

        await using NpgsqlConnection connection = await Postgres.OpenAsync(Token);
        IReadOnlyList<StoreIndex> indexes = await IndexesAsync(connection);
        var context = new DocumentDataService.CollectionContext(table, mapping, typeof(MemberSortDoc), null, true, null);
        SortMember? sortMember = DocumentDataService.ResolveSortMember(context, indexes, [], sort, direction);

        sortMember.Should().NotBeNull();

        DocumentQueryBuilder.TryBuildList(
                table, new DocumentListQuery { Sort = sort, Direction = direction, PageSize = PageSize + 1, Columns = [sort] }, out NpgsqlCommand? command, out _, null, sortMember)
            .Should().BeTrue();

        using (command)
        {
            string sql = command!.CommandText;

            command.Connection = connection;
            command.CommandText = "explain (format json) " + sql;

            return ((string)(await command.ExecuteScalarAsync(Token))!, sql);
        }
    }

    private async Task<IReadOnlyList<StoreIndex>> IndexesAsync(NpgsqlConnection connection)
    {
        await using NpgsqlCommand command = new("select indexname, indexdef from pg_indexes where schemaname = @s and tablename = 'mt_doc_membersortdoc'", connection);

        command.Parameters.AddWithValue("s", Schema);

        List<StoreIndex> indexes = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);

        while (await reader.ReadAsync(Token))
        {
            indexes.Add(new StoreIndex(reader.GetString(0), reader.GetString(1)));
        }

        return indexes;
    }

    private static IEnumerable<string> NodeTypes(string plan) => Regex.Matches(plan, "\"Node Type\": \"([^\"]+)\"").Select(static x => x.Groups[1].Value);

    /// <summary>(c) An ascending sort reads the declared index, a date's through Marten's function; descending the inline cast and no function.</summary>
    [PostgresFact]
    public async Task The_plan_of_an_ascending_sort_uses_the_declared_index_and_a_descending_one_the_inline_cast()
    {
        (string number, string numberSql) = await ExplainAsync("Number", SortDirection.Ascending);
        (string date, string dateSql) = await ExplainAsync("Date", SortDirection.Ascending);
        (string dateDescending, string dateDescendingSql) = await ExplainAsync("Date", SortDirection.Descending);

        TestContext.Current.SendDiagnosticMessage("Number asc: " + string.Join(" > ", NodeTypes(number)));
        TestContext.Current.SendDiagnosticMessage("Date asc: " + string.Join(" > ", NodeTypes(date)));
        TestContext.Current.SendDiagnosticMessage("Date desc: " + string.Join(" > ", NodeTypes(dateDescending)));

        number.Should().Contain("idx_number");
        numberSql.Should().Contain("CAST(");
        date.Should().Contain("idx_date");
        dateSql.Should().Contain("mt_immutable_timestamp");
        dateDescendingSql.Should().NotContain("mt_immutable_").And.Contain("CAST(");
    }

    /// <summary>(e) The sort chip: green for an indexed ascending sort, amber descending, red with the line for a member no index starts with.</summary>
    [PostgresFact]
    public async Task The_sort_chip_says_which_order_the_index_serves()
    {
        using var documents = Documents();

        async Task<SearchChip> ChipAsync(string path, SortDirection direction)
        {
            DocumentPage page = await documents.Service.ListAsync(
                Scope, "membersortdoc", new DocumentListRequest { SortKey = KeyOf(path), Direction = direction, PageSize = PageSize }, Token);

            page.Error.Should().BeNull();

            return page.Verdict.Chips.Last(static x => x.Kind == SearchChipKind.Sort);
        }

        SearchChip green = await ChipAsync("Number", SortDirection.Ascending);
        SearchChip amber = await ChipAsync("Number", SortDirection.Descending);
        SearchChip red = await ChipAsync("Born", SortDirection.Ascending);

        green.Level.Should().Be(IndexVerdictLevel.Green, green.Reason);
        amber.Level.Should().Be(IndexVerdictLevel.Amber, amber.Reason);
        red.Level.Should().Be(IndexVerdictLevel.Red, red.Reason);
        red.Suggestion.Should().Contain("Index(x => x.Born)");
    }

    /// <summary>(d) A value that is not of the member's type: the page reads the text forms once, says so, and shows no value.</summary>
    [PostgresFact]
    public async Task A_value_not_of_the_members_type_falls_back_to_text_and_says_so()
    {
        await using (NpgsqlConnection connection = await Postgres.OpenAsync(Token))
        {
            await using NpgsqlCommand patch = new(
                $"update \"{Schema}\".mt_doc_membersortdirtydoc set data = jsonb_set(jsonb_set(data, '{{Born}}', '\"abc\"'), '{{Count}}', '3.5') where id = (select id from \"{Schema}\".mt_doc_membersortdirtydoc order by id limit 1)",
                connection);

            (await patch.ExecuteNonQueryAsync(Token)).Should().Be(1);
        }

        using var documents = Documents();

        // The search: Count has no index, so its filter is red and runs only when asked to. The typed form reads 3.5 as an integer and fails;
        // the text form the studio had before reads it as a number. (A date search cannot show this: the form it had before casts "abc" as well.)
        DocumentPage searched = await documents.Service.ListAsync(
            Scope, "membersortdirtydoc", new DocumentListRequest { Search = "Count >= 5", PageSize = PageSize, RunAnyway = true }, Token);

        searched.Error.Should().BeNull();
        searched.State.Should().Be(DocumentListState.Loaded);
        searched.Rows.Should().NotBeEmpty();
        searched.Verdict.Chips.Select(static x => x.Kind).Should().Equal(SearchChipKind.Predicate, SearchChipKind.Predicate, SearchChipKind.Sort);
        searched.Verdict.Chips[1].Text.Should().Be("as text");
        searched.Verdict.Chips[1].Level.Should().Be(IndexVerdictLevel.Amber);
        searched.Verdict.FilterLevel.Should().Be(IndexVerdictLevel.Red);
        AssertNoValue(searched);

        // The sort: ordered by Born, no search.
        DocumentPage sorted = await documents.Service.ListAsync(
            Scope, "membersortdirtydoc", new DocumentListRequest { SortKey = KeyOf("Born"), Direction = SortDirection.Ascending, PageSize = PageSize }, Token);

        sorted.Error.Should().BeNull();
        sorted.State.Should().Be(DocumentListState.Loaded);
        sorted.Rows.Should().HaveCount(30);
        sorted.Verdict.Chips.Should().ContainSingle().Which.Kind.Should().Be(SearchChipKind.Sort);
        sorted.Verdict.Chips[0].Level.Should().Be(IndexVerdictLevel.Red);
        sorted.Verdict.Chips[0].Reason.Should().StartWith(DocumentDataService.TextFallbackSentence).And.Contain("Sorting by Born as text reads and sorts the whole collection.");
        sorted.Verdict.FilterLevel.Should().Be(IndexVerdictLevel.Green);
        AssertNoValue(sorted);
    }

    /// <summary>REVIEW-PL-7 F3: a hand-edited cursor is an unusable cursor, not a document that is not of its member's type.</summary>
    [PostgresFact]
    public async Task A_cursor_not_of_the_members_type_is_refused_as_a_cursor()
    {
        using var documents = Documents();

        DocumentPage page = await documents.Service.ListAsync(
            Scope,
            "membersortdoc",
            new DocumentListRequest { SortKey = KeyOf("Number"), Direction = SortDirection.Ascending, PageSize = PageSize, Cursor = new DocumentKeysetCursor("abc", Guid.NewGuid().ToString("D")) },
            Token);

        page.State.Should().Be(DocumentListState.Failed);
        page.Error.Should().Be("The page cursor's sort value 'abc' does not fit the column it orders by.");
        page.Verdict.Chips.Should().NotContain(static x => x.Reason.Contains("not of its member's type", StringComparison.Ordinal));
    }

    private static void AssertNoValue(DocumentPage page)
    {
        page.Sql.Should().NotContain("CAST").And.NotContain("mt_immutable_");
        page.WhatIf.Should().BeEmpty();

        foreach (SearchChip chip in page.Verdict.Chips)
        {
            chip.Text.Should().NotContain("abc");
            chip.Reason.Should().NotContain("abc").And.NotContain("22007");
            (chip.Suggestion ?? string.Empty).Should().NotContain("abc");
        }

        (page.Error ?? string.Empty).Should().NotContain("abc");
        (page.Suggestion ?? string.Empty).Should().NotContain("abc");
    }

    /// <summary>(f) A duplicated member sorts by its column, under the key the visitor clicked, and its keyset walks.</summary>
    [PostgresFact]
    public async Task A_duplicated_member_sorts_by_its_column()
    {
        using var documents = Documents();

        DocumentPage first = await documents.Service.ListAsync(
            Scope, "membersortdupdoc", new DocumentListRequest { SortKey = KeyOf("Number"), Direction = SortDirection.Ascending, PageSize = 100 }, Token);

        first.Error.Should().BeNull();
        first.SortKey.Should().Be(KeyOf("Number"));

        string order = first.Sql[first.Sql.IndexOf("order by", StringComparison.Ordinal)..first.Sql.IndexOf("limit", StringComparison.Ordinal)];

        order.Should().Contain("d.\"number\"").And.NotContain("#>>");
        first.Verdict.Chips.Last(static x => x.Kind == SearchChipKind.Sort).Level.Should().Be(IndexVerdictLevel.Green);

        List<string> walked = await WalkAsync("membersortdupdoc", KeyOf("Number"), SortDirection.Ascending, 100);

        walked.Should().HaveCount(2_000);
        walked.Should().OnlyHaveUniqueItems();

        await using IQuerySession session = Store.QuerySession();
        IReadOnlyList<Guid> expected = await session.Query<MemberSortDupDoc>().OrderBy(x => x.Number).ThenBy(x => x.Id).Select(x => x.Id).ToListAsync(Token);

        walked.Select(Guid.Parse).Should().Equal(expected);
    }
}
