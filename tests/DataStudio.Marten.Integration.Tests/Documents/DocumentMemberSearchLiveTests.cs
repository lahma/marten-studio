using System.Linq.Expressions;
using System.Text.RegularExpressions;

using DataStudio.Database.Services.Query;
using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Documents;

using Marten;
using Marten.Linq.SoftDeletes;
using Marten.Schema;

using Npgsql;

namespace DataStudio.Marten.Integration.Tests.Documents;

/// <summary>An enum Marten stores as its integer.</summary>
public enum MemberSearchStatus
{
    /// <summary>0.</summary>
    Pending,

    /// <summary>1.</summary>
    Packed,

    /// <summary>2.</summary>
    Sent,

    /// <summary>3.</summary>
    Shipped,

    /// <summary>4.</summary>
    Returned,
}

/// <summary>A nested member.</summary>
public sealed class MemberSearchAddress
{
    public string City { get; set; } = string.Empty;
}

/// <summary>A document with a member of each shape the Documents search compares.</summary>
public sealed class MemberSearchDoc
{
    public Guid Id { get; set; }

    public string? Email { get; set; }

    public int Number { get; set; }

    public string Name { get; set; } = string.Empty;

    public DateTime Date { get; set; }

    public DateTimeOffset Stamp { get; set; }

    public bool Flag { get; set; }

    public Guid Ref { get; set; }

    public MemberSearchStatus Status { get; set; }

    public MemberSearchAddress Address { get; set; } = new();

    public string Color { get; set; } = string.Empty;
}

/// <summary>A conjoined, soft-deleted document, for the tri-state filters beside a member search.</summary>
public sealed class MemberTenantDoc
{
    public Guid Id { get; set; }

    public string Email { get; set; } = string.Empty;
}

/// <summary>
/// 8f7r: the Documents search compares a member the store's mapping declares as Marten does, so the computed index the store declares serves it.
/// Results are Marten's own (LINQ, in the test: the studio never runs it), the plan uses the index, the verdict is green, and a search no index
/// serves still reads through the primary key.
/// </summary>
public class DocumentMemberSearchLiveTests(DocumentMemberSearchLiveTests.Fixture fixture)
    : MartenTestBase(fixture), IClassFixture<DocumentMemberSearchLiveTests.Fixture>
{
    private const int Count = 50_000;
    private const int PageSize = 100;

    private static readonly DateTime Origin = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static Guid RefOf(int n) => new(n, 0, 0, [1, 2, 3, 4, 5, 6, 7, 8]);

    /// <summary>The store with every shape declared and 50,000 documents, analysed.</summary>
    /// <param name="postgres">The assembly's container.</param>
    public sealed class Fixture(PostgresFixture postgres) : MartenClassFixture(postgres)
    {
        /// <inheritdoc />
        protected override bool SeedSampleData => false;

        /// <inheritdoc />
        protected override void ConfigureStore(StoreOptions options)
        {
            options.Schema.For<MemberSearchDoc>()
                .Index(x => x.Email)
                .Index(x => x.Number)
                .Index(x => x.Name, i => i.Casing = ComputedIndex.Casings.Lower)
                .Index(x => x.Date)
                .Index(x => x.Ref)
                .Index(x => x.Address.City)
                .Duplicate(x => x.Color);

            options.Schema.For<MemberTenantDoc>().MultiTenanted().SoftDeleted().Index(x => x.Email);
        }

        /// <inheritdoc />
        protected override async Task SeedAsync()
        {
            await Marten.Store.BulkInsertAsync(
                [.. Enumerable.Range(0, Count).Select(static n => new MemberSearchDoc
                {
                    Id = Guid.NewGuid(),
                    Email = n % 1000 == 7 ? null : "e" + n + "@x",
                    Number = n % 1000,
                    Name = "name" + n,
                    Date = Origin.AddMinutes(n * 5),
                    Stamp = new DateTimeOffset(Origin.AddMinutes(n * 5), TimeSpan.Zero),
                    Flag = n % 2 == 0,
                    Ref = RefOf(n),
                    Status = (MemberSearchStatus)(n % 5),
                    Address = new MemberSearchAddress { City = "city" + n % 2000 },
                    Color = "c" + n % 10,
                })]);

            foreach (string tenant in new[] { "acme", "globex" })
            {
                await using IDocumentSession session = Marten.Store.LightweightSession(tenant);

                for (int i = 0; i < 30; i++)
                {
                    session.Store(new MemberTenantDoc { Id = Guid.NewGuid(), Email = "shared" + i % 3 + "@x" });
                }

                await session.SaveChangesAsync();
            }

            await using (IDocumentSession session = Marten.Store.LightweightSession("acme"))
            {
                foreach (MemberTenantDoc doc in await session.Query<MemberTenantDoc>().Where(x => x.Email == "shared1@x").Take(4).ToListAsync())
                {
                    session.Delete(doc);
                }

                await session.SaveChangesAsync();
            }

            await using NpgsqlConnection connection = await Postgres.OpenAsync();
            await using NpgsqlCommand analyze = new(
                $"analyze \"{Schema}\".mt_doc_membersearchdoc; analyze \"{Schema}\".mt_doc_membertenantdoc", connection);

            await analyze.ExecuteNonQueryAsync();
        }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly DateTime Day = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime LinqDay = DateTime.SpecifyKind(Day, DateTimeKind.Unspecified);

    private static readonly Guid SomeRef = RefOf(12_345);

    private static IEnumerable<(string Search, Expression<Func<MemberSearchDoc, bool>> Linq, string? Index)> Searches() =>
    [
        ("Email = e5@x", static x => x.Email == "e5@x", "idx_email"),
        ("Email = null", static x => x.Email == null, null),
        ("Number = 5", static x => x.Number == 5, "idx_number"),
        ("Number > 990", static x => x.Number > 990, "idx_number"),
        ("Date >= 2026-03-01 Date < 2026-03-02", static x => x.Date >= LinqDay && x.Date < LinqDay.AddDays(1), "idx_date"),
        ("Stamp >= 2026-03-01T00:00:00Z Stamp < 2026-03-01T06:00:00Z", static x => x.Stamp >= new DateTimeOffset(Day) && x.Stamp < new DateTimeOffset(Day.AddHours(6)), null),
        ("Flag = true", static x => x.Flag, null),
        ("Ref = " + SomeRef, static x => x.Ref == SomeRef, "idx_ref"),
        ("Status = Shipped", static x => x.Status == MemberSearchStatus.Shipped, null),
        ("Address.City = city77", static x => x.Address.City == "city77", "idx_address_city"),
        ("Name ~ me4999", static x => x.Name.Contains("me4999", StringComparison.OrdinalIgnoreCase), null),
    ];

    public static TheoryData<int> SearchIndexes => [.. Enumerable.Range(0, 11)];

    /// <summary>Only the searches an index serves, so a case that has nothing to assert is not reported as a pass.</summary>
    public static TheoryData<int> IndexedSearchIndexes => [.. Searches().Select(static (x, i) => (x.Index, i)).Where(static x => x.Index is not null).Select(static x => x.i)];

    /// <summary>(a) Results: the ids the studio lists are the ids Marten's own LINQ finds, in the same order and limit.</summary>
    [PostgresTheory]
    [MemberData(nameof(SearchIndexes))]
    public async Task The_search_finds_what_Marten_finds(int index)
    {
        (string search, Expression<Func<MemberSearchDoc, bool>> linq, _) = Searches().ElementAt(index);

        using var documents = Documents();

        DocumentPage page = await documents.Service.ListAsync(
            Scope, "membersearchdoc", new DocumentListRequest { Search = search, PageSize = PageSize, RunAnyway = true }, Token);

        page.Error.Should().BeNull(search);
        page.Sql.Should().NotContain("\\", "no backslash is written into the statement");

        await using IQuerySession session = Store.QuerySession();
        IReadOnlyList<Guid> expected = await session.Query<MemberSearchDoc>().Where(linq).OrderByDescending(x => x.Id).Take(PageSize).Select(x => x.Id).ToListAsync(Token);

        expected.Should().NotBeEmpty(search);
        page.Rows.Select(static x => Guid.Parse(x.Id)).Should().Equal(expected, search);
    }

    /// <summary>(b) and (c): the plan of the statement the studio runs uses the declared index, and the verdict says so.</summary>
    [PostgresTheory]
    [MemberData(nameof(IndexedSearchIndexes))]
    public async Task A_selective_search_uses_the_declared_index_and_the_verdict_is_green(int index)
    {
        (string search, _, string? expectedIndex) = Searches().ElementAt(index);

        expectedIndex.Should().NotBeNull();

        using var documents = Documents();

        DocumentPage page = await documents.Service.ListAsync(
            Scope, "membersearchdoc", new DocumentListRequest { Search = search, PageSize = PageSize }, Token);

        page.Verdict.FilterLevel.Should().Be(IndexVerdictLevel.Green, search);
        page.State.Should().Be(DocumentListState.Loaded, search);

        string plan = await ExplainAsync(search);

        plan.Should().Contain(expectedIndex, search);
    }

    /// <summary>(d) A search no index serves keeps the primary key's order; the tenant and soft-delete filters give Marten's rows.</summary>
    [PostgresFact]
    public async Task An_unselective_search_keeps_the_primary_key_and_the_tri_state_filters_are_unchanged()
    {
        string plan = await ExplainAsync("Status = Shipped");
        string theJsonPathForm = await ExplainAsync("Status = Shipped", withMembers: false);

        // No index serves it, and the plan is the one the statement had before: the same nodes, in the same order.
        plan.Should().NotContain("idx_");
        NodeTypes(plan).Should().Equal(NodeTypes(theJsonPathForm));

        using var documents = Documents();

        foreach (string tenant in new[] { "acme", "globex" })
        {
            foreach (DeletedFilter filter in new[] { DeletedFilter.Exclude, DeletedFilter.Include, DeletedFilter.Only })
            {
                DocumentPage page = await documents.Service.ListAsync(
                    MartenFixture.ScopeFor(tenant),
                    "membertenantdoc",
                    new DocumentListRequest { Search = "Email = shared1@x", PageSize = PageSize, Deleted = filter },
                    Token);

                page.Error.Should().BeNull();

                await using IQuerySession session = Store.QuerySession(tenant);
                IQueryable<MemberTenantDoc> query = filter switch
                {
                    DeletedFilter.Exclude => session.Query<MemberTenantDoc>(),
                    DeletedFilter.Include => session.Query<MemberTenantDoc>().Where(x => x.MaybeDeleted()),
                    _ => session.Query<MemberTenantDoc>().Where(x => x.IsDeleted()),
                };

                IReadOnlyList<Guid> expected = await query.Where(x => x.Email == "shared1@x").OrderByDescending(x => x.Id).Select(x => x.Id).ToListAsync(Token);

                page.Rows.Select(static x => Guid.Parse(x.Id)).Should().Equal(expected, tenant + " " + filter);
            }
        }
    }

    private static IEnumerable<string> NodeTypes(string plan) => Regex.Matches(plan, "\"Node Type\": \"([^\"]+)\"").Select(static x => x.Groups[1].Value);

    private async Task<string> ExplainAsync(string search, bool withMembers = true)
    {
        var table = DocumentTableInfo.FromDocumentType(Store.Options.FindOrResolveDocumentType(typeof(MemberSearchDoc)));
        IDocumentType mapping = Store.Options.FindOrResolveDocumentType(typeof(MemberSearchDoc));
        IReadOnlyList<DocumentPredicate> predicates = SearchGrammar.Parse(search).Predicates;

        await using NpgsqlConnection connection = await Postgres.OpenAsync(Token);
        IReadOnlyList<StoreIndex> indexes = await IndexesAsync(connection);
        var context = new DocumentDataService.CollectionContext(table, mapping, typeof(MemberSearchDoc), null, true, null);
        IReadOnlyDictionary<string, SearchMember>? members = withMembers ? DocumentDataService.SearchMembers(context, indexes, predicates) : null;

        DocumentQueryBuilder.TryBuildList(table, new DocumentListQuery { Predicates = predicates, PageSize = PageSize + 1 }, out NpgsqlCommand? command, out _, members)
            .Should().BeTrue();

        using (command)
        {
            command!.Connection = connection;
            command.CommandText = "explain (format json) " + command.CommandText;

            return (string)(await command.ExecuteScalarAsync(Token))!;
        }
    }

    private async Task<IReadOnlyList<StoreIndex>> IndexesAsync(NpgsqlConnection connection)
    {
        await using NpgsqlCommand command = new("select indexname, indexdef from pg_indexes where schemaname = @s and tablename = 'mt_doc_membersearchdoc'", connection);

        command.Parameters.AddWithValue("s", Schema);

        List<StoreIndex> indexes = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);

        while (await reader.ReadAsync(Token))
        {
            indexes.Add(new StoreIndex(reader.GetString(0), reader.GetString(1)));
        }

        return indexes;
    }
}
