using Bunit;
using Bunit.TestDoubles;

using Fisher;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Marten.Tests.Support;
using DataStudio.Services;

namespace DataStudio.Fisher.Tests.Support;

/// <summary>
/// A bUnit context wired as a host wires a circuit: the shell and the Fisher module as <c>AddDataStudio().AddFisher()</c> register them, over a real Fisher store the test makes, and a visitor
/// who is signed in. Nothing is faked but the visitor, so a page is rendered over what a host's circuit would hold.
/// </summary>
internal sealed class FisherComponentContext : BunitContext
{
    /// <param name="store">Configures the Fisher store the host registers.</param>
    /// <param name="configure">Configures the module's options.</param>
    /// <param name="register">The host's own registrations, before the module's.</param>
    /// <param name="daemon">
    /// Whether the application registers Fisher's own coordinator (<c>AddAsyncDaemon()</c>), which is not started: a test starts it
    /// (<see cref="RunningDaemon" />) or leaves it as a host that has not started yet.
    /// </param>
    public FisherComponentContext(Action<StoreOptions> store, Action<FisherOptions>? configure = null, Action<IServiceCollection>? register = null, bool daemon = false)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;

        // Razor components' own options read the configuration, which a host's builder has and a bare container has not.
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment());
        Services.AddLogging(static builder => builder.SetMinimumLevel(LogLevel.Warning));
        // bUnit brings an authorization service that only throws, which the studio reads as a refusal: without this a test's policy would never be asked.
        Services.RemoveAll<IAuthorizationService>();
        Services.AddAuthorization();
        Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        register?.Invoke(Services);
        FisherConfigurationExpression fisher = Services.AddFisher(store);
        if (daemon)
        {
            fisher.AddAsyncDaemon();
        }

        Services.AddDataStudio().AddFisher(configure);

        // The shell registers the circuit's own navigation manager and JavaScript runtime, which no one initialized here: bUnit's are the ones a test can read and answer.
        Services.AddSingleton<NavigationManager>(new BunitNavigationManager(this));
        Services.AddSingleton<Microsoft.JSInterop.IJSRuntime>(JSInterop.JSRuntime);
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "DataStudio.Fisher.Tests";

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public string EnvironmentName { get; set; } = "Development";

        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

        public string WebRootPath { get; set; } = AppContext.BaseDirectory;
    }

    /// <summary>The circuit's scope selector.</summary>
    public StudioState State => Services.GetRequiredService<StudioState>();

    /// <summary>The Activity ring.</summary>
    public StudioActivity Activity => Services.GetRequiredService<StudioActivity>();

    /// <summary>Moves the circuit to <paramref name="relativeUri" />, below the base address, so that a page reads its query string as it would in the browser.</summary>
    /// <param name="relativeUri">The address, as the browser's bar spells it.</param>
    public FisherComponentContext Navigate(string relativeUri)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(relativeUri);
        return this;
    }

    /// <summary>The scope selector initialized over the real source provider.</summary>
    public async Task<FisherComponentContext> ReadyAsync()
    {
        await State.EnsureInitializedAsync();
        return this;
    }
}
