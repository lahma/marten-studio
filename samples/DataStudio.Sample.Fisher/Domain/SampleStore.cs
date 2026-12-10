using Fisher;

using JasperFx;
using JasperFx.Events.Projections;
using JasperFx.MultiTenancy;

using DataStudio.Sample.Fisher.Domain.Documents;
using DataStudio.Sample.Fisher.Domain.Events;

namespace DataStudio.Sample.Fisher.Domain;

/// <summary>The marker of the sample's second store: a Fisher store with a SQLite file of its own for each tenant.</summary>
public interface IAuditStore : IDocumentStore;

/// <summary>
/// The demo domain's Fisher configuration: a primary store in one file, with conjoined event tenancy and the option variety Fisher offers, and a secondary one with a file per tenant.
/// </summary>
/// <remarks>
/// This project deliberately does not name the Fisher module's types here (AGENTS.md D17): the studio has to work against a store that knows nothing about it. Everything the studio
/// renders about these stores, it learns from <c>StoreOptions</c>.
/// </remarks>
public static class SampleStore
{
    /// <summary>The tenants the primary store's seeder writes for. One file holds them all: its events are conjoined.</summary>
    public static IReadOnlyList<string> TenantIds { get; } = ["acme", "globex"];

    /// <summary>The tenants of the secondary store the host's directory source names: two have a file, and <see cref="MissingTenant" />, the third, has none.</summary>
    public static IReadOnlyList<string> AuditTenantIds { get; } = ["north", "south", MissingTenant];

    /// <summary>The tenant the secondary store's directory names and nothing ever wrote to: its file does not exist.</summary>
    public const string MissingTenant = "west";

    /// <summary>The file name of the primary store, in the sample's folder.</summary>
    public const string PrimaryFile = "orders.db";

    /// <summary>The folder of the secondary store's tenant files, inside the sample's folder.</summary>
    public const string AuditFolder = "audit";

    /// <summary>The configuration key that names one Fisher file for the sample to open as it is, instead of creating and seeding its own (docs/device-databases.md).</summary>
    public const string SnapshotKey = "DataStudioFisherSample:Snapshot";

    /// <summary>The primary store's connection string for <paramref name="folder" />.</summary>
    public static string PrimaryConnection(string folder) => "Data Source=" + Path.Combine(folder, PrimaryFile);

    /// <summary>
    /// Configures the primary store over one existing file, a copy of a Fisher file taken as docs/device-databases.md says: the demo's own configuration, never allowed to create or change
    /// anything (<see cref="AutoCreate.None" />), over <paramref name="file" /> instead of the sample's <see cref="PrimaryFile" />.
    /// </summary>
    /// <param name="options">The store's options.</param>
    /// <param name="file">The path of the copy.</param>
    public static void ConfigureSnapshot(StoreOptions options, string file)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        Configure(options, Path.GetDirectoryName(file) ?? ".", createSchema: false);
        options.Connection("Data Source=" + file);
    }

    /// <summary>
    /// Configures the primary store: its document types and the features that make each of them interesting to look at in the studio, its events and its projections.
    /// </summary>
    /// <param name="options">The store's options.</param>
    /// <param name="folder">The sample's folder.</param>
    /// <param name="createSchema">Whether Fisher may build what it needs (the sample's own folder), or must never write (a folder somebody configured).</param>
    public static void Configure(StoreOptions options, string folder, bool createSchema)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        options.Connection(PrimaryConnection(folder));
        options.AutoCreateSchemaObjects = createSchema ? AutoCreate.All : AutoCreate.None;

        // --- Documents ---

        // The unique index is the email column's one index: Fisher (2.0.0-rc.6) names a duplicated field's own index and a declared index on the
        // same member alike, so with both the unique one is never created and every later schema check fails on the duplicate name.
        options.Schema.For<Customer>()
            .Duplicate(x => x.Email, index: false)
            .UniqueIndex(x => x.Email);

        // Soft deletion, a foreign key to a customer and optimistic concurrency, with a strong-typed id.
        options.Schema.For<Order>()
            .SoftDeleted()
            .ForeignKey<Customer>(x => x.CustomerId)
            .UseOptimisticConcurrency();

        // Conjoined tenancy on a document, and a foreign key from it to a single-tenanted one.
        options.Schema.For<Invoice>()
            .MultiTenanted()
            .ForeignKey<Customer>(x => x.CustomerId);

        // A hierarchy: one table, three .NET types, told apart by doc_type.
        options.Schema.For<Vehicle>()
            .AddSubClass<Car>()
            .AddSubClass<Truck>();

        // A string id the application assigns, numeric revisions instead of a version Guid, a duplicated field and a full-text index.
        options.Schema.For<Product>()
            .UseNumericRevisions()
            .Duplicate(x => x.Category)
            .FullTextIndex(x => x.Name);

        // Every optional metadata column on at once...
        options.Schema.For<AuditNote>()
            .Metadata(m =>
            {
                m.CausationId.Enabled = true;
                m.CorrelationId.Enabled = true;
                m.Headers.Enabled = true;
                m.LastModifiedBy.Enabled = true;
                m.CreatedAt.Enabled = true;
            });

        // ... and none, beside it.
        options.Schema.For<MinimalNote>();

        // A document too big to be listed with its JSON.
        options.Schema.For<MediaAsset>();

        // --- Events ---

        // Every tenant in one file: the event tables carry a tenant column, and every document an aggregation writes does too.
        options.Events.TenancyStyle = TenancyStyle.Conjoined;
        options.Schema.For<OrderSummary>().MultiTenanted();
        options.Schema.For<DailySales>().MultiTenanted();
        options.Schema.For<Shipment>().MultiTenanted();
        options.Schema.For<Booking>().MultiTenanted();

        // Correlation, causation, headers and the user name: the seeder sets all of them on every append.
        options.Events.EnableAllEventMetadata();

        // A tag type: its own table, beside the events, for a boundary drawn across streams.
        options.Events.RegisterTagType<CustomerTag>("customer");

        // A projection that throws must produce a dead letter and let the shard carry on, rather than pausing it. ShipmentTracker throws on one event on purpose; without this the demo
        // would come up with a stopped shard instead of the dead letter it is meant to demonstrate. The same during a rebuild, which runs under its own error policy.
        options.Projections.Errors.SkipApplyErrors = true;
        options.Projections.RebuildErrors.SkipApplyErrors = true;

        // Registrations in each lifecycle, so the projections screen has each of them to draw: an inline aggregation, an inline snapshot owning a natural key, and four async projections
        // - a multi-stream one, an event projection that fails on purpose, and a flat table.
        options.Projections.Add(new OrderSummaryProjection(), ProjectionLifecycle.Inline);
        options.Projections.Snapshot<Booking>(SnapshotLifecycle.Inline);
        options.Projections.Add(new DailySalesProjection(), ProjectionLifecycle.Async);
        options.Projections.Add(new ShipmentTracker(), ProjectionLifecycle.Async);
        options.Projections.Add(new OrderTotalsProjection(), ProjectionLifecycle.Async);
    }

    /// <summary>
    /// Configures the secondary store: a file for each tenant in the folder, whichever of them exist, named by a directory source that also names one that does not.
    /// </summary>
    /// <param name="options">The store's options.</param>
    /// <param name="folder">The sample's folder.</param>
    /// <param name="createSchema">Whether Fisher may build what it needs, or must never write. Never writing includes never making a directory: over a folder somebody configured the tenants are named by connection string, because a directory source makes its directory when the store is built.</param>
    public static void ConfigureAudit(StoreOptions options, string folder, bool createSchema)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        options.StoreName = "Audit";
        options.AutoCreateSchemaObjects = createSchema ? AutoCreate.All : AutoCreate.None;

        string audit = Path.Combine(folder, AuditFolder);

        options.MultiTenantedDatabases(tenants =>
        {
            if (createSchema)
            {
                tenants.InDirectory(audit).AddTenants([.. AuditTenantIds]);
                return;
            }

            foreach (string id in AuditTenantIds)
            {
                tenants.AddTenant(id, "Data Source=" + Path.Combine(audit, id + ".db"));
            }
        });

        options.Schema.For<AuditNote>()
            .Metadata(m =>
            {
                m.CorrelationId.Enabled = true;
                m.LastModifiedBy.Enabled = true;
                m.CreatedAt.Enabled = true;
            });

        options.Schema.For<MinimalNote>();
    }
}
