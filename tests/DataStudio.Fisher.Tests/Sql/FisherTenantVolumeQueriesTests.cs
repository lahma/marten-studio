using DataStudio.Fisher.Internal.Sql;

namespace DataStudio.Fisher.Tests.Sql;

/// <summary>The Tenants page's volume statements, over a real conjoined Fisher file: counts by tenant, whole-file counts, and the tables a statement is never built for.</summary>
public class FisherTenantVolumeQueriesTests
{
    [Fact]
    public async Task A_tenants_volume_counts_only_the_tables_that_carry_the_tenant_and_the_events_when_they_are_conjoined()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        FisherSchema schema = await file.SchemaAsync();

        FisherVolume acme = await file.ReadAsync(connection => FisherTenantVolumeQueries.Read(connection, schema, FisherStoreFile.Acme, eventsPerTenant: true));

        // The invoices (two) and the booking snapshot (one): Part is not conjoined, so it is nobody's.
        acme.Documents.Should().Be(3);
        acme.DocumentTables.Should().Be(2);
        acme.DocumentTablesLeftOut.Should().Be(0);
        acme.Events.Should().Be(2);
        acme.Streams.Should().Be(2);
        acme.LastSeqId.Should().NotBeNull();
        acme.LastEventAt.Should().NotBeNull();
    }

    [Fact]
    public async Task With_no_tenant_every_created_table_is_counted_whole_and_the_events_are_the_files()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        FisherSchema schema = await file.SchemaAsync();

        FisherVolume whole = await file.ReadAsync(connection => FisherTenantVolumeQueries.Read(connection, schema, null, eventsPerTenant: false));
        FisherVolume acme = await file.ReadAsync(connection => FisherTenantVolumeQueries.Read(connection, schema, FisherStoreFile.Acme, eventsPerTenant: true));

        whole.Documents.Should().Be(2 * 2 + 2 + 2, "four invoices, two parts and two booking snapshots");
        whole.Events.Should().Be(4);
        whole.Streams.Should().Be(4);
        whole.Events.Should().BeGreaterThan(acme.Events!.Value);
    }

    [Fact]
    public async Task Events_that_are_not_kept_per_tenant_are_not_counted_for_a_tenant()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        FisherSchema schema = await file.SchemaAsync();

        FisherVolume acme = await file.ReadAsync(connection => FisherTenantVolumeQueries.Read(connection, schema, FisherStoreFile.Acme, eventsPerTenant: false));

        acme.Documents.Should().Be(3);
        acme.Events.Should().BeNull();
        acme.Streams.Should().BeNull();
        acme.LastSeqId.Should().BeNull();
    }

    [Fact]
    public async Task A_table_that_is_not_created_or_has_no_tenant_column_has_no_statement_and_a_tenant_is_a_parameter()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        FisherSchema schema = await file.SchemaAsync();

        FisherTenantVolumeQueries.BuildCount(schema.Document("ghost"), null).Should().BeNull("the table is not created");
        FisherTenantVolumeQueries.BuildCount(schema.Document("customer"), "acme").Should().BeNull("a table with no tenant column is no tenant's");
        FisherTenantVolumeQueries.BuildLastEvent(schema.Document("ghost"), null).Should().BeNull();

        FisherStatement whole = FisherTenantVolumeQueries.BuildCount(schema.Document("customer"), null)!;
        whole.Parameters.Should().BeEmpty();

        await using FisherStoreFile tenanted = await FisherStoreFile.TenantedAsync();
        FisherSchema tenantedSchema = await tenanted.SchemaAsync();
        FisherStatement byTenant = FisherTenantVolumeQueries.BuildCount(tenantedSchema.Document("invoice"), "x'; drop table y; --")!;

        byTenant.Text.Should().NotContain("drop table", "the tenant is a parameter and never part of the text");
        byTenant.Parameters.Should().ContainSingle().Which.Value.Should().Be("x'; drop table y; --");
    }
}
