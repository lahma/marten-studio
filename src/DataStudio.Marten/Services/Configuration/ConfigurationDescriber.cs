using System.Globalization;

using JasperFx;
using JasperFx.Descriptors;
using Marten;
using Marten.Linq.Members;
using Marten.Schema;
using Marten.Storage;
using DataStudio.Marten.Internal;
using DataStudio.Marten.Services.Connection;
using DataStudio.Marten.Internal.Sql;

using Weasel.Postgresql.Tables;

namespace DataStudio.Marten.Services.Configuration;

/// <summary>
/// Turns Marten's read-only configuration into the cards the Configuration page renders.
/// </summary>
/// <remarks>
/// <para>
/// Pure and static, so it can be tested against a <c>DocumentStore.For(...)</c> built on an unreachable
/// host - the same trick <c>MartenApiSurfaceTest</c> and <c>SqlTestStore</c> use. That matters more here
/// than anywhere else in the studio: this screen's whole claim is that it reports what the host actually
/// configured, and a test against a hand-written fake would agree with the test and disagree with Marten.
/// </para>
/// <para>
/// <b>No connection string, ever.</b> Not the store's, not a database descriptor's <c>Properties</c>
/// list, not <c>DatabaseDescriptor.SubjectUri</c>. The five safe fields of a descriptor are copied one at
/// a time into <see cref="ConfiguredDatabase" /> and the rest are not carried at all, so there is nothing
/// for a later refactor to print by accident. A unit test builds a store whose connection string has a
/// password in it and greps every rendered string for it.
/// </para>
/// </remarks>
internal static class ConfigurationDescriber
{
    /// <summary>Describes the store card.</summary>
    /// <param name="storeKey">The registration key.</param>
    /// <param name="displayName">What the selector calls the store.</param>
    /// <param name="options">The store's read-only options.</param>
    /// <param name="autoCreate">
    /// The database's own <c>AutoCreate</c>. It is read from <c>IMartenDatabase</c> rather than from
    /// <c>IReadOnlyStoreOptions</c>, because <c>AutoCreateSchemaObjects</c> is on the mutable
    /// <c>StoreOptions</c> only - the read-only interface does not carry it.
    /// </param>
    /// <param name="postgresVersion">The server version, or <see langword="null" />.</param>
    /// <param name="databases">The databases, already reduced to their safe fields.</param>
    /// <param name="databaseNotice">Why the database list is empty or partial.</param>
    /// <param name="database">
    /// The database the page is about, for the command timeout its own connection string names; <see langword="null" /> leaves that
    /// row "not reported".
    /// </param>
    public static StoreConfiguration DescribeStore(
        string storeKey,
        string displayName,
        IReadOnlyStoreOptions options,
        AutoCreate? autoCreate,
        string? postgresVersion,
        IReadOnlyList<ConfiguredDatabase> databases,
        string? databaseNotice,
        IMartenDatabase? database = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        ISerializer serializer = options.Serializer();
        IReadOnlyAdvancedOptions advanced = options.Advanced;

        List<ConfigurationValue> values =
        [
            new("Document schema", options.DatabaseSchemaName, "StoreOptions.DatabaseSchemaName"),
            new("Auto-create", autoCreate?.ToString() ?? "not reported", "StoreOptions.AutoCreateSchemaObjects"),
            new("Serializer", serializer.GetType().Name, "StoreOptions.Serializer(...)"),
            new("Serializer casing", serializer.Casing.ToString(), "StoreOptions.UseSystemTextJsonForSerialization(casing: ...)"),
            new("Enum storage", serializer.EnumStorage.ToString(), "StoreOptions.UseSystemTextJsonForSerialization(enumStorage: ...)"),
            new("Value casting", serializer.ValueCasting.ToString(), "StoreOptions.Serializer(...).ValueCasting"),
            new("Tenant id style", options.TenantIdStyle.ToString(), "StoreOptions.TenantIdStyle"),
            new("Database cardinality", options.Tenancy.Cardinality.ToString(), "StoreOptions.Tenancy.Cardinality"),
            new("Duplicated field enum storage", advanced.DuplicatedFieldEnumStorage.ToString(), "StoreOptions.Advanced.DuplicatedFieldEnumStorage"),
            new("Default tenant usage", YesNo(advanced.DefaultTenantUsageEnabled), "StoreOptions.Advanced.DefaultTenantUsageEnabled"),
            new("N-gram search with unaccent", YesNo(advanced.UseNGramSearchWithUnaccent), "StoreOptions.Advanced.UseNGramSearchWithUnaccent"),
            new("Identifier length limit", Number(options.NameDataLength), "StoreOptions.NameDataLength"),
            new("Update batch size", Number(options.UpdateBatchSize), "StoreOptions.UpdateBatchSize"),
            new("PostgreSQL version", postgresVersion ?? "cannot report", "IDocumentStore.Diagnostics.GetPostgresVersionAsync()"),
        ];

        return new StoreConfiguration(storeKey, displayName, values, databases, databaseNotice)
        {
            Connections = options is StoreOptions concrete ? DescribeConnections(concrete, database) : [],
        };
    }

    /// <summary>
    /// The rows about connections and sessions: what the store was told, with the member behind each (1.1-NP4). The same figures
    /// "How Marten uses this connection" explains on Database › Connection.
    /// </summary>
    /// <param name="options">The store's options.</param>
    /// <param name="database">The database whose connection string may name a command timeout, or <see langword="null" />.</param>
    /// <remarks>
    /// <c>RlsTenantSessionSetting</c> is "configured" or "not configured", never the setting's name - the host chose it, and a
    /// configuration page is read by every visitor of the scope.
    /// </remarks>
    internal static IReadOnlyList<ConfigurationValue> DescribeConnections(StoreOptions options, IMartenDatabase? database)
    {
        ArgumentNullException.ThrowIfNull(options);

        MartenConnectionOptions connection = MartenConnectionOptions.Read(options, database);

        MartenCommandTimeout timeout = connection.CommandTimeout;

        return
        [
            new("Command timeout", timeout.Value, "StoreOptions.CommandTimeout") { Note = TimeoutNote(timeout, database is not null), NoteLinksToConnection = true },
            new(
                "Command timeout in the connection string",
                database is null ? "not reported" : timeout.ConnectionStringValue,
                "IMartenDatabase.ConfiguredCommandTimeout")
            {
                Note = "The Command Timeout of the connection string Marten connects with. \"Not named\" means the string has none; Npgsql's own default of 30 s does not count as named.",
                NoteLinksToConnection = true,
            },
            new("Npgsql logging disabled", YesNo(connection.NpgsqlLoggingDisabled), "StoreOptions.DisableNpgsqlLogging (data sources Marten builds)")
            {
                Note = "Applies only to a data source Marten builds from a connection string. A data source the application hands to Marten (UseNpgsqlDataSource()) logs as the application's own builder set it.",
                NoteLinksToConnection = true,
            },
            new("Connection tracing", connection.TrackConnections, "StoreOptions.OpenTelemetry.TrackConnections"),
            new("Hi-lo block size", Number(connection.HiloMaxLo), "StoreOptions.Advanced.HiloSequenceDefaults.MaxLo"),
            new("Hi-lo attempts to advance", Number(connection.HiloMaxAdvanceAttempts), "StoreOptions.Advanced.HiloSequenceDefaults.MaxAdvanceToNextHiAttempts"),
            new("Read session preference", connection.ReadPreference.ToString(), "StoreOptions.Advanced.MultiHostSettings.ReadSessionPreference"),
            new("Write session preference", connection.WritePreference.ToString(), "StoreOptions.Advanced.MultiHostSettings.WriteSessionPreference"),
            new("Schema apply lock id", Number(connection.ApplyChangesLockId), "StoreOptions.ApplyChangesLockId"),
            new("Row-level security", connection.RlsConfigured ? "configured" : "not configured", "StoreOptions.UseRowLevelSecurity(...)")
            {
                Note = "Configured when UseRowLevelSecurity(...) has set StoreOptions.RlsTenantSessionSetting. The setting's name is the application's own and is never shown here.",
            },
        ];
    }

    /// <summary>
    /// Where the command timeout comes from, in words a person can act on - the same sentence the Connection page says, so the two
    /// never disagree. Without a database the connection string was not read, and nothing is said about it.
    /// </summary>
    private static string TimeoutNote(MartenCommandTimeout timeout, bool databaseKnown) =>
        timeout.Basis == MartenCommandTimeoutBasis.Default && !databaseKnown
            ? "Marten's default is " + StoreOptions.DefaultTimeout.ToString(CultureInfo.InvariantCulture) + " s; the connection string's Command Timeout was not read."
            : timeout.Rule;

    /// <summary>
    /// The five safe fields of a <see cref="DatabaseDescriptor" />.
    /// </summary>
    /// <remarks>
    /// Named one at a time on purpose. A descriptor's <c>Properties</c>, <c>Sets</c>, <c>SubjectUri</c>
    /// and <c>DatabaseUri()</c> are all free-form and all places a provider could put a connection
    /// string, so none of them is copied.
    /// </remarks>
    public static ConfiguredDatabase DescribeDatabase(DatabaseDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        return new ConfiguredDatabase(
            descriptor.Identifier,
            descriptor.Engine,
            descriptor.ServerName,
            descriptor.Port,
            descriptor.DatabaseName,
            descriptor.SchemaOrNamespace,
            [.. descriptor.TenantIds]);
    }

    /// <summary>Describes the event-store card.</summary>
    /// <param name="events">The store's read-only event configuration.</param>
    public static EventStoreConfiguration DescribeEvents(global::Marten.Events.IReadOnlyEventStoreOptions events)
    {
        ArgumentNullException.ThrowIfNull(events);

        List<ConfigurationValue> values =
        [
            new("Stream identity", events.StreamIdentity.ToString(), "StoreOptions.Events.StreamIdentity"),
            new("Append mode", events.AppendMode.ToString(), "StoreOptions.Events.AppendMode"),
            new("Tenancy", events.TenancyStyle.ToString(), "StoreOptions.Events.TenancyStyle"),
            new("Event schema", events.DatabaseSchemaName, "StoreOptions.Events.DatabaseSchemaName"),
            new("Event naming", events.EventNamingStyle.ToString(), "StoreOptions.Events.EventNamingStyle"),
            new("Mandatory stream type", YesNo(events.UseMandatoryStreamTypeDeclaration), "StoreOptions.Events.UseMandatoryStreamTypeDeclaration"),
            new("Archived stream partitioning", YesNo(events.UseArchivedStreamPartitioning), "StoreOptions.Events.UseArchivedStreamPartitioning"),
            new("Tenant partitioned events", YesNo(events.UseTenantPartitionedEvents), "StoreOptions.Events.UseTenantPartitionedEvents"),
            new("Event skipping", YesNo(events.EnableEventSkippingInProjectionsOrSubscriptions), "StoreOptions.Events.EnableEventSkippingInProjectionsOrSubscriptions"),
            new("Side effects on inline projections", YesNo(events.EnableSideEffectsOnInlineProjections), "StoreOptions.Events.EnableSideEffectsOnInlineProjections"),
            new("Strict stream identity", YesNo(events.EnableStrictStreamIdentityEnforcement), "StoreOptions.Events.EnableStrictStreamIdentityEnforcement"),

            // The two switches health checks K02 and K03 are about: shown here so that a configuration finding,
            // which every visitor of the scope may see, says nothing this page does not.
            new("Extended progression tracking", YesNo(events.EnableExtendedProgressionTracking), "StoreOptions.Events.EnableExtendedProgressionTracking"),
            new("Advanced async tracking", YesNo(events.EnableAdvancedAsyncTracking), "StoreOptions.Events.EnableAdvancedAsyncTracking"),
        ];

        // 1.1-NP4: two members the read-only interface does not carry. Marten's own EventGraph implements the mutable one; any other
        // implementation is not claimed to have a value.
        values.Add(new(
            "Identity map for aggregates",
            events is global::Marten.Events.IEventStoreOptions mutable ? YesNo(mutable.UseIdentityMapForAggregates) : "not reported",
            "StoreOptions.Events.UseIdentityMapForAggregates"));
        values.Add(new(
            "Auto-discover tag types",
            events is global::Marten.Events.IEventStoreOptions tags ? YesNo(tags.AutoDiscoverTagTypes) : "not reported",
            "StoreOptions.Events.AutoDiscoverTagTypes"));
        values.Add(new(
            "DCB conflict scope",
            events is global::Marten.Events.IEventStoreOptions scope ? scope.DcbConflictScope.ToString() : "not reported",
            "StoreOptions.Events.DcbConflictScope"));

        global::Marten.Events.IReadonlyMetadataConfig metadata = events.MetadataConfig;

        // Four flags, and four is all there is: Marten.Events.IReadonlyMetadataConfig (lower-case "o",
        // unlike every neighbouring IReadOnly* type) carries these and nothing else.
        List<ConfigurationValue> metadataValues =
        [
            new("Causation id", YesNo(metadata.CausationIdEnabled), "StoreOptions.Events.MetadataConfig.CausationIdEnabled"),
            new("Correlation id", YesNo(metadata.CorrelationIdEnabled), "StoreOptions.Events.MetadataConfig.CorrelationIdEnabled"),
            new("Headers", YesNo(metadata.HeadersEnabled), "StoreOptions.Events.MetadataConfig.HeadersEnabled"),
            new("User name", YesNo(metadata.UserNameEnabled), "StoreOptions.Events.MetadataConfig.UserNameEnabled"),
        ];

        JasperFx.Events.Daemon.IReadOnlyDaemonSettings daemon = events.Daemon;

        List<ConfigurationValue> daemonValues =
        [
            new("Async mode", daemon.AsyncMode.ToString(), "StoreOptions.Events.Daemon.AsyncMode"),
            new("Slow polling", Duration(daemon.SlowPollingTime), "StoreOptions.Events.Daemon.SlowPollingTime"),
            new("Fast polling", Duration(daemon.FastPollingTime), "StoreOptions.Events.Daemon.FastPollingTime"),
            new("Health check polling", Duration(daemon.HealthCheckPollingTime), "StoreOptions.Events.Daemon.HealthCheckPollingTime"),
            new("Stale sequence threshold", Duration(daemon.StaleSequenceThreshold), "StoreOptions.Events.Daemon.StaleSequenceThreshold"),
            new("High water staleness", Duration(daemon.HighWaterStalenessThreshold), "StoreOptions.Events.Daemon.HighWaterStalenessThreshold"),
            HighWaterProgressStall(daemon),
            new("Stop and drain timeout", Duration(daemon.StopAndDrainTimeout), "StoreOptions.Events.Daemon.StopAndDrainTimeout"),

            // What health check K04 prints beside the mode: a configuration finding says nothing this page does not.
            new("Transaction-scoped leadership lock", YesNo(events.UseAdvisoryLockTransaction), "StoreOptions.Events.UseAdvisoryLockTransaction"),

            // What a failing identity does under an async projection: Marten 10 parks it, and the Parked identities page lists them.
            new("Apply errors", ErrorAction(daemon, errors => errors.ApplyErrors), "StoreOptions.Projections.Errors.ApplyErrors"),
            new("Serialization errors", ErrorAction(daemon, errors => errors.SerializationErrors), "StoreOptions.Projections.Errors.SerializationErrors"),
        ];

        return new EventStoreConfiguration(
            values,
            metadataValues,
            daemonValues,
            EventTypeNames.Count(events.AllKnownEventTypes()),
            events.Projections().Count);
    }

    /// <summary>
    /// What the projections' error policy does for one kind of failure, or "not reported" where the store's daemon settings are not
    /// Marten's own <c>ProjectionOptions</c> (the same cast the daemon checks make).
    /// </summary>
    private static string ErrorAction(JasperFx.Events.Daemon.IReadOnlyDaemonSettings daemon, Func<JasperFx.Events.Daemon.ErrorHandlingOptions, JasperFx.Events.Daemon.ProjectionErrorAction> read) =>
        daemon is global::Marten.Events.Projections.ProjectionOptions projections ? read(projections.Errors).ToString() : "not reported";

    /// <summary>Describes every document type the store knows about, alias order.</summary>
    /// <param name="options">The store's read-only options.</param>
    /// <param name="isVisible">
    /// <c>MartenOptions.IsDocumentTypeVisible</c>, or <see langword="null" /> when the host set none.
    /// </param>
    public static IReadOnlyList<DocumentTypeConfiguration> DescribeDocumentTypes(
        IReadOnlyStoreOptions options,
        Func<Type, bool>? isVisible = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<DocumentTypeConfiguration> described = [];

        foreach (IDocumentType documentType in options.AllKnownDocumentTypes())
        {
            if (isVisible is not null && !isVisible(documentType.DocumentType))
            {
                continue;
            }

            described.Add(DescribeDocumentType(documentType));
        }

        described.Sort(static (left, right) => string.CompareOrdinal(left.Alias, right.Alias));
        return described;
    }

    /// <summary>Describes one document type's card.</summary>
    public static DocumentTypeConfiguration DescribeDocumentType(IDocumentType documentType)
    {
        ArgumentNullException.ThrowIfNull(documentType);

        var table = new Table(documentType.TableName);

        List<ConfigurationValue> values =
        [
            new(".NET type", documentType.DocumentType.FullName ?? documentType.DocumentType.Name, "StoreOptions.Schema.For<T>()"),
            new("Table", documentType.TableName.QualifiedName, "StoreOptions.Schema.For<T>().DatabaseSchemaName(...)"),
            new("Id member", documentType.IdMember?.Name ?? "unknown", "StoreOptions.Schema.For<T>().Identity(x => x.Id)"),
            new("Id type", TypeName(documentType.IdType), "StoreOptions.Schema.For<T>().Identity(...)"),
            new("Id strategy", documentType.IdStrategy?.GetType().Name ?? "unknown", "StoreOptions.Schema.For<T>().IdStrategy(...)"),
            new("Optimistic concurrency", YesNo(documentType.UseOptimisticConcurrency), "StoreOptions.Schema.For<T>().UseOptimisticConcurrency(true)"),
            new("Numeric revisions", YesNo(NumericRevisions(documentType)), "StoreOptions.Schema.For<T>().UseNumericRevisions(true)"),
            new("Delete style", DeleteStyleOf(documentType), "StoreOptions.Schema.For<T>().SoftDeleted()"),
            new("Tenancy", documentType.TenancyStyle.ToString(), "StoreOptions.Schema.For<T>().MultiTenanted()"),
            new("Hierarchy", YesNo(documentType.IsHierarchy()), "StoreOptions.Schema.For<T>().AddSubClass<TSub>()"),
            new("Casing", documentType.Casing.ToString(), "StoreOptions.Schema.For<T>().Casing(...)"),
            new("Enum storage", documentType.EnumStorage.ToString(), "StoreOptions.Schema.For<T>().EnumStorage(...)"),
        ];

        List<DuplicatedFieldConfiguration> duplicated = [];

        // The columns Marten really adds. A [Version] or [CreatedAt] member also shows up in
        // DuplicatedFields, naming the metadata column it lives in and creating no column of its own; it
        // is listed among this type's metadata, and listing it here as well would say the host duplicated
        // a member into a column it never asked for. See MartenDuplicatedFields.
        foreach (DuplicatedField field in MartenDuplicatedFields.Physical(documentType))
        {
            duplicated.Add(new DuplicatedFieldConfiguration(field.MemberName, field.ColumnName, field.PgType)
            {
                TypeNote = MartenColumnTypes.DeclaredTypeNote(field.PgType),
            });
        }

        List<ConfiguredIndex> indexes = [];
        foreach (IndexDefinition index in documentType.Indexes)
        {
            indexes.Add(new ConfiguredIndex(index.Name, Ddl(index, table)));
        }

        List<ConfiguredForeignKey> foreignKeys = [];
        foreach (ForeignKey key in documentType.ForeignKeys)
        {
            foreignKeys.Add(new ConfiguredForeignKey(
                key.Name,
                string.Join(", ", key.ColumnNames ?? []),
                key.LinkedTable?.QualifiedName ?? "unknown",
                string.Join(", ", key.LinkedNames ?? []),
                key.OnDelete.ToString()));
        }

        List<ConfiguredSubClass> subClasses = [];
        foreach (SubClassMapping subClass in documentType.SubClasses)
        {
            subClasses.Add(new ConfiguredSubClass(subClass.Alias, TypeName(subClass.DocumentType)));
        }

        // The metadata column set comes from DocumentTableInfo rather than from Metadata.X.Enabled,
        // because four of the columns are structural: tenant_id exists iff the type is conjoined,
        // mt_doc_type iff it is a hierarchy, and the soft-delete pair iff the delete style is soft -
        // and Metadata.IsSoftDeleted.Enabled reports true even for a type that has no mt_deleted column.
        List<string> metadataColumns = [];
        foreach (DocumentMetadataColumnInfo column in DocumentTableInfo.FromDocumentType(documentType).MetadataColumns)
        {
            metadataColumns.Add(column.ColumnName);
        }

        return new DocumentTypeConfiguration(
            documentType.Alias,
            documentType.DocumentType.Name,
            documentType.DocumentType.FullName ?? documentType.DocumentType.Name,
            documentType.TableName.QualifiedName,
            values,
            duplicated,
            indexes,
            foreignKeys,
            subClasses,
            metadataColumns);
    }

    /// <summary>
    /// The delete style, read from the concrete mapping.
    /// </summary>
    /// <remarks>
    /// <c>IDocumentType</c> does not carry <c>DeleteStyle</c> (Appendix B, U2) and the interface that
    /// does is internal to Marten - but every <c>IDocumentType</c> Marten hands back is a public
    /// <c>Marten.Schema.DocumentMapping</c>, which does. <c>Metadata.IsSoftDeleted.Enabled</c> is not a
    /// substitute: it is true on types that are not soft-deleted at all.
    /// </remarks>
    private static string DeleteStyleOf(IDocumentType documentType) => documentType is DocumentMapping mapping
        ? mapping.DeleteStyle.ToString()
        : "unknown";

    private static bool NumericRevisions(IDocumentType documentType) =>
        documentType is DocumentMapping mapping ? mapping.UseNumericRevisions : documentType.Metadata.Revision.Enabled;

    private static string Ddl(IndexDefinition index, Table table)
    {
        try
        {
            return index.ToDDL(table);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return index.Name;
        }
    }

    private static string TypeName(Type? type) => type?.Name ?? "unknown";

    /// <summary>
    /// The "High water progress stall" row (<c>HighWaterProgressStallThreshold</c>, JasperFx.Events 2.91 / Marten 9.51).
    /// </summary>
    /// <remarks>
    /// Null or non-positive means the check is off, as JasperFx reads it. A read that fails is "not reported" rather than a
    /// broken page.
    /// </remarks>
    internal static ConfigurationValue HighWaterProgressStall(JasperFx.Events.Daemon.IReadOnlyDaemonSettings daemon)
    {
        ArgumentNullException.ThrowIfNull(daemon);

        string value;
        try
        {
            value = daemon.HighWaterProgressStallThreshold is { } threshold && threshold > TimeSpan.Zero
                ? Duration(threshold)
                : "off";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            value = "not reported";
        }

        return new ConfigurationValue("High water progress stall", value, "StoreOptions.Events.Daemon.HighWaterProgressStallThreshold");
    }

    private static string YesNo(bool value) => value ? "yes" : "no";

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Duration(TimeSpan value) => value.ToString("g", CultureInfo.InvariantCulture);
}
