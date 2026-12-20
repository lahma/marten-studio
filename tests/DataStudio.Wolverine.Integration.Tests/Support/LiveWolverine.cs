using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using JasperFx.Resources;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Npgsql;

using Wolverine;
using Wolverine.Persistence.Durability;
using Wolverine.Runtime;
using Wolverine.Transports;

namespace DataStudio.Wolverine.Integration.Tests.Support;

/// <summary>What a live test puts in a message store, so that what the page shows can be compared with it.</summary>
/// <param name="Incoming">Envelopes in the durable inbox.</param>
/// <param name="Scheduled">Scheduled envelopes.</param>
/// <param name="Outgoing">Envelopes in the durable outbox.</param>
/// <param name="Handled">Handled envelopes.</param>
/// <param name="DeadLetters">Dead letters.</param>
public sealed record SeededCounts(int Incoming, int Scheduled, int Outgoing, int Handled, int DeadLetters);

/// <summary>A real Wolverine on the live PostgreSQL, with the Wolverine module registered beside it (D57), and the helpers every live class shares.</summary>
internal static class LiveWolverine
{
    /// <summary>
    /// Starts a Wolverine host with no handler (so there is nothing to generate and no runtime compiler is needed), in <c>Serverless</c> durability so that no agent claims, recovers or moves what a test seeds, with its
    /// message tables built at start as a host's resource setup does, and the module registered beside it.
    /// </summary>
    /// <param name="persistence">Wolverine's own persistence, and anything else a test sets on its options.</param>
    /// <param name="studio">The module's options.</param>
    /// <param name="services">The host's own services.</param>
    public static async Task<IHost> StartAsync(Action<WolverineOptions> persistence, Action<WolverineModuleOptions>? studio = null, Action<IServiceCollection>? services = null)
    {
        IHost host = Host.CreateDefaultBuilder()
            .UseEnvironment(Environments.Production)
            .UseWolverine(options =>
            {
                options.ServiceName = "wm-4";
                options.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Static;
                options.Durability.Mode = DurabilityMode.Serverless;
                options.Discovery.DisableConventionalDiscovery();
                options.Services.AddResourceSetupOnStartup();
                persistence(options);
            })
            .ConfigureServices(host =>
            {
                RemoveTheShellsStartupGuard(host.AddDataStudio().AddWolverine(studio).Services);
                services?.Invoke(host);
            })
            .Build();

        try
        {
            await host.StartAsync();
        }
        catch
        {
            host.Dispose();
            throw;
        }

        return host;
    }

    /// <summary>The shell's own hosted service checks that the studio was mapped; a host with no endpoints has nothing to map, and these tests are about the Wolverine module.</summary>
    public static void RemoveTheShellsStartupGuard(IServiceCollection services)
    {
        foreach (ServiceDescriptor descriptor in services.Where(static x => x.ServiceType == typeof(IHostedService) && x.ImplementationType?.Namespace == "DataStudio.Internal").ToList())
        {
            services.Remove(descriptor);
        }
    }

    /// <summary>The module's catalog, as the host the test started has it.</summary>
    /// <param name="host">The running host.</param>
    public static WolverineStoreList Stores(IHost host) => host.Services.GetRequiredService<WolverineStoreCatalog>().Stores();

    /// <summary>The module's real reading of this host's Wolverine, which a page's container is built over.</summary>
    /// <param name="host">The running host.</param>
    public static IWolverineStoreParts PartsOf(IHost host) =>
        new WolverineRuntimeStoreParts(host.Services, host.Services.GetRequiredService<IHostApplicationLifetime>());

    /// <summary>A bUnit container for the studio with the module, reading this host's real stores.</summary>
    /// <param name="host">The running host.</param>
    /// <param name="configure">The module's options.</param>
    /// <param name="clock">The studio container's own clock, or <see langword="null" /> for the system's.</param>
    /// <param name="more">Registers more in the studio's container: a host's own audit sink or replay gate.</param>
    public static WolverineShellContext Context(IHost host, Action<WolverineModuleOptions>? configure = null, TimeProvider? clock = null, Action<IServiceCollection>? more = null) =>
        new(
            PartsOf(host),
            configure,
            services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IWolverineDurabilityParts>(new WolverineRuntimeDurabilityParts(host.Services)));

                // The studio's container is the test's own, apart from the Wolverine host's: a clock given here is the page's "now" and nothing of the host's.
                if (clock is not null)
                {
                    services.Replace(ServiceDescriptor.Singleton(clock));
                }

                more?.Invoke(services);
            });

    /// <summary>Renders the Message stores page of a container and waits for it to settle on its one main content.</summary>
    /// <param name="context">The container.</param>
    /// <param name="address">The address the circuit is at, relative to the studio's base.</param>
    public static IRenderedComponent<WolverineHome> RenderPage(WolverineShellContext context, string address = "studio/wolverine")
    {
        context.Navigate(address);
        IRenderedComponent<WolverineHome> page = context.Render<WolverineHome>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        return page;
    }

    /// <summary>The cells of one row of the page's table, whitespace collapsed.</summary>
    /// <param name="page">The page.</param>
    /// <param name="index">The row.</param>
    public static string[] Row(IRenderedComponent<WolverineHome> page, int index) =>
        [.. page.FindAll("table.ms-table")[0].QuerySelectorAll("tbody tr")[index].QuerySelectorAll("td").Select(static x => System.Text.RegularExpressions.Regex.Replace(CellText(x).Trim(), @"\s+", " "))];

    /// <summary>A cell's text without the notes beside it (a hint's popover holds a sentence the cell's value is not).</summary>
    private static string CellText(AngleSharp.Dom.IElement cell)
    {
        AngleSharp.Dom.IElement copy = (AngleSharp.Dom.IElement) cell.Clone(true);

        foreach (AngleSharp.Dom.IElement note in copy.QuerySelectorAll(".ms-hint-popover"))
        {
            note.Remove();
        }

        return copy.TextContent;
    }

    /// <summary>
    /// Puts <paramref name="counts" /> in a store through Wolverine's own inbox and outbox: incoming and scheduled envelopes, outgoing ones, handled ones (stored, then marked), and dead letters (stored, then moved).
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="counts">What to put there.</param>
    /// <param name="ownerId">The node that owns the incoming and outgoing envelopes.</param>
    public static async Task SeedAsync(IMessageStore store, SeededCounts counts, int ownerId = 0)
    {
        for (int i = 0; i < counts.Incoming; i++)
        {
            await store.Inbox.StoreIncomingAsync(Envelope(EnvelopeStatus.Incoming, ownerId));
        }

        for (int i = 0; i < counts.Scheduled; i++)
        {
            Envelope scheduled = Envelope(EnvelopeStatus.Scheduled, ownerId);
            scheduled.ScheduledTime = DateTimeOffset.UtcNow.AddHours(1);
            await store.Inbox.StoreIncomingAsync(scheduled);
        }

        for (int i = 0; i < counts.Outgoing; i++)
        {
            await store.Outbox.StoreOutgoingAsync(Envelope(EnvelopeStatus.Outgoing, ownerId), ownerId);
        }

        for (int i = 0; i < counts.Handled; i++)
        {
            Envelope handled = Envelope(EnvelopeStatus.Incoming, ownerId);
            await store.Inbox.StoreIncomingAsync(handled);
            await store.Inbox.MarkIncomingEnvelopeAsHandledAsync(handled);
        }

        for (int i = 0; i < counts.DeadLetters; i++)
        {
            Envelope dead = Envelope(EnvelopeStatus.Incoming, ownerId);
            await store.Inbox.StoreIncomingAsync(dead);
            await store.Inbox.MoveToDeadLetterStorageAsync(dead, new InvalidOperationException("seeded by a live test"));
        }
    }

    /// <summary>
    /// Puts one dead letter in a store through Wolverine's own inbox: a message of the given type, with a JSON body, an optional tenant of its envelope and an optional <c>Authorization</c> header, moved to dead letter storage with
    /// the given exception. Returns its id.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="messageType">The envelope's message type.</param>
    /// <param name="exception">What failed.</param>
    /// <param name="tenant">The envelope's tenant, or <see langword="null" />.</param>
    /// <param name="body">The stored body, as JSON text.</param>
    /// <param name="authorization">The value of an <c>Authorization</c> header, or <see langword="null" /> for none.</param>
    public static async Task<Guid> SeedDeadLetterAsync(IMessageStore store, string messageType, Exception exception, string? tenant = null, string body = "{\"order\":1}", string? authorization = null)
    {
        Envelope dead = Envelope(EnvelopeStatus.Incoming, 0);
        dead.MessageType = messageType;
        dead.TenantId = tenant;
        dead.Data = System.Text.Encoding.UTF8.GetBytes(body);

        if (authorization is not null)
        {
            dead.Headers["Authorization"] = authorization;
        }

        await store.Inbox.StoreIncomingAsync(dead);
        await store.Inbox.MoveToDeadLetterStorageAsync(dead, exception);

        return dead.Id;
    }

    /// <summary>Renders the Dead letter queue of a container and waits for it to settle on its one main content.</summary>
    /// <param name="context">The container.</param>
    /// <param name="query">The query string of the address, with its question mark, or none.</param>
    public static IRenderedComponent<WolverineDeadLetters> RenderQueue(WolverineShellContext context, string query = "")
    {
        context.Navigate("studio/wolverine/dead-letters" + query);
        IRenderedComponent<WolverineDeadLetters> page = context.Render<WolverineDeadLetters>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        return page;
    }

    /// <summary>Renders one dead letter of a container and waits for it to settle on its one main content.</summary>
    /// <param name="context">The container.</param>
    /// <param name="id">The id in the address.</param>
    /// <param name="query">More of the query string, starting with an ampersand, or none.</param>
    public static IRenderedComponent<WolverineDeadLetter> RenderDeadLetter(WolverineShellContext context, Guid id, string query = "")
    {
        context.Navigate("studio/wolverine/dead-letters/message?id=" + id.ToString("D") + query);
        IRenderedComponent<WolverineDeadLetter> page = context.Render<WolverineDeadLetter>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        return page;
    }

    /// <summary>Renders the Stuck messages of a container and waits for it to settle on its one main content.</summary>
    /// <param name="context">The container.</param>
    public static IRenderedComponent<WolverineStuck> RenderStuck(WolverineShellContext context)
    {
        context.Navigate("studio/wolverine/stuck");
        IRenderedComponent<WolverineStuck> page = context.Render<WolverineStuck>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        return page;
    }

    /// <summary>Renders the Scheduled messages of a container and waits for it to settle on its one main content.</summary>
    /// <param name="context">The container.</param>
    /// <param name="query">The query string of the address, with its question mark, or none.</param>
    public static IRenderedComponent<WolverineScheduled> RenderScheduled(WolverineShellContext context, string query = "")
    {
        context.Navigate("studio/wolverine/scheduled" + query);
        IRenderedComponent<WolverineScheduled> page = context.Render<WolverineScheduled>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        return page;
    }

    /// <summary>
    /// Puts one envelope in a store through Wolverine's own inbox or outbox: an incoming or scheduled one in the inbox, an outgoing one in the outbox, owned by <paramref name="ownerId" />, of the given type. Returns its id.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="status">Incoming, scheduled or outgoing.</param>
    /// <param name="ownerId">The node that owns it, or 0.</param>
    /// <param name="messageType">The envelope's message type.</param>
    /// <param name="scheduledTime">When a scheduled envelope is due.</param>
    /// <param name="sagaId">The saga id the envelope carries (Wolverine reads it back from the stored body).</param>
    /// <param name="groupId">The group id the envelope carries (its own column).</param>
    public static async Task<Guid> SeedEnvelopeAsync(IMessageStore store, EnvelopeStatus status, int ownerId, string messageType = "Seeded", DateTimeOffset? scheduledTime = null, string? sagaId = null, string? groupId = null)
    {
        Envelope envelope = Envelope(status, ownerId);
        envelope.MessageType = messageType;
        envelope.ScheduledTime = scheduledTime;
        envelope.SagaId = sagaId;
        envelope.GroupId = groupId;

        if (status == EnvelopeStatus.Outgoing)
        {
            await store.Outbox.StoreOutgoingAsync(envelope, ownerId);
        }
        else
        {
            await store.Inbox.StoreIncomingAsync(envelope);
        }

        return envelope.Id;
    }

    private static Envelope Envelope(EnvelopeStatus status, int ownerId) => new()
    {
        Id = Guid.NewGuid(),
        Data = [1, 2, 3, 4],
        MessageType = "Seeded",
        Destination = status == EnvelopeStatus.Outgoing ? new Uri("tcp://localhost:5999") : TransportConstants.RepliesUri,
        ContentType = EnvelopeConstants.JsonContentType,
        Source = "wm-4",
        OwnerId = ownerId,
        SentAt = DateTimeOffset.UtcNow,
        Status = status,
    };

    /// <summary>
    /// What a database holds that Wolverine owns, as text: every row of every table of the message schema, hashed and ordered, every object (<c>pg_class</c>) of every schema but the catalogs', and every function (<c>pg_proc</c>) of the message schema with its body hashed. Two snapshots are
    /// equal only if nothing was written, changed or created between them.
    /// </summary>
    /// <param name="connectionString">The database.</param>
    /// <param name="schema">The message schema.</param>
    public static async Task<string> SnapshotAsync(string connectionString, string schema)
    {
        System.Text.StringBuilder snapshot = new();
        await using NpgsqlConnection connection = new(connectionString);
        await connection.OpenAsync();

        List<string> tables = [];

        await using (NpgsqlCommand list = new("select tablename from pg_tables where schemaname = @schema order by tablename", connection))
        {
            list.Parameters.AddWithValue("schema", schema);

            await using NpgsqlDataReader reader = await list.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        foreach (string table in tables)
        {
            await using NpgsqlCommand rows = new($"select coalesce(string_agg(md5(t::text), ',' order by md5(t::text)), '') from {WolverineFixture.Quote(schema)}.{WolverineFixture.Quote(table)} t", connection);
            snapshot.Append(table).Append(": ").AppendLine((string?) await rows.ExecuteScalarAsync());
        }

        await using (NpgsqlCommand objects = new(
            "select n.nspname || '.' || c.relname || ' ' || c.relkind::text from pg_class c join pg_namespace n on n.oid = c.relnamespace where n.nspname not in ('pg_catalog', 'information_schema', 'pg_toast') order by 1",
            connection))
        {
            await using NpgsqlDataReader reader = await objects.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                snapshot.AppendLine(reader.GetString(0));
            }
        }

        // The functions of the message schema too: a read that replaced one would change what its body says.
        await using (NpgsqlCommand functions = new(
            "select n.nspname || '.' || p.proname || '(' || pg_get_function_identity_arguments(p.oid) || ') ' || md5(p.prosrc) from pg_proc p join pg_namespace n on n.oid = p.pronamespace where n.nspname = @schema order by 1",
            connection))
        {
            functions.Parameters.AddWithValue("schema", schema);

            await using NpgsqlDataReader reader = await functions.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                snapshot.AppendLine("function " + reader.GetString(0));
            }
        }

        return snapshot.ToString();
    }

    /// <summary>The names of the tables of a database whose names start with <c>wolverine_</c>, in any schema.</summary>
    /// <param name="connectionString">The database.</param>
    public static async Task<string[]> WolverineTablesAsync(string connectionString)
    {
        await using NpgsqlConnection connection = new(connectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand command = new("select schemaname || '.' || tablename from pg_tables where tablename like 'wolverine\\_%' order by 1", connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync();

        List<string> tables = [];

        while (await reader.ReadAsync())
        {
            tables.Add(reader.GetString(0));
        }

        return [.. tables];
    }

    /// <summary>The runtime of a started host.</summary>
    /// <param name="host">The running host.</param>
    public static IWolverineRuntime Runtime(IHost host) => host.Services.GetRequiredService<IWolverineRuntime>();
}
