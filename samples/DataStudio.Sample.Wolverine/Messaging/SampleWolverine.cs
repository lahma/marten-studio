using JasperFx.Resources;

using Marten;

using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Marten;

namespace DataStudio.Sample.Wolverine.Messaging;

/// <summary>
/// The sample's Wolverine application: one PostgreSQL database holds Marten's tables and Wolverine's own message tables (the durable inbox, outbox, scheduled messages and dead letters), which is what the Wolverine module of
/// Data Studio reads. It is configured the way issue #220's host is.
/// </summary>
internal static class SampleWolverine
{
    /// <summary>The service name.</summary>
    public const string ServiceName = "DataStudio.Sample.Wolverine";

    /// <summary>The schema of Wolverine's message tables.</summary>
    public const string MessageSchema = "wolverine";

    /// <summary>The schema of the billing store's own message tables.</summary>
    public const string BillingMessageSchema = "wolverine_billing";

    /// <summary>The tenants of the main Marten store, which is conjoined: every order of one database, a tenant id on each row.</summary>
    public static readonly string[] TenantIds = ["acme", "globex", "initech"];

    /// <summary>
    /// The name of the webhook queue. Its local address, <c>local://webhooks?code=abc123</c>, carries a secret in its query, as an HTTP endpoint's address does (Wolverine's HTTP transport makes the address the outbound URL itself),
    /// so that what the Wolverine module draws for an address can be seen masked.
    /// </summary>
    public const string WebhookQueue = "webhooks?code=abc123";

    /// <summary>The name of the queue that listens for a message nothing handles.</summary>
    public const string NoticeQueue = "notices";

    /// <summary>Configures Wolverine, Marten integrated with it, and the billing store.</summary>
    /// <param name="options">Wolverine's options.</param>
    /// <param name="connectionString">The PostgreSQL database.</param>
    public static void Configure(WolverineOptions options, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        options.ServiceName = ServiceName;
        options.Discovery.IncludeAssembly(typeof(PlaceOrderHandler).Assembly);

        // Handlers are generated when the host starts: the sample has no build step for Wolverine's generated code.
        options.UseRuntimeCompilation();

        // Several nodes could share this database: Balanced makes each a node with an owner of its agents, and the Nodes and agents page has a node to show.
        options.Durability.Mode = DurabilityMode.Balanced;
        options.Durability.MessageStorageSchemaName = MessageSchema;

        // The inbox table partitioned by status, as Wolverine 7 offers it on PostgreSQL.
        options.Durability.EnableInboxPartitioning = true;

        // A message stuck in the inbox or the outbox for ten minutes is Wolverine's to recover or to show as stale, as in the host of #220.
        options.Durability.InboxStaleTime = TimeSpan.FromMinutes(10);
        options.Durability.OutboxStaleTime = TimeSpan.FromMinutes(10);

        // A message nothing handles is a dead letter, with the exception Wolverine writes for it.
        options.UnknownMessageBehavior = UnknownMessageBehavior.DeadLetterQueue;

        // Every local queue is durable, so that what it holds (and a message scheduled for later) is in the inbox, where the Wolverine module reads it.
        options.Policies.UseDurableLocalQueues();
        options.Policies.AutoApplyTransactions();

        // A failure with a business meaning goes straight to the dead letters; any other exception is retried three times first (Wolverine's default) and then goes there too.
        options.OnException<PaymentDeclinedException>().MoveToErrorQueue();
        options.OnException<StockUnavailableException>().MoveToErrorQueue();

        // A transient failure pauses the message's own durable local queue for thirty minutes: the failing message is requeued, and the messages sent to the queue meanwhile are released to the inbox with no owner, where
        // Wolverine's recovery leaves them alone while the listener is not accepting (it asks for none of them). They are what the Stuck messages page shows: Wolverine's own read of recoverable incoming messages counts
        // an incoming row that no node owns at once, at any stale time (status 'Incoming' and owner 0, or older than InboxStaleTime). Requeue() is three attempts: after two pauses the third failure of a SyncInventory
        // dead-letters it, about an hour in.
        options.OnException<InventoryUnavailableException>().Requeue().AndPauseProcessing(TimeSpan.FromMinutes(30));

        options.PublishMessage<UnknownNotice>().ToLocalQueue(NoticeQueue);
        options.PublishMessage<WebhookEvent>().ToLocalQueue(WebhookQueue);

        // The main store: conjoined multi-tenancy, Wolverine's tables in the same database, and event subscriptions distributed by Wolverine's own agents.
        options.Services.AddMarten(marten =>
            {
                marten.Connection(connectionString);
                marten.DatabaseSchemaName = "orders";
                marten.Policies.AllDocumentsAreMultiTenanted();
                marten.Schema.For<Order>();
            })
            .UseLightweightSessions()
            .ApplyAllDatabaseChangesOnStartup()
            .IntegrateWithWolverine(integration =>
            {
                integration.MessageStorageSchemaName = MessageSchema;
                integration.UseWolverineManagedEventSubscriptionDistribution = true;
            });

        // An ancillary store, integrated with Wolverine by its marker type: the Wolverine module lists it beside the main one.
        options.Services.AddMartenStore<IBillingStore>(marten =>
            {
                marten.Connection(connectionString);
                marten.DatabaseSchemaName = "billing";
                marten.Policies.AllDocumentsAreMultiTenanted();
                marten.Schema.For<Invoice>();
            })
            .ApplyAllDatabaseChangesOnStartup()
            // Its message tables in a schema of their own: by default an ancillary store's go in the main store's, which is one message store and not two.
            .IntegrateWithWolverine(integration => integration.SchemaName = BillingMessageSchema);

        // Wolverine's own tables are created when the host starts.
        options.Services.AddResourceSetupOnStartup();
    }
}
