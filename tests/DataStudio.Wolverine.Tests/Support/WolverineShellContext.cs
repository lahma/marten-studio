using Bunit;

using DataStudio.Marten.Tests.Support;
using DataStudio.Services;
using DataStudio.Services.Settings;
using DataStudio.Wolverine.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>
/// A bUnit context for a host that added the shell and the Wolverine module and nothing else: the container is the one <c>AddDataStudio().AddWolverine()</c> leaves, so every shell and module service is the real
/// registration, with what the runtime holds replaced by the stores a test names (the fast suite's fake of it, or the live suite's real reading of a Wolverine that is running) and the application's authorization service by a recording one. There is no Wolverine runtime and no
/// database in this suite, and no other module.
/// </summary>
internal sealed class WolverineShellContext : BunitContext
{
    /// <summary>The shell's options, as a host's <c>AddDataStudio(options => ...)</c> would set them; read live.</summary>
    public DataStudioOptions ShellOptions { get; } = new();

    /// <summary>The circuit's visitor.</summary>
    public TestAuthenticationStateProvider AuthenticationState { get; } = new();

    /// <summary>The module's options, which the module's own services read live.</summary>
    public WolverineModuleOptions Options { get; } = new();

    /// <summary>The policies' answers and the questions they were asked.</summary>
    public RecordingAuthorizationService Authorization { get; } = new();

    /// <summary>Every event the module wrote to the application's log.</summary>
    public CapturingLoggerProvider Log { get; } = new();

    /// <summary>What the module's stores catalog reads.</summary>
    public IWolverineStoreParts Parts { get; }

    /// <summary>Builds the context over <paramref name="parts" />.</summary>
    /// <param name="parts">What the catalog reads: the stores a fake runtime holds, or a real one's.</param>
    /// <param name="configure">Sets the module's options before anything reads them.</param>
    /// <param name="replaceServices">Replaces services in the container the real registration built.</param>
    public WolverineShellContext(IWolverineStoreParts parts, Action<WolverineModuleOptions>? configure = null, Action<IServiceCollection>? replaceServices = null)
    {
        Parts = parts;
        configure?.Invoke(Options);
        JSInterop.Mode = JSRuntimeMode.Loose;

        Services.AddLogging(static builder => builder.SetMinimumLevel(LogLevel.Debug));

        // What bUnit itself registered (its JS runtime, its navigation manager, its component activator): the framework registration the shell makes would replace each with the server's own, and the test's own
        // doubles are the ones that must answer.
        Dictionary<Type, ServiceDescriptor> bunit = Services
            .GroupBy(static x => x.ServiceType)
            .Where(static x => !x.Key.IsGenericTypeDefinition)
            .ToDictionary(static x => x.Key, static x => x.Last());

        // What a host's container holds before the studio is added and the shell's registration reads.
        WebApplicationBuilder host = WebApplication.CreateBuilder();
        Services.AddSingleton<IConfiguration>(host.Configuration);
        Services.AddSingleton<IHostEnvironment>(host.Environment);
        Services.AddSingleton<IWebHostEnvironment>(host.Environment);

        // The real registration: the shell's services and the module.
        Services.AddDataStudio().AddWolverine();

        foreach (ServiceDescriptor descriptor in bunit.Values)
        {
            Services.Add(descriptor);
        }

        // The circuit is the one root here: what the shell scopes to a circuit is one instance of the context.
        Services.AddSingleton<StudioActivity>();
        Services.AddSingleton<ToastService>();
        Services.AddSingleton<StudioLiveUpdatesFactory>();
        Services.AddSingleton<StudioRailBadges>();
        Services.AddSingleton<StudioRailEntries>();

        // The options objects the test holds, read live by everything that asks for them.
        Services.AddSingleton<IOptions<DataStudioOptions>>(Microsoft.Extensions.Options.Options.Create(ShellOptions));
        Services.AddSingleton<IOptions<WolverineModuleOptions>>(Microsoft.Extensions.Options.Options.Create(Options));

        // The circuit is the one root, so what the real registration scopes to a circuit (the module's state, authorization and gate) is a singleton here, as the ring that reads the gate is.
        foreach (ServiceDescriptor scoped in Services.Where(static x => x.Lifetime == ServiceLifetime.Scoped && x.ImplementationType?.Namespace?.StartsWith("DataStudio.Wolverine", StringComparison.Ordinal) == true).ToList())
        {
            Services.Remove(scoped);
            Services.Add(ServiceDescriptor.Singleton(scoped.ServiceType, scoped.ImplementationType!));
        }

        // What the runtime holds, the application's authorization and the visitor.
        Services.RemoveAll<IWolverineStoreParts>();
        Services.AddSingleton<IWolverineStoreParts>(parts);
        Services.RemoveAll<IAuthorizationService>();
        Services.AddSingleton<IAuthorizationService>(Authorization);
        Services.AddSingleton<AuthenticationStateProvider>(AuthenticationState);

        // The circuit's clock and zone: UTC, so that a time on a page reads the same wherever the suite runs.
        Services.AddSingleton(static provider =>
        {
            StudioPreferences preferences = ActivatorUtilities.CreateInstance<StudioPreferences>(provider);
            preferences.SelectedTimeZoneId = TimeZoneInfo.Utc.Id;
            return preferences;
        });

        // The one provider that keeps what is logged: the registrations above add the logging's own, and a provider added by each would write every event twice.
        Services.RemoveAll<ILoggerProvider>();
        Services.AddSingleton<ILoggerProvider>(Log);

        // The circuit's own state.
        Services.AddSingleton<ComponentStatePersistenceManager>();
        Services.AddSingleton(static provider => provider.GetRequiredService<ComponentStatePersistenceManager>().State);

        replaceServices?.Invoke(Services);
    }

    /// <summary>Moves the circuit's address.</summary>
    /// <param name="relativeUri">An address relative to the base, or an absolute one.</param>
    public WolverineShellContext Navigate(string relativeUri)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(relativeUri);
        return this;
    }

    /// <summary>The circuit's address.</summary>
    public string CurrentUri => Services.GetRequiredService<NavigationManager>().Uri;

    /// <summary>The module's scope, settled: the circuit has asked for its stores once.</summary>
    public async Task<WolverineShellContext> ReadyAsync()
    {
        await Services.GetRequiredService<WolverineState>().EnsureInitializedAsync();
        return this;
    }
}
