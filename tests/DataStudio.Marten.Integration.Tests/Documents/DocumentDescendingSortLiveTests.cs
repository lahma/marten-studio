using System.Text.RegularExpressions;

using DataStudio.Marten.Services.Documents;
using DataStudio.Marten.Services.Query;
using DataStudio.Postgres.Services.Query;
using DataStudio.Marten.Internal.Sql;
using DataStudio.Postgres.Internal.Sql;

using Marten;

using Npgsql;

namespace DataStudio.Marten.Integration.Tests.Documents;

/// <summary>A conjoined document with a nullable and a <c>NOT NULL</c> duplicated column.</summary>
public sealed class DescSortDoc
{
    public Guid Id { get; set; }

    public int? Number { get; set; }

    public int Code { get; set; }

    public string Name { get; set; } = string.Empty;
}

/// <summary>
/// REVIEW-PL-7 F1: a descending sort is written in the order the column's index serves where the column allows it (a <c>NOT NULL</c> column, and
/// <c>mt_last_modified</c> and <c>mt_created_at</c>, which Marten fills on every write), keeps <c>nulls last</c> elsewhere, and says Amber where an
/// index serves only the other order. Keyset paging equals offset paging and the database's own order, NULL rows included.
/// </summary>
public class DocumentDescendingSortLiveTests(DocumentDescendingSortLiveTests.Fixture fixture)
    : MartenTestBase(fixture), IClassFixture<DocumentDescendingSortLiveTests.Fixture>
{
    private const int Count = 3_000;
    private const int WalkPageSize = 400;

    /// <summary>The store with 3,000 documents in three tenants, five of them with no <c>mt_last_modified</c>.</summary>
    /// <param name="postgres">The assembly's container.</param>
    public sealed class Fixture(PostgresFixture postgres) : MartenClassFixture(postgres)
    {
        /// <inheritdoc />
        protected override bool SeedSampleData => false;

        /// <inheritdoc />
        protected override void ConfigureStore(StoreOptions options) =>
            options.Schema.For<DescSortDoc>().MultiTenanted().IndexLastModified().Duplicate(x => x.Number).Duplicate(x => x.Code, notNull: true);

        /// <inheritdoc />
        protected override async Task SeedAsync()
        {
            CancellationToken token = TestContext.Current.CancellationToken;

            foreach (string tenant in new[] { "a", "b", "c" })
            {
                await using IDocumentSession session = Marten.Store.LightweightSession(tenant);

                for (var n = 0; n < Count / 3; n++)
                {
                    var at = n * 3 + Array.IndexOf(["a", "b", "c"], tenant);

                    session.Store(new DescSortDoc { Id = Guid.NewGuid(), Number = at % 10 == 0 ? null : at % 100, Code = at % 50, Name = "n" + at });
                }

                await session.SaveChangesAsync(token);
            }

            await using NpgsqlConnection connection = await Postgres.OpenAsync(token);
            await using NpgsqlCommand patch = new(
                $"update \"{Schema}\".mt_doc_descsortdoc set mt_last_modified = null where id in (select id from \"{Schema}\".mt_doc_descsortdoc order by id limit 5); "
                + $"analyze \"{Schema}\".mt_doc_descsortdoc",
                connection);

            await patch.ExecuteNonQueryAsync(token);
        }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly DocumentColumn LastModified = new DocumentColumn.Metadata(DocumentMetadataColumn.LastModified);
    private static readonly DocumentColumn Code = new DocumentColumn.Duplicated("code");
    private static readonly DocumentColumn Number = new DocumentColumn.Duplicated("number");
    private static readonly DocumentColumn Tenant = new DocumentColumn.Metadata(DocumentMetadataColumn.TenantId);

    private async Task<List<string>> WalkAsync(DocumentColumn sort, SortDirection direction, string? tenant = null)
    {
        using var documents = Documents();
        var scope = MartenFixture.ScopeFor(tenant);
        List<string> ids = [];
        DocumentKeysetCursor? cursor = null;

        for (var i = 0; i < 100; i++)
        {
            DocumentPage page = await documents.Service.ListAsync(
                scope,
                "descsortdoc",
                new DocumentListRequest { SortKey = DocumentColumnKeys.KeyFor(sort), Direction = direction, Cursor = cursor, PageSize = WalkPageSize },
                Token);

            page.Error.Should().BeNull();
            page.State.Should().Be(DocumentListState.Loaded);
            ids.AddRange(page.Rows.Select(static x => x.Id));

            if (!page.HasMore)
            {
                break;
            }

            cursor = page.NextCursor;
        }

        return ids;
    }

    private async Task<DocumentPage> FirstPageAsync(DocumentColumn sort, SortDirection direction, string? tenant)
    {
        using var documents = Documents();

        DocumentPage page = await documents.Service.ListAsync(
            MartenFixture.ScopeFor(tenant),
            "descsortdoc",
            new DocumentListRequest { SortKey = DocumentColumnKeys.KeyFor(sort), Direction = direction, PageSize = 50 },
            Token);

        page.Error.Should().BeNull();

        return page;
    }

    private async Task<List<string>> SqlIdsAsync(string orderBy)
    {
        await using NpgsqlConnection connection = await Postgres.OpenAsync(Token);
        await using NpgsqlCommand command = new($"select id from \"{Schema}\".mt_doc_descsortdoc order by {orderBy}", connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);
        List<string> ids = [];

        while (await reader.ReadAsync(Token))
        {
            ids.Add(reader.GetGuid(0).ToString("D"));
        }

        return ids;
    }

    private static SearchChip SortChip(DocumentPage page) => page.Verdict.Chips.Last(static x => x.Kind == SearchChipKind.Sort);

    private static List<string> Normal(IEnumerable<string> ids) => [.. ids.Select(static x => Guid.Parse(x).ToString("D"))];

    /// <summary>(a) <c>mt_last_modified</c> descending: no <c>nulls last</c>, Green, and the walk is the database's own order with the NULL rows first.</summary>
    [PostgresFact]
    public async Task Last_modified_descending_is_written_for_its_index_and_walks_the_databases_order()
    {
        DocumentPage page = await FirstPageAsync(LastModified, SortDirection.Descending, "a");

        page.Sql.Should().Contain("order by d.\"mt_last_modified\" desc, d.\"id\"").And.NotContain("nulls last");
        SortChip(page).Level.Should().Be(IndexVerdictLevel.Green, SortChip(page).Reason);

        List<string> walked = Normal(await WalkAsync(LastModified, SortDirection.Descending));
        List<string> expected = await SqlIdsAsync("mt_last_modified desc, id");

        walked.Should().HaveCount(Count).And.OnlyHaveUniqueItems();
        walked.Should().Equal(expected);
        walked.Take(5).Should().Equal(await SqlIdsAsync("mt_last_modified desc, id limit 5"), "the five rows Marten did not write come first");

        using var documents = Documents();
        List<string> offset = [];

        for (var start = 0; start < 1_000; start += 250)
        {
            DocumentPage next = await documents.Service.ListAsync(
                Scope,
                "descsortdoc",
                new DocumentListRequest { SortKey = DocumentColumnKeys.KeyFor(LastModified), Direction = SortDirection.Descending, PageSize = 250, UseOffsetPaging = true, Offset = start },
                Token);

            next.Error.Should().BeNull();
            offset.AddRange(next.Rows.Select(static x => x.Id));
        }

        Normal(offset).Should().Equal(walked.Take(1_000));
    }

    /// <summary>(b) Ascending is today's statement, with the NULL rows last.</summary>
    [PostgresFact]
    public async Task Last_modified_ascending_keeps_nulls_last()
    {
        DocumentPage page = await FirstPageAsync(LastModified, SortDirection.Ascending, "a");

        page.Sql.Should().Contain("order by d.\"mt_last_modified\" nulls last, d.\"id\"");

        List<string> walked = Normal(await WalkAsync(LastModified, SortDirection.Ascending));

        walked.Should().HaveCount(Count).And.OnlyHaveUniqueItems();
        walked.Should().Equal(await SqlIdsAsync("mt_last_modified nulls last, id"));
    }

    /// <summary>(c) A <c>NOT NULL</c> duplicated column descending: no <c>nulls last</c>, Green, Marten's own order.</summary>
    [PostgresFact]
    public async Task A_not_null_duplicated_column_descending_is_written_for_its_index()
    {
        DocumentPage page = await FirstPageAsync(Code, SortDirection.Descending, "a");

        page.Sql.Should().Contain("order by d.\"code\" desc, d.\"id\"").And.NotContain("nulls last");
        SortChip(page).Level.Should().Be(IndexVerdictLevel.Green, SortChip(page).Reason);

        List<string> walked = Normal(await WalkAsync(Code, SortDirection.Descending));

        await using IQuerySession session = Store.QuerySession();
        IReadOnlyList<Guid> expected = await session.Query<DescSortDoc>().Where(static x => x.AnyTenant())
            .OrderByDescending(static x => x.Code).ThenBy(static x => x.Id).Select(static x => x.Id).ToListAsync(Token);

        walked.Should().Equal(expected.Select(static x => x.ToString("D")));
    }

    /// <summary>(d) A nullable duplicated column keeps <c>nulls last</c>; its descending verdict is Amber where only the ascending order is indexed.</summary>
    [PostgresFact]
    public async Task A_nullable_duplicated_column_descending_keeps_nulls_last_and_says_when_its_index_cannot_serve_it()
    {
        DocumentPage page = await FirstPageAsync(Number, SortDirection.Descending, "a");

        page.Sql.Should().Contain("order by d.\"number\" desc nulls last, d.\"id\"");

        SearchChip chip = SortChip(page);

        TestContext.Current.SendDiagnosticMessage("Number desc chip: " + chip.Level + " - " + chip.Reason);
        chip.Level.Should().Be(IndexVerdictLevel.Amber, chip.Reason);
        chip.Reason.Should().MatchRegex("^The index \\S+ leads with number but cannot give this order \\(descending, with NULLs last\\), so Postgres reads and sorts the whole collection\\.$");
        chip.Suggestion.Should().BeNull();

        List<string> walked = Normal(await WalkAsync(Number, SortDirection.Descending));

        walked.Should().HaveCount(Count).And.OnlyHaveUniqueItems();
        walked.Should().Equal(await SqlIdsAsync("number desc nulls last, id"));
    }

    /// <summary>(e) The tenant column is <c>NOT NULL</c> by the primary key.</summary>
    [PostgresFact]
    public async Task Tenant_descending_is_written_for_its_index()
    {
        DocumentPage page = await FirstPageAsync(Tenant, SortDirection.Descending, null);

        page.Sql.Should().Contain("order by d.\"tenant_id\" desc, d.\"id\"").And.NotContain("nulls last");
        SortChip(page).Level.Should().Be(IndexVerdictLevel.Green, SortChip(page).Reason);

        List<string> walked = Normal(await WalkAsync(Tenant, SortDirection.Descending));

        walked.Should().Equal(await SqlIdsAsync("tenant_id desc, id"));
    }

    /// <summary>(f) The plans: a backward index scan for (a) and (c), a sort of the whole table for (d).</summary>
    [PostgresFact]
    public async Task The_plans_read_the_index_backwards_where_the_order_allows_it()
    {
        string lastModified = await ExplainAsync(LastModified);
        string code = await ExplainAsync(Code);
        string number = await ExplainAsync(Number);

        TestContext.Current.SendDiagnosticMessage("mt_last_modified desc: " + string.Join(" > ", NodeTypes(lastModified)));
        TestContext.Current.SendDiagnosticMessage("code desc: " + string.Join(" > ", NodeTypes(code)));
        TestContext.Current.SendDiagnosticMessage("number desc: " + string.Join(" > ", NodeTypes(number)));

        lastModified.Should().Contain("\"Scan Direction\": \"Backward\"").And.Contain("mt_last_modified");
        code.Should().Contain("\"Scan Direction\": \"Backward\"").And.Contain("code");
        NodeTypes(number).Should().Contain("Sort");
        number.Should().NotContain("\"Scan Direction\": \"Backward\"");
    }

    private static IEnumerable<string> NodeTypes(string plan) => Regex.Matches(plan, "\"Node Type\": \"([^\"]+)\"").Select(static x => x.Groups[1].Value);

    /// <summary>The statement the list builds for a tenant in scope, as <c>ListAsync</c> builds it, explained with sequential scans off so the index is judged on its order.</summary>
    private async Task<string> ExplainAsync(DocumentColumn sort)
    {
        var mapping = Store.Options.FindOrResolveDocumentType(typeof(DescSortDoc));
        await using NpgsqlConnection connection = await Postgres.OpenAsync(Token);
        List<PostgresColumn> columns = [];

        await using (NpgsqlCommand read = new(
                         "select column_name, data_type, udt_name, is_nullable from information_schema.columns where table_schema = @s and table_name = 'mt_doc_descsortdoc' order by ordinal_position",
                         connection))
        {
            read.Parameters.AddWithValue("s", Schema);

            await using NpgsqlDataReader reader = await read.ExecuteReaderAsync(Token);

            while (await reader.ReadAsync(Token))
            {
                columns.Add(new PostgresColumn(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3) == "YES"));
            }
        }

        DocumentTableInfo table = DocumentTableInfo.FromDocumentType(mapping).WithPhysicalColumns(new TableColumns(Schema, "mt_doc_descsortdoc", columns));

        DocumentQueryBuilder.TryBuildList(
                table,
                new DocumentListQuery { Sort = sort, Direction = SortDirection.Descending, PageSize = 51, TenantId = "a", Columns = [sort] },
                out NpgsqlCommand? command,
                out _)
            .Should().BeTrue();

        using (command)
        {
            await using (NpgsqlCommand off = new("set enable_seqscan = off", connection))
            {
                await off.ExecuteNonQueryAsync(Token);
            }

            command!.Connection = connection;
            command.CommandText = "explain (format json) " + command.CommandText;

            return (string)(await command.ExecuteScalarAsync(Token))!;
        }
    }
}
