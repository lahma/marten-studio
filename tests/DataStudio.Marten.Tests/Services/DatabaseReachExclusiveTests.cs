using JasperFx.Descriptors;
using JasperFx.MultiTenancy;

using Marten;
using Marten.Storage;

using DataStudio.Marten.Services;

namespace DataStudio.Marten.Tests.Services;

/// <summary>
/// 1.2-SCOPE-2 T5: <c>DatabaseReach.IsExclusivelyTenants</c>, the synchronous form the Tenants overview places its rows with, answers
/// as <c>IsExclusivelyTenantsAsync</c> does on each of the four conditions - the async form makes its own enumeration and then asks it.
/// </summary>
public class DatabaseReachExclusiveTests
{
    private const string One = "Host=scope2-reach-1.invalid;Database=one;Username=u;Password=p";

    private const string Two = "Host=scope2-reach-2.invalid;Database=two;Username=u;Password=p";

    private const string Three = "Host=scope2-reach-3.invalid;Database=three;Username=u;Password=p";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_database_listing_exactly_the_tenant_is_exclusive_and_one_listing_others_is_not()
    {
        await using DocumentStore store = DocumentStore.For(static options => options.MultiTenantedDatabases(static tenancy =>
        {
            tenancy.AddMultipleTenantDatabase(One, "one").ForTenants("acme");
            tenancy.AddMultipleTenantDatabase(Two, "two").ForTenants("globex", "initech");
        }));

        IReadOnlyList<IMartenDatabase> listed = await store.Storage.AllDatabases();
        IMartenDatabase alone = Holding(listed, "acme");
        IMartenDatabase shared = Holding(listed, "globex");

        await AgreesAsync(store, alone, "acme", listed, expected: true);
        await AgreesAsync(store, alone, "globex", listed, expected: false, because: "the database does not list that tenant");
        await AgreesAsync(store, shared, "globex", listed, expected: false, because: "it lists several tenants");
    }

    /// <summary>
    /// Untenanted writes land in the default database when the store allows them: <c>MultiTenantedDatabases</c> turns that off, and a host
    /// that turns it back on (after the tenancy) gets the condition back.
    /// </summary>
    [Fact]
    public async Task The_default_database_where_untenanted_sessions_are_allowed_is_never_exclusive()
    {
        await using DocumentStore store = DocumentStore.For(static options =>
        {
            options.MultiTenantedDatabases(static tenancy =>
            {
                tenancy.AddMultipleTenantDatabase(One, "one").ForTenants("acme").AsDefault();
                tenancy.AddMultipleTenantDatabase(Two, "two").ForTenants("globex");
            });

            options.Advanced.DefaultTenantUsageEnabled = true;
        });

        IReadOnlyList<IMartenDatabase> listed = await store.Storage.AllDatabases();

        await AgreesAsync(store, Holding(listed, "acme"), "acme", listed, expected: false, because: "untenanted writes land in the default database");
        await AgreesAsync(store, Holding(listed, "globex"), "globex", listed, expected: true);
    }

    /// <summary>
    /// Task 5b4v: with default-tenant usage off - what <c>MultiTenantedDatabases</c> configures - Marten refuses every untenanted
    /// session, so nothing untenanted lands in the default database and it is its one tenant's.
    /// </summary>
    [Fact]
    public async Task The_default_database_is_exclusive_when_marten_refuses_every_untenanted_session()
    {
        await using DocumentStore store = DocumentStore.For(static options => options.MultiTenantedDatabases(static tenancy =>
        {
            tenancy.AddMultipleTenantDatabase(One, "one").ForTenants("acme").AsDefault();
            tenancy.AddMultipleTenantDatabase(Two, "two").ForTenants("globex");
        }));

        store.Options.Advanced.DefaultTenantUsageEnabled.Should().BeFalse("the premise: the tenancy switched it off");
        store.Options.Tenancy.Default!.TenantId.Should().Be("*DEFAULT*", "the premise: the refusal covers this tenant");

        IReadOnlyList<IMartenDatabase> listed = await store.Storage.AllDatabases();

        await AgreesAsync(store, Holding(listed, "acme"), "acme", listed, expected: true, because: "untenanted sessions are refused there");
        await AgreesAsync(store, Holding(listed, "globex"), "globex", listed, expected: true);
    }

    /// <summary>The lift keeps the other conditions: a default database listing two tenants is not either one's.</summary>
    [Fact]
    public async Task A_default_database_listing_two_tenants_is_not_exclusive_even_when_untenanted_sessions_are_refused()
    {
        await using DocumentStore store = DocumentStore.For(static options => options.MultiTenantedDatabases(static tenancy =>
            tenancy.AddMultipleTenantDatabase(One, "one").ForTenants("acme", "initech").AsDefault()));

        IReadOnlyList<IMartenDatabase> listed = await store.Storage.AllDatabases();

        await AgreesAsync(store, Holding(listed, "acme"), "acme", listed, expected: false, because: "it lists two tenants");
    }

    /// <summary>
    /// A single database - here conjoined, as a host that turned default-tenant usage off would have it - is where every tenant's session writes, so its
    /// default database is never one tenant's, whatever the flag says. Today nothing fills a single database's <c>TenantIds</c>, which alone keeps it not
    /// exclusive; this pins the guard that stands beside it by listing the tenant the way a later Marten might.
    /// </summary>
    [Fact]
    public async Task A_single_database_whose_host_turned_default_tenant_usage_off_is_not_lifted()
    {
        await using DocumentStore store = DocumentStore.For(static options =>
        {
            options.Connection(One);
            options.Policies.AllDocumentsAreMultiTenanted();
            options.Events.TenancyStyle = TenancyStyle.Conjoined;
            options.Advanced.DefaultTenantUsageEnabled = false;
        });

        store.Options.Tenancy.Cardinality.Should().Be(DatabaseCardinality.Single, "the premise: one database for every tenant");
        store.Options.Tenancy.Default!.TenantId.Should().Be("*DEFAULT*", "the premise: the refusal covers its default tenant, so only the cardinality keeps the condition");

        IReadOnlyList<IMartenDatabase> listed = await store.Storage.AllDatabases();
        IMartenDatabase database = listed.Single();

        await AgreesAsync(store, database, "acme", listed, expected: false, because: "a single database lists no tenant");

        database.TenantIds.Add("acme");
        await AgreesAsync(store, database, "acme", listed, expected: false, because: "every tenant's session writes into a single database, even one that lists exactly this tenant");
    }

    /// <summary>
    /// Task 5b4v, single-server half, F1 of REVIEW-690-C: on a single-server tenancy a database that lists exactly one tenant is exclusively that tenant's only when the database's name is the
    /// tenant's id (Marten's default naming), ordinally and after <c>TenantIdStyle</c>'s correction. A database a tenant was mapped to under another name is also opened, unlisted, by a tenant whose id is
    /// that name. The databases are built over fakes of the host, nothing connects.
    /// </summary>
    [Fact]
    public async Task On_a_single_server_tenancy_a_database_is_exclusive_only_to_the_tenant_it_is_named_for()
    {
        await using DocumentStore store = DocumentStore.For(static options => options.MultiTenantedWithSingleServer(One, static tenancy => tenancy.WithTenants("acme")));

        MartenDatabase named = SingleServerDatabase(store, "acme", "acme");
        MartenDatabase mapped = SingleServerDatabase(store, "db1", "acme");
        MartenDatabase otherCase = SingleServerDatabase(store, "ACME", "acme");
        MartenDatabase twoTenants = SingleServerDatabase(store, "acme", "acme", "globex");

        DatabaseReach.IsExclusivelyTenants(store, named, "acme", [named]).Should().BeTrue("the database is named for the one tenant it lists");
        DatabaseReach.IsExclusivelyTenants(store, mapped, "acme", [mapped]).Should().BeFalse("it lists the one tenant, but a tenant named db1 opens it too");
        DatabaseReach.IsExclusivelyTenants(store, otherCase, "acme", [otherCase]).Should().BeFalse("database names are case-exact, so ACME is not acme's");
        DatabaseReach.IsExclusivelyTenants(store, twoTenants, "acme", [twoTenants]).Should().BeFalse("it lists two tenants");
    }

    /// <summary>The name is compared with the tenant id as the store corrects it, which is how every tenancy stores a tenant.</summary>
    [Fact]
    public async Task The_name_rule_compares_after_the_tenant_id_style_correction()
    {
        await using DocumentStore store = DocumentStore.For(static options =>
        {
            options.MultiTenantedWithSingleServer(One, static tenancy => tenancy.WithTenants("acme"));
            options.TenantIdStyle = TenantIdStyle.ForceLowerCase;
        });

        MartenDatabase named = SingleServerDatabase(store, "acme", "acme");

        DatabaseReach.IsExclusivelyTenants(store, named, "Acme", [named]).Should().BeTrue("the style corrects Acme to acme, the database's name and its listed tenant");
    }

    /// <summary>A database over a connection string whose <c>Database</c> is its name, as Weasel's single-server collection builds it, listing <paramref name="tenants" />.</summary>
    private static MartenDatabase SingleServerDatabase(DocumentStore store, string name, params string[] tenants)
    {
        MartenDatabase database = new(store.Options, Npgsql.NpgsqlDataSource.Create($"Host=scope2-single-server.invalid;Database={name};Username=u;Password=p"), name);
        database.TenantIds.AddRange(tenants);
        return database;
    }

    [Fact]
    public async Task A_sharded_tenancy_is_pooled_by_design_and_nothing_in_it_is_exclusive()
    {
        await using DocumentStore store = DocumentStore.For(static options => options.MultiTenantedWithShardedDatabases(static x => x.ConnectionString = Three));

        MartenDatabase database = new(
            store.Options,
            Npgsql.NpgsqlDataSource.Create(One),
            "shard-1");
        database.TenantIds.Add("acme");

        DatabaseReach.IsExclusivelyTenants(store, database, "acme", [database]).Should().BeFalse();
        (await DatabaseReach.IsExclusivelyTenantsAsync(store, database, "acme", Token)).Should().BeFalse();
    }

    [Fact]
    public async Task A_twin_instance_over_the_same_database_that_lists_another_tenant_makes_it_not_exclusive()
    {
        await using DocumentStore store = DocumentStore.For(static options => options.MultiTenantedDatabases(static tenancy =>
            tenancy.AddMultipleTenantDatabase(One, "one").ForTenants("acme")));

        IMartenDatabase first = Holding(await store.Storage.AllDatabases(), "acme");
        var twin = new MartenDatabase(store.Options, Npgsql.NpgsqlDataSource.Create(One), "twin");
        twin.TenantIds.Add("globex");

        DatabaseReach.IsExclusivelyTenants(store, first, "acme", [first]).Should().BeTrue("alone, it is exclusive");
        DatabaseReach.IsExclusivelyTenants(store, first, "acme", [first, twin]).Should().BeFalse("another instance of the same database lists globex");
    }

    /// <summary>The database that lists <paramref name="tenant" />: a static tenancy enumerates its databases in hash order.</summary>
    private static IMartenDatabase Holding(IReadOnlyList<IMartenDatabase> listed, string tenant) =>
        listed.First(x => x.TenantIds.Contains(tenant));

    private static async Task AgreesAsync(
        IDocumentStore store,
        IMartenDatabase database,
        string tenant,
        IReadOnlyList<IMartenDatabase> listed,
        bool expected,
        string? because = null)
    {
        DatabaseReach.IsExclusivelyTenants(store, database, tenant, listed).Should().Be(expected, because);
        (await DatabaseReach.IsExclusivelyTenantsAsync(store, database, tenant, Token)).Should().Be(expected, "the async form agrees with the synchronous one");
    }
}
