using System.Diagnostics.CodeAnalysis;
using System.Text;

using Fisher;

using JasperFx.Documents;
using JasperFx.Events;
using JasperFx.Events.Daemon;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;

namespace DataStudio.Fisher.Services;

/// <summary>
/// One Fisher store the application registered, as the studio names it.
/// </summary>
/// <param name="Key">
/// <c>default</c> for the host's own <c>IDocumentStore</c>, or the marker interface's type name for a store registered with <c>AddFisherStore</c>. It is known without building the store, and
/// it is what travels in the URL and in <see cref="FisherStoreResource.Store" />.
/// </param>
/// <param name="DisplayName">What a person reads in the picker.</param>
/// <param name="ServiceType">The service type to resolve the store through.</param>
internal sealed record FisherStoreRegistration(string Key, string DisplayName, Type ServiceType)
{
    /// <summary>This registration as a source of the shared studio.</summary>
    public StudioSourceRegistration AsSource() => new(Key, DisplayName, StudioSourceKind.Store);
}

/// <summary>
/// The Fisher stores this application registered, discovered from the service collection.
/// </summary>
/// <remarks>
/// <para>
/// Constructed with the <see cref="IServiceCollection" /> when the module is registered and scanned <em>lazily</em> on first use, because the host's own <c>AddFisher(...)</c> is routinely
/// called after the studio's and a scan at registration time would find nothing. Nothing is resolved before a page asks: registering the studio never builds a store, and building one opens
/// no file.
/// </para>
/// <para>
/// The scan keys on descriptors whose service type is an interface assignable to <see cref="IDocumentStore" />: the host's own store (registered as <see cref="IDocumentStore" />) and every
/// store registered with <c>AddFisherStore&lt;T&gt;</c> (registered as its marker interface <c>T</c>). The concrete <see cref="DocumentStore" /> Fisher also registers is the same singleton and is
/// not a second store, and an open generic is never one.
/// </para>
/// <para>
/// A store is matched to the tooling Fisher registers for it by its subject, <c>fisher://&lt;store name&gt;</c>, the name being <c>StoreOptions.StoreName</c>: the event store, the document
/// diagnostics writer and the projection coordinator (the primary's, or <c>IProjectionCoordinator&lt;T&gt;</c> for a store registered with a marker). Each is looked up only when asked for,
/// and none of them is built here.
/// </para>
/// <para>
/// A store that will not build is cached as unavailable for ten seconds and logged once per window (the shared event 9210, with the exception's type and never its words).
/// </para>
/// <para>
/// A failure that belongs to the caller's own scope is not the store's and is never cached: the registry is a singleton and the provider it is handed is the caller's scope (a circuit's, or a
/// background run's own), so the container's own disposal passes through (see <see cref="TryResolve" />). The match is the name Microsoft's container gives its disposal, so a store whose own
/// construction uses another disposed container of that kind throws on every call instead of being cached: only a broken host gets there.
/// </para>
/// </remarks>
internal sealed class FisherStoreRegistry
{
    /// <summary>The key of the host's own <c>IDocumentStore</c>.</summary>
    public const string DefaultStoreKey = "default";

    private static readonly TimeSpan FailureCacheWindow = TimeSpan.FromSeconds(10);

    private readonly IServiceCollection services;
    private readonly TimeProvider timeProvider;
    private readonly Lock gate = new();
    private readonly Dictionary<string, StoreAvailability> failures = new(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyList<FisherStoreRegistration>? scanned;

    /// <param name="services">The application's service collection, scanned on first use.</param>
    public FisherStoreRegistry(IServiceCollection services) : this(services, TimeProvider.System)
    {
    }

    /// <param name="services">The application's service collection, scanned on first use.</param>
    /// <param name="timeProvider">The clock of the failure cache.</param>
    public FisherStoreRegistry(IServiceCollection services, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this.services = services;
        this.timeProvider = timeProvider;
    }

    /// <summary>Every registered store, the default one first. Scanned once, on first use.</summary>
    public IReadOnlyList<FisherStoreRegistration> Registrations() => scanned ?? Scan();

    /// <summary>The registration with this key, ignoring case, or <see langword="null" />.</summary>
    /// <param name="key">The key the URL carried.</param>
    public FisherStoreRegistration? Find(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        foreach (FisherStoreRegistration registration in Registrations())
        {
            if (string.Equals(registration.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return registration;
            }
        }

        return null;
    }

    /// <summary>Builds the store behind <paramref name="registration" />, or says why it could not be built.</summary>
    /// <remarks>
    /// An <see cref="ObjectDisposedException" /> of the container itself (<c>ObjectName</c> is <c>IServiceProvider</c>: the caller's circuit was disposed mid-load, or the host is shutting down) is the
    /// caller's failure and not the store's: like a cancellation it propagates, is not cached and is not logged here, so one visitor's closed circuit never marks the store unavailable for every other
    /// visitor. A disposal of any other object, thrown by the store's own construction, is a store failure as before.
    /// </remarks>
    /// <param name="registration">A registration this registry answered.</param>
    /// <param name="provider">The container to resolve the store from.</param>
    /// <param name="store">The store, when available.</param>
    public StoreAvailability TryResolve(
        FisherStoreRegistration registration,
        IServiceProvider provider,
        [NotNullWhen(true)] out IDocumentStore? store)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(provider);

        store = null;

        lock (gate)
        {
            if (failures.TryGetValue(registration.Key, out StoreAvailability? cached)
                && cached.At is { } failedAt
                && timeProvider.GetUtcNow() - failedAt < FailureCacheWindow)
            {
                return cached;
            }
        }

        try
        {
            store = (IDocumentStore) provider.GetRequiredService(registration.ServiceType);

            lock (gate)
            {
                failures.Remove(registration.Key);
            }

            return StoreAvailability.Available;
        }
        catch (Exception exception) when (exception is not OperationCanceledException && !IsCallerDisposed(exception))
        {
            // The exception's type and never its words: what a failed store says may carry the host's own text, and a connection string is a secret (D33).
            string type = exception.GetType().Name;
            StoreAvailability unavailable = StoreAvailability.Unavailable(FisherWords.StoreCouldNotBeBuilt(type), timeProvider.GetUtcNow());

            lock (gate)
            {
                failures[registration.Key] = unavailable;
            }

            // The failure cache above expires every ten seconds and every polling page asks again, so the Warning is throttled across them: once per store and kind of failure per
            // window, Debug in between. A provider without the studio's throttle (a test's) always says Warning.
            LogLevel level = StudioLogThrottle.LevelOrWarning(
                provider.GetService<StudioLogThrottle>(),
                "Store.Resolve",
                registration.Key,
                null,
                StudioLogThrottle.KindOf(exception));

            provider.GetService<ILoggerFactory>()?
                .CreateLogger<FisherStoreRegistry>()
                .StoreUnavailable(level, registration.Key, registration.ServiceType.FullName ?? registration.ServiceType.Name, type);

            return unavailable;
        }
    }

    /// <summary>The event store Fisher registered for <paramref name="store" />, matched by subject, or <see langword="null" />. Asked for, never built here.</summary>
    /// <param name="store">The store.</param>
    /// <param name="provider">The container.</param>
    public static IEventStore? FindEventStore(IDocumentStore store, IServiceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(provider);

        Uri subject = SubjectOf(store);

        return provider.GetServices<IEventStore>().FirstOrDefault(x => x.Subject == subject);
    }

    /// <summary>The document diagnostics writer Fisher registered for <paramref name="store" />, matched by subject, or <see langword="null" />.</summary>
    /// <param name="store">The store.</param>
    /// <param name="provider">The container.</param>
    public static IDocumentStoreDiagnosticsWriter? FindDiagnosticsWriter(IDocumentStore store, IServiceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(provider);

        Uri subject = SubjectOf(store);

        return provider.GetServices<IDocumentStoreDiagnosticsWriter>().FirstOrDefault(x => x.Subject == subject);
    }

    /// <summary>
    /// The projection coordinator the application registered for the store, or <see langword="null" /> when it registered none in this process: the non-generic one for the host's own store,
    /// <c>IProjectionCoordinator&lt;T&gt;</c> for a store registered with the marker interface <c>T</c>. It is the application's own, never one the studio builds (the daemon is never built here).
    /// </summary>
    /// <param name="registration">The store's registration.</param>
    /// <param name="provider">The container.</param>
    public static IProjectionCoordinator? FindCoordinator(FisherStoreRegistration registration, IServiceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(provider);

        return registration.ServiceType == typeof(IDocumentStore)
            ? provider.GetService<IProjectionCoordinator>()
            : provider.GetService(typeof(IProjectionCoordinator<>).MakeGenericType(registration.ServiceType)) as IProjectionCoordinator;
    }

    /// <summary>The subject Fisher gives a store: <c>fisher://</c> and its sanitized <c>StoreOptions.StoreName</c>.</summary>
    /// <param name="store">The store.</param>
    internal static Uri SubjectOf(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        return new Uri("fisher://" + Sanitize(store.Options.StoreName));
    }

    /// <summary>
    /// Fisher's own fold of a store name into a URI host, which <see cref="IEventStore.Subject" /> carries: letters, digits, <c>-</c>, <c>.</c> and <c>_</c> survive in lower case, anything
    /// else becomes <c>-</c>, the ends are trimmed, and nothing left is the default store's name. <c>FisherStoreRegistryTests</c> pins it against a real store.
    /// </summary>
    internal static string Sanitize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return StoreOptions.DefaultStoreName.ToLowerInvariant();
        }

        StringBuilder builder = new(name.Length);
        foreach (char c in name.ToLowerInvariant())
        {
            builder.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' ? c : '-');
        }

        string sanitized = builder.ToString().Trim('-');

        return sanitized.Length == 0 ? StoreOptions.DefaultStoreName.ToLowerInvariant() : sanitized;
    }

    /// <summary>
    /// <c>IArchiveStore</c> reads as "Archive Store": the interface's leading <c>I</c> goes and the PascalCase is split, because the type name is a C# convention and the picker is for a person.
    /// </summary>
    internal static string DisplayNameFor(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        string name = serviceType.Name;
        if (name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]))
        {
            name = name[1..];
        }

        StringBuilder display = new(name.Length + 8);
        for (int i = 0; i < name.Length; i++)
        {
            char current = name[i];
            bool boundary = i > 0
                && char.IsUpper(current)
                && (!char.IsUpper(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1])));

            if (boundary)
            {
                display.Append(' ');
            }

            display.Append(current);
        }

        return display.ToString();
    }

    /// <summary>
    /// Whether <paramref name="exception" /> is the container's own disposal - the caller's scope (a circuit that went away mid-load) or the host shutting down - which is the caller's failure and not the store's.
    /// Another object's disposal, thrown by a store's own construction, is still a store failure.
    /// </summary>
    private static bool IsCallerDisposed(Exception exception) =>
        exception is ObjectDisposedException { ObjectName: nameof(IServiceProvider) };

    private IReadOnlyList<FisherStoreRegistration> Scan()
    {
        lock (gate)
        {
            if (scanned is not null)
            {
                return scanned;
            }

            List<FisherStoreRegistration> found = [];
            HashSet<Type> seen = [];

            foreach (ServiceDescriptor descriptor in services)
            {
                Type serviceType = descriptor.ServiceType;

                // An open generic is never a store (the coordinators are registered that way), and neither is the concrete DocumentStore Fisher registers beside IDocumentStore: a
                // store is resolved through an interface, the host's own through IDocumentStore and a second one through its marker.
                if (serviceType.IsGenericTypeDefinition
                    || serviceType.ContainsGenericParameters
                    || !serviceType.IsInterface
                    || !typeof(IDocumentStore).IsAssignableFrom(serviceType)
                    || !seen.Add(serviceType))
                {
                    continue;
                }

                found.Add(serviceType == typeof(IDocumentStore)
                    ? new FisherStoreRegistration(DefaultStoreKey, "Default", serviceType)
                    : new FisherStoreRegistration(serviceType.Name, DisplayNameFor(serviceType), serviceType));
            }

            // The default store first, then the others by display name, so the picker's order does not depend on the order the application registered them in.
            found.Sort(static (left, right) =>
            {
                if (left.Key == DefaultStoreKey)
                {
                    return right.Key == DefaultStoreKey ? 0 : -1;
                }

                return right.Key == DefaultStoreKey
                    ? 1
                    : string.Compare(left.DisplayName, right.DisplayName, StringComparison.OrdinalIgnoreCase);
            });

            scanned = found;
            return scanned;
        }
    }
}
