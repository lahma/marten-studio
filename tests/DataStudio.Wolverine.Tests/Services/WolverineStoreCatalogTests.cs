using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>
/// The store catalog's logic (D57, "The stores") over a fake of what the runtime holds: which stores are listed, in what order, under what kind, and that a host with no Wolverine or one that has not started
/// lists none and says why. The real reading of <c>IWolverineRuntime</c> is the next packet's live suite.
/// </summary>
public class WolverineStoreCatalogTests
{
    private const string MainUri = "wolverinedb://postgresql/localhost/app/wolverine";
    private const string AncillaryUri = "wolverinedb://postgresql/localhost/app/billing";

    private static WolverineStoreCatalog Catalog(IWolverineStoreParts parts) => new(parts);

    [Fact]
    public void A_main_store_is_listed_as_main_with_its_uri_and_its_tenants_copied()
    {
        IMessageStore main = FakeMessageStore.Make(MainUri, MessageStoreRole.Main, "red", "blue");

        WolverineStoreList list = Catalog(new FakeStoreParts { Main = main }).Stores();

        list.State.Should().Be(WolverineHostState.Started);
        WolverineStoreEntry entry = list.Stores.Should().ContainSingle().Which;
        entry.Store.Should().Be(MainUri);
        entry.Kind.Should().Be(WolverineStoreKind.Main);
        entry.TenantIds.Should().Equal("red", "blue");
        entry.MessageStore.Should().BeSameAs(main);

        FakeMessageStore.TenantIdsOf(main).Add("green");
        entry.TenantIds.Should().Equal("red", "blue");
    }

    [Fact]
    public void A_composite_main_is_not_listed_and_its_main_database_and_tenant_databases_are()
    {
        IMessageStore composite = FakeMessageStore.Make("wolverinedb://multitenanted", MessageStoreRole.Composite);
        IMessageStore mainDatabase = FakeMessageStore.Make("wolverinedb://postgresql/localhost/app/wolverine");
        IMessageStore tenantB = FakeMessageStore.Make("wolverinedb://postgresql/localhost/tenant_b/wolverine", MessageStoreRole.Tenant, "b");
        IMessageStore tenantA = FakeMessageStore.Make("wolverinedb://postgresql/localhost/tenant_a/wolverine", MessageStoreRole.Tenant, "a");

        WolverineStoreList list = Catalog(new FakeStoreParts
        {
            Main = composite,
            MultiTenanted = [new WolverineTenantedParts(composite, mainDatabase, [tenantB, tenantA])],
        }).Stores();

        list.Stores.Select(static x => (x.Store, x.Kind)).Should().Equal(
            ("wolverinedb://postgresql/localhost/app/wolverine", WolverineStoreKind.Main),
            ("wolverinedb://postgresql/localhost/tenant_a/wolverine", WolverineStoreKind.TenantDatabase),
            ("wolverinedb://postgresql/localhost/tenant_b/wolverine", WolverineStoreKind.TenantDatabase));
        list.Stores.Select(static x => x.Store).Should().NotContain("wolverinedb://multitenanted");
        list.Stores.Single(static x => x.Kind == WolverineStoreKind.TenantDatabase && x.Store.Contains("tenant_a", StringComparison.Ordinal)).TenantIds.Should().Equal("a");
    }

    [Fact]
    public void Ancillary_stores_are_listed_after_the_main_and_the_tenant_databases_by_uri()
    {
        IMessageStore main = FakeMessageStore.Make(MainUri);
        IMessageStore zebra = FakeMessageStore.Make("wolverinedb://postgresql/localhost/app/zebra", MessageStoreRole.Ancillary);
        IMessageStore billing = FakeMessageStore.Make(AncillaryUri, MessageStoreRole.Ancillary);

        WolverineStoreList list = Catalog(new FakeStoreParts { Main = main, Ancillary = [zebra, billing] }).Stores();

        list.Stores.Select(static x => (x.Store, x.Kind)).Should().Equal(
            (MainUri, WolverineStoreKind.Main),
            (AncillaryUri, WolverineStoreKind.Ancillary),
            ("wolverinedb://postgresql/localhost/app/zebra", WolverineStoreKind.Ancillary));
    }

    [Fact]
    public void A_multi_tenanted_store_of_an_ancillary_store_lists_its_main_database_as_ancillary_and_not_the_composite()
    {
        IMessageStore main = FakeMessageStore.Make(MainUri);
        IMessageStore ancillaryComposite = FakeMessageStore.Make("wolverinedb://multitenanted", MessageStoreRole.Composite);
        IMessageStore ancillaryMain = FakeMessageStore.Make(AncillaryUri, MessageStoreRole.Ancillary);

        WolverineStoreList list = Catalog(new FakeStoreParts
        {
            Main = main,
            MultiTenanted = [new WolverineTenantedParts(ancillaryComposite, ancillaryMain, [])],
            Ancillary = [ancillaryComposite],
        }).Stores();

        list.Stores.Select(static x => (x.Store, x.Kind)).Should().Equal((MainUri, WolverineStoreKind.Main), (AncillaryUri, WolverineStoreKind.Ancillary));
    }

    [Fact]
    public void A_duplicate_uri_is_listed_once_and_the_first_seen_is_kept()
    {
        IMessageStore main = FakeMessageStore.Make(MainUri, MessageStoreRole.Main, "first");
        IMessageStore sameAsMain = FakeMessageStore.Make(MainUri, MessageStoreRole.Ancillary, "second");
        IMessageStore composite = FakeMessageStore.Make("wolverinedb://multitenanted", MessageStoreRole.Composite);
        IMessageStore tenant = FakeMessageStore.Make("wolverinedb://postgresql/localhost/t/wolverine", MessageStoreRole.Tenant);
        IMessageStore tenantAgain = FakeMessageStore.Make("wolverinedb://postgresql/localhost/t/wolverine", MessageStoreRole.Ancillary);

        WolverineStoreList list = Catalog(new FakeStoreParts
        {
            Main = main,
            MultiTenanted = [new WolverineTenantedParts(composite, main, [tenant, tenantAgain])],
            Ancillary = [sameAsMain],
        }).Stores();

        list.Stores.Should().HaveCount(2);
        list.Stores[0].MessageStore.Should().BeSameAs(main, "the main store is seen first");
        list.Stores[0].TenantIds.Should().Equal("first");
        list.Stores[1].MessageStore.Should().BeSameAs(tenant);
        list.Stores[1].Kind.Should().Be(WolverineStoreKind.TenantDatabase);
    }

    [Fact]
    public void The_null_store_of_an_application_with_no_durable_messaging_is_not_a_store()
    {
        WolverineStoreList list = Catalog(new FakeStoreParts { Main = new NullMessageStore() }).Stores();

        list.State.Should().Be(WolverineHostState.Started);
        list.Stores.Should().BeEmpty();
    }

    [Fact]
    public void A_host_with_no_wolverine_lists_no_store_and_says_so_without_reading_any()
    {
        WolverineStoreList list = Catalog(new UnreadableStoreParts(WolverineHostState.NoWolverine)).Stores();

        list.State.Should().Be(WolverineHostState.NoWolverine);
        list.Stores.Should().BeEmpty();
    }

    [Fact]
    public void A_host_that_has_not_started_lists_no_store_and_says_so_without_reading_any()
    {
        WolverineStoreList list = Catalog(new UnreadableStoreParts(WolverineHostState.NotStarted)).Stores();

        list.State.Should().Be(WolverineHostState.NotStarted);
        list.Stores.Should().BeEmpty();
    }

    [Fact]
    public void A_started_host_with_no_main_store_lists_none_and_is_still_started()
    {
        WolverineStoreList list = Catalog(new FakeStoreParts()).Stores();

        list.State.Should().Be(WolverineHostState.Started);
        list.Stores.Should().BeEmpty();
    }

    [Fact]
    public void A_store_registered_directly_that_is_not_the_main_one_is_listed_once_as_ancillary_after_the_other_sources()
    {
        // Two stores claimed to be the main one: Wolverine kept the first and demoted this one to ancillary, and it is in none of the other sources (GH-3226).
        IMessageStore main = FakeMessageStore.Make(MainUri);
        IMessageStore demoted = FakeMessageStore.Make("wolverinedb://postgresql/localhost/app/demoted", MessageStoreRole.Ancillary, "x");
        IMessageStore inner = FakeMessageStore.Make(AncillaryUri, MessageStoreRole.Ancillary);

        WolverineStoreList list = Catalog(new FakeStoreParts { Main = main, Ancillary = [inner], Registered = [main, demoted, inner, demoted] }).Stores();

        list.Stores.Select(static x => (x.Store, x.Kind)).Should().Equal(
            (MainUri, WolverineStoreKind.Main),
            (AncillaryUri, WolverineStoreKind.Ancillary),
            ("wolverinedb://postgresql/localhost/app/demoted", WolverineStoreKind.Ancillary));
        list.Stores[2].MessageStore.Should().BeSameAs(demoted);
        list.Stores[2].TenantIds.Should().Equal("x");
    }

    [Fact]
    public void A_registered_store_that_is_a_composite_or_the_null_store_is_not_listed_and_one_that_is_the_main_store_is_listed_as_main_once()
    {
        IMessageStore main = FakeMessageStore.Make(MainUri);
        IMessageStore composite = FakeMessageStore.Make("wolverinedb://multitenanted", MessageStoreRole.Composite);

        WolverineStoreList list = Catalog(new FakeStoreParts { Main = main, Registered = [composite, new NullMessageStore(), main] }).Stores();

        list.Stores.Select(static x => (x.Store, x.Kind)).Should().Equal((MainUri, WolverineStoreKind.Main));
    }

    [Fact]
    public void A_registered_store_is_the_mains_kind_when_it_is_the_runtimes_main_store_even_if_nothing_else_lists_it()
    {
        // The main store reached only through the container's registrations is still the main store.
        IMessageStore main = FakeMessageStore.Make(MainUri);

        WolverineStoreList list = Catalog(new FakeStoreParts { Main = main, Registered = [main] }).Stores();

        list.Stores.Should().ContainSingle().Which.Kind.Should().Be(WolverineStoreKind.Main);
    }

    [Fact]
    public void A_copy_of_the_tenant_ids_that_collides_with_a_tenant_Wolverine_adds_is_retried_once()
    {
        // Copying IMessageStore.TenantIds, the store's own live list, throws an ArgumentException when Wolverine grows it during the copy.
        IMessageStore main = FakeMessageStore.Make(MainUri, MessageStoreRole.Main, "red");
        FakeMessageStore.FailTenantIds(main, 1);

        WolverineStoreList list = Catalog(new FakeStoreParts { Main = main }).Stores();

        list.Stores.Should().ContainSingle().Which.TenantIds.Should().Equal("red");
    }

    [Fact]
    public void A_second_collision_in_a_row_is_not_hidden()
    {
        IMessageStore main = FakeMessageStore.Make(MainUri, MessageStoreRole.Main, "red");
        FakeMessageStore.FailTenantIds(main, 2);

        FluentActions.Invoking(() => Catalog(new FakeStoreParts { Main = main }).Stores()).Should().Throw<ArgumentException>();
    }
}
