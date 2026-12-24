using Bunit;
using Bunit.TestDoubles;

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

namespace DataStudio.Firebird.Tests.Support;

/// <summary>
/// A bUnit context wired as a host wires a circuit: the shell and the Firebird module as <c>AddDataStudio().AddFirebird()</c> register them, and a visitor who is signed
/// in. There is no server here, so a test registers its own reader of the database before the studio's.
/// </summary>
internal sealed class FirebirdComponentContext : BunitContext
{
    public FirebirdComponentContext(Action<FirebirdOptions> configure, Action<IServiceCollection> register)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;

        // Razor components' own options read the configuration, which a host's builder has and a bare container has not.
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment());
        Services.AddLogging(static builder => builder.SetMinimumLevel(LogLevel.Warning));

        // bUnit registers an authorization service that throws until a test sets one up, and the studio reads a policy that throws as a refusal.
        Services.RemoveAll<IAuthorizationService>();
        Services.AddAuthorization();
        Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        register(Services);
        Services.AddDataStudio().AddFirebird(configure);

        // The shell registers the circuit's own navigation manager and JavaScript runtime, which no one initialized here: bUnit's are the ones a test can use.
        Services.AddSingleton<NavigationManager>(new BunitNavigationManager(this));
        Services.AddSingleton<Microsoft.JSInterop.IJSRuntime>(JSInterop.JSRuntime);
    }

    /// <summary>Moves the circuit to <paramref name="relativeUri" />, below the base address, so that a page reads its query string as it would in the browser.</summary>
    /// <param name="relativeUri">The address, as the browser's bar spells it.</param>
    public void Navigate(string relativeUri) => Services.GetRequiredService<NavigationManager>().NavigateTo(relativeUri);

    /// <summary>The scope selector initialized over the real source provider.</summary>
    public async Task<FirebirdComponentContext> ReadyAsync()
    {
        await Services.GetRequiredService<StudioState>().EnsureInitializedAsync();
        return this;
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "DataStudio.Firebird.Tests";

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public string EnvironmentName { get; set; } = "Development";

        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

        public string WebRootPath { get; set; } = AppContext.BaseDirectory;
    }
}
