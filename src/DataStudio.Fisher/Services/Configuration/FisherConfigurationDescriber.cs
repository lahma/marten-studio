using System.Globalization;
using System.Reflection;

using Fisher;
using Fisher.Projections;
using Fisher.Storage;

using JasperFx.Events.Daemon;

using Weasel.Core;
using Weasel.Sqlite.Tables;

using DataStudio.Fisher.Services.Database;
using DataStudio.Fisher.Services.Projections;
using DataStudio.StoreKit.Services.Configuration;
using DataStudio.StoreKit.Services.Events;

namespace DataStudio.Fisher.Services.Configuration;

/// <summary>The packages of a Fisher host's stack, as the kit's open <see cref="RuntimePackage" />: Fisher and Weasel's SQLite part beside the two every store module brings.</summary>
internal static class FisherRuntimePackages
{
    /// <summary><c>Fisher</c>.</summary>
    public static RuntimePackage Fisher { get; } = new("Fisher");

    /// <summary><c>Weasel.Sqlite</c>, which Fisher brings: the SQLite schema objects.</summary>
    public static RuntimePackage WeaselSqlite { get; } = new("Weasel.Sqlite");

    /// <summary>The components this process loaded, in the order the Configuration page lists them.</summary>
    public static IReadOnlyList<RuntimeComponent> Detect() =>
    [
        Component(Fisher, typeof(DocumentStore).Assembly),
        Component(RuntimePackage.JasperFx, typeof(JasperFx.StorageConstants).Assembly),
        Component(RuntimePackage.JasperFxEvents, typeof(JasperFx.Events.IEvent).Assembly),
        Component(WeaselSqlite, typeof(Weasel.Sqlite.SqliteProvider).Assembly),
    ];

    private static RuntimeComponent Component(RuntimePackage package, Assembly assembly)
    {
        string? informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        string? cut = informational?.Split('+', '-')[0];

        return new RuntimeComponent(package, package.Name, Version.TryParse(cut, out Version? parsed) ? parsed : null, informational);
    }
}

/// <summary>
/// Turns a Fisher store's configuration into the cards the Configuration page renders (D53, D54): read from the store's options and the tables its options declare
/// (<see cref="FisherStoreShapeReader" />), which build Weasel objects in memory and open no connection, create no file and register no tenant.
/// </summary>
/// <remarks>
/// <para>
/// <b>No connection string, no path, ever.</b> Not the store's, not a database's. A database is carried as its identity, its engine word, its file's name and its folder's name, one field at a time,
/// so that nothing for a later refactor to print by accident exists on the models; a test builds a store whose connection string has a password in it and reads every rendered string.
/// </para>
/// <para>
/// <b>What it does not say.</b> A document type's subclasses are not listed (Fisher keeps them internal to its mapping): a hierarchy is named by its <c>doc_type</c> column, and the hierarchy's
/// columns are in the table. A duplicated field is named by its generated column.
/// </para>
/// </remarks>
internal static class FisherConfigurationDescriber
{
    /// <summary>The columns Fisher puts on a document table whatever the options say; any other column is a duplicated field (a generated column).</summary>
    private static readonly HashSet<string> StandardColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "tenant_id", "data", "dotnet_type", "doc_type", "last_modified", "is_deleted", "deleted_at", "guid_version", "revision",
        "created_at", "correlation_id", "causation_id", "last_modified_by", "headers",
    };

    private static readonly string[] MetadataColumnNames = ["created_at", "correlation_id", "causation_id", "last_modified_by", "headers"];

    /// <summary>Describes the store card.</summary>
    /// <param name="storeKey">The registration key.</param>
    /// <param name="displayName">What the selector calls the store.</param>
    /// <param name="store">The store, whose options are read and whose tenancy is classified.</param>
    /// <param name="databases">The databases, already reduced to their safe fields.</param>
    /// <param name="databaseNotice">Why the database list is empty or partial.</param>
    public static StoreConfiguration DescribeStore(
        string storeKey,
        string displayName,
        IDocumentStore store,
        IReadOnlyList<ConfiguredDatabase> databases,
        string? databaseNotice)
    {
        ArgumentNullException.ThrowIfNull(store);

        StoreOptions options = store.Options;

        List<ConfigurationValue> values =
        [
            new(FisherWords.LibraryStoreName, options.StoreName, "StoreOptions.StoreName"),
            new("Table schema name", options.DatabaseSchemaName, "StoreOptions.DatabaseSchemaName"),
            new("Auto-create", options.AutoCreateSchemaObjects.ToString(), "StoreOptions.AutoCreateSchemaObjects"),
            new("Serializer", options.Serializer.GetType().Name, "StoreOptions.Serializer"),
            new("Tenancy", FisherStoreInfoService.Classify(store).Words, "StoreOptions.MultiTenantedDatabases(...)"),
            new("Database cardinality", store.Tenancy.Cardinality.ToString(), "IDocumentStore.Tenancy.Cardinality"),
            new("Document types", Number(options.Schema.AllMappings().Count), "StoreOptions.Schema.For<T>()"),
            new("Event types", Number(EventTypeNames.Count(options.EventGraph.AllKnownEventTypes())), "StoreOptions.Events.AddEventType<T>()"),
        ];

        return new StoreConfiguration(storeKey, displayName, values, databases, databaseNotice)
        {
            Connections = DescribeConnections(options),
        };
    }

    /// <summary>The rows about connections and commands: what the store was told, with the member behind each.</summary>
    /// <param name="options">The store's options.</param>
    internal static IReadOnlyList<ConfigurationValue> DescribeConnections(StoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return
        [
            new("Command timeout", Number(options.CommandTimeout) + " s", "StoreOptions.CommandTimeout") { Note = FisherWords.CommandTimeoutNote },
            new("Connection ceiling", Number(options.MaxPoolSize), "StoreOptions.MaxPoolSize") { Note = FisherWords.MaxPoolSizeNote },
            new("Hi-lo block size", Number(options.HiloSequenceDefaults.MaxLo), "StoreOptions.HiloSequenceDefaults.MaxLo"),
            new("SQL parameter values in the log", YesNo(options.LogSqlParameterValues), "StoreOptions.LogSqlParameterValues") { Note = FisherWords.LogSqlParametersNote },
        ];
    }

    /// <summary>The safe fields of a database: its identity and the words that name it. Never a connection string and never a path.</summary>
    /// <param name="file">The file the tenancy lists.</param>
    public static ConfiguredDatabase DescribeDatabase(FisherFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        // A file is on no server and has no port: no server is carried, and the page draws neither column. The folder's name stays out of the page too (it said "server" for a directory).
        return new ConfiguredDatabase(file.Identity, "SQLite", null, null, file.FileName.Length == 0 ? file.Identity : file.FileName, file.Database.IsInMemory ? string.Empty : "main", [.. file.TenantIds]);
    }

    /// <summary>Describes the event-store card.</summary>
    /// <param name="store">The store: its options, and the projections it registers.</param>
    /// <param name="mode">The daemon mode the application configured (<see cref="FisherDaemonAccessor.ConfiguredModeOf" />).</param>
    public static EventStoreConfiguration DescribeEvents(IDocumentStore store, DaemonMode mode)
    {
        ArgumentNullException.ThrowIfNull(store);

        StoreOptions options = store.Options;
        EventStoreOptions events = options.Events;

        List<ConfigurationValue> values =
        [
            new("Stream identity", events.StreamIdentity.ToString(), "StoreOptions.Events.StreamIdentity"),
            new("Tenancy", events.TenancyStyle.ToString(), "StoreOptions.Events.TenancyStyle"),
            new("Event schema", events.DatabaseSchemaName ?? options.DatabaseSchemaName, "StoreOptions.Events.DatabaseSchemaName"),
            new("Extended progression tracking", YesNo(events.EnableExtendedProgressionTracking), "StoreOptions.Events.EnableExtendedProgressionTracking"),
            new("Side effects on inline projections", YesNo(events.EnableSideEffectsOnInlineProjections), "StoreOptions.Events.EnableSideEffectsOnInlineProjections"),
            new("High-water liveness interval", events.HighWaterLivenessInterval.ToString("c", CultureInfo.InvariantCulture), "StoreOptions.Events.HighWaterLivenessInterval"),
        ];

        List<ConfigurationValue> metadata =
        [
            new("Correlation id", YesNo(events.EnableCorrelationId), "StoreOptions.Events.EnableCorrelationId"),
            new("Causation id", YesNo(events.EnableCausationId), "StoreOptions.Events.EnableCausationId"),
            new("Headers", YesNo(events.EnableHeaders), "StoreOptions.Events.EnableHeaders"),
            new("User name", YesNo(events.EnableUserName), "StoreOptions.Events.EnableUserName"),
        ];

        // The daemon's rows are read where the Projections page reads them (the mode from what the application registered, the timings from StoreOptions.Projections), so that the two pages agree.
        FisherProjectionOptions daemon = options.Projections;

        List<ConfigurationValue> daemonValues =
        [
            new("Async mode", mode.ToString(), "AddAsyncDaemon(DaemonMode)"),
            new("Slow polling time", daemon.SlowPollingTime.ToString("c", CultureInfo.InvariantCulture), "StoreOptions.Projections.SlowPollingTime"),
            new("Fast polling time", daemon.FastPollingTime.ToString("c", CultureInfo.InvariantCulture), "StoreOptions.Projections.FastPollingTime"),
            new("Stale sequence threshold", daemon.StaleSequenceThreshold.ToString("c", CultureInfo.InvariantCulture), "StoreOptions.Projections.StaleSequenceThreshold"),
            new("Stop and drain timeout", daemon.StopAndDrainTimeout.ToString("c", CultureInfo.InvariantCulture), "StoreOptions.Projections.StopAndDrainTimeout"),
        ];

        // The same list the Projections page draws its rows from, so the card cannot say "0 projections" over five rows.
        int projections = FisherProjectionModel.RegisteredProjectionsOf(store).Count;

        return new EventStoreConfiguration(values, metadata, daemonValues, EventTypeNames.Count(options.EventGraph.AllKnownEventTypes()), projections);
    }

    /// <summary>One card per registered document type, ordered by alias.</summary>
    /// <param name="store">The store.</param>
    public static IReadOnlyList<DocumentTypeConfiguration> DescribeDocumentTypes(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        FisherStoreShape shape = FisherStoreShapeReader.Read(store);
        Dictionary<string, FisherShapeTable> tables = new(StringComparer.OrdinalIgnoreCase);

        foreach (FisherShapeTable table in shape.Documents)
        {
            tables.TryAdd(table.Alias!, table);
        }

        List<DocumentTypeConfiguration> cards = [];

        foreach (DocumentMapping mapping in store.Options.Schema.AllMappings().OrderBy(static x => x.Alias, StringComparer.OrdinalIgnoreCase))
        {
            cards.Add(DescribeDocumentType(mapping, tables.GetValueOrDefault(mapping.Alias), shape.Prefix));
        }

        return cards;
    }

    private static DocumentTypeConfiguration DescribeDocumentType(DocumentMapping mapping, FisherShapeTable? declared, string prefix)
    {
        List<ConfigurationValue> values =
        [
            new("Identity", IdentityOf(mapping), "DocumentMapping.IdMember"),
            new("Tenancy", mapping.TenancyStyle.ToString(), "StoreOptions.Schema.For<T>().MultiTenanted()"),
            new("Delete style", mapping.DeleteStyle.ToString(), "StoreOptions.Schema.For<T>().SoftDeleted()"),
            new("Optimistic concurrency", YesNo(mapping.UseOptimisticConcurrency), "StoreOptions.Schema.For<T>().UseOptimisticConcurrency()"),
            new("Numeric revisions", YesNo(mapping.UseNumericRevisions), "StoreOptions.Schema.For<T>().UseNumericRevisions()"),
        ];

        List<DuplicatedFieldConfiguration> duplicated = [];
        List<ConfiguredIndex> indexes = [];
        List<ConfiguredForeignKey> foreignKeys = [];
        List<string> metadata = [];

        if (declared is not null)
        {
            ITable table = declared.Table;

            if (table.Columns.Any(static x => string.Equals(x.Name, "doc_type", StringComparison.OrdinalIgnoreCase)))
            {
                values.Add(new("Hierarchy", YesNo(true), "StoreOptions.Schema.For<T>().AddSubClass<TSub>()"));
            }

            foreach (ITableColumn column in table.Columns)
            {
                if (!StandardColumns.Contains(column.Name))
                {
                    duplicated.Add(new DuplicatedFieldConfiguration(column.Name, column.Name, column.Type));
                }
                else if (MetadataColumnNames.Contains(column.Name, StringComparer.OrdinalIgnoreCase))
                {
                    metadata.Add(column.Name);
                }
            }

            if (table is Table sqlite)
            {
                foreach (IndexDefinition index in sqlite.Indexes)
                {
                    indexes.Add(new ConfiguredIndex(index.Name, index.ToDDL(sqlite)));
                }

                foreach (ForeignKey key in sqlite.ForeignKeys)
                {
                    foreignKeys.Add(new ConfiguredForeignKey(
                        key.Name,
                        string.Join(", ", key.ColumnNames),
                        key.LinkedTable?.Name ?? string.Empty,
                        string.Join(", ", key.LinkedNames),
                        key.DeleteAction.ToString()));
                }
            }
        }

        return new DocumentTypeConfiguration(
            mapping.Alias,
            mapping.DocumentType.Name,
            mapping.DocumentType.FullName ?? mapping.DocumentType.Name,
            declared?.Name ?? prefix + FisherStoreShape.DocumentFamily + mapping.Alias,
            values,
            duplicated,
            indexes,
            foreignKeys,
            [],
            metadata);
    }

    /// <summary>The id's CLR type, or <see cref="FisherWords.NotReported" /> for a type Fisher could not find an identity on.</summary>
    private static string IdentityOf(DocumentMapping mapping)
    {
        try
        {
            return mapping.IdType.Name;
        }
        catch (InvalidOperationException)
        {
            return FisherWords.NotReported;
        }
    }

    private static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string YesNo(bool value) => value ? "yes" : "no";
}
