using JasperFx.Descriptors;
using JasperFx.MultiTenancy;

using Marten;
using Marten.Schema;
using Marten.Storage;

using Weasel.Core.MultiTenancy;
using Weasel.Postgresql.Migrations;


namespace DataStudio.Marten.Services;

/// <summary>
/// What only a Marten store can say about its tenancy: the kit's <see cref="StoreTenancy" /> (kind and words) is classified from <c>StoreOptions</c> here, as static members of the kit's type so
/// that <c>StoreTenancy.Classify(options, isVisible)</c> reads as it always did.
/// </summary>
internal static class MartenStoreTenancy
{
    /// <summary>The column Marten partitions a tenant-partitioned table on.</summary>
    private const string TenantIdColumn = "tenant_id";

    extension(StoreTenancy)
    {
        /// <summary>
        /// How <paramref name="options" /> lays its tenants out.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>DefaultTenancy</c>, <c>SingleServerMultiTenancy</c> and <c>TenantPartitionedSingleDatabaseTenancy</c> are
        /// <see langword="internal" /> at Marten 9.57.0, so the classes are matched on the public types they derive from and on
        /// cardinality: a master table and a sharded tenancy are public; <c>SingleServerMultiTenancy</c> is the only
        /// <see cref="SingleServerDatabaseCollection{T}" /> Marten has; a one-database tenancy is whatever else answers
        /// <see cref="DatabaseCardinality.Single" />. A tenancy whose properties throw is <see cref="StoreTenancyKind.Custom" />
        /// (fail closed).
        /// </para>
        /// <para>
        /// Only visible document types count towards "conjoined" and "partitioned": a hidden type is absent (D27), and the
        /// sentence must not tell a visitor a hidden type exists.
        /// </para>
        /// </remarks>
        /// <param name="options">The store's configuration.</param>
        /// <param name="isVisible">The host's <c>IsDocumentTypeVisible</c>, or <see langword="null" /> for every type.</param>
        public static StoreTenancy Classify(IReadOnlyStoreOptions options, Func<Type, bool>? isVisible)
        {
            ArgumentNullException.ThrowIfNull(options);

            ITenancy? tenancy = null;

            try
            {
                tenancy = options.Tenancy;

                switch (tenancy)
                {
                    case MasterTableTenancy:
                        return new(StoreTenancyKind.MasterTable, "A database per tenant, from a master table");

                    case ShardedTenancy or ITenantDatabasePool:
                        return new(StoreTenancyKind.Sharded, "Tenants pooled across databases (sharded)");

                    case SingleServerDatabaseCollection<MartenDatabase>:
                        return new(StoreTenancyKind.OneServer, "A database per tenant, on one server");

                    case StaticMultiTenancy:
                        return new(StoreTenancyKind.Static, "A database per tenant, configured");
                }

                if (tenancy.Cardinality != DatabaseCardinality.Single)
                {
                    return CustomTenancy(tenancy);
                }

                (int conjoined, bool partitioned) = Conjoined(options, isVisible);

                if (conjoined == 0 && options.Events.TenancyStyle != TenancyStyle.Conjoined)
                {
                    return new(StoreTenancyKind.Single, "One database, no tenants");
                }

                partitioned |= options.Events.UseTenantPartitionedEvents;

                return partitioned
                    ? new(StoreTenancyKind.ConjoinedPartitioned, "Tenants in one database, partitioned by tenant")
                    : new(StoreTenancyKind.Conjoined, "Tenants in one database, in shared tables");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return CustomTenancy(tenancy);
            }
        }

        /// <summary>
        /// Whether anything in a store is tenanted per row: the event store itself, or any visible document type. The one answer behind a
        /// tenant selector meaning something (<see cref="TenantDiscovery.IsTenantScopeRelevant" />) and behind a link that names a tenant
        /// (<c>MartenRouteLinks</c>), so the two cannot drift.
        /// </summary>
        /// <param name="options">The store's configuration.</param>
        /// <param name="isVisible">The host's visibility test, or <see langword="null" />.</param>
        internal static bool KeepsRowsPerTenant(IReadOnlyStoreOptions options, Func<Type, bool>? isVisible)
        {
            ArgumentNullException.ThrowIfNull(options);

            return options.Events.TenancyStyle == TenancyStyle.Conjoined || Conjoined(options, isVisible).Count > 0;
        }

        /// <summary>
        /// How many visible document types are conjoined, and whether any of them is partitioned on <c>tenant_id</c>.
        /// </summary>
        /// <param name="options">The store's configuration.</param>
        /// <param name="isVisible">The host's visibility test, or <see langword="null" />.</param>
        internal static (int Count, bool Partitioned) Conjoined(IReadOnlyStoreOptions options, Func<Type, bool>? isVisible)
        {
            ArgumentNullException.ThrowIfNull(options);

            int count = 0;
            bool partitioned = false;

            foreach (IDocumentType documentType in options.AllKnownDocumentTypes())
            {
                if ((isVisible is not null && !isVisible(documentType.DocumentType)) || documentType.TenancyStyle != TenancyStyle.Conjoined)
                {
                    continue;
                }

                count++;

                // Marten-managed partitions and MultiTenantedWithPartitioning both set a ListPartitioning on tenant_id.
                partitioned |= documentType is DocumentMapping { Partitioning.Columns: { } columns }
                    && columns.Contains(TenantIdColumn, StringComparer.OrdinalIgnoreCase);
            }

            return (count, partitioned);
        }

        /// <summary>Whether <paramref name="documentType" /> is a conjoined collection partitioned on <c>tenant_id</c> (Marten-managed or declared).</summary>
        /// <param name="documentType">The collection.</param>
        internal static bool IsTenantPartitioned(IDocumentType documentType)
        {
            ArgumentNullException.ThrowIfNull(documentType);

            return documentType.TenancyStyle == TenancyStyle.Conjoined
                && documentType is DocumentMapping { Partitioning.Columns: { } columns }
                && columns.Contains(TenantIdColumn, StringComparer.OrdinalIgnoreCase);
        }
    }

    private static StoreTenancy CustomTenancy(ITenancy? tenancy)
    {
        string typeName = tenancy?.GetType().Name ?? "unknown";

        try
        {
            return new(StoreTenancyKind.Custom, $"A tenancy of the application's own ({typeName}), {tenancy!.Cardinality}");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new(StoreTenancyKind.Custom, $"A tenancy of the application's own ({typeName})");
        }
    }
}
