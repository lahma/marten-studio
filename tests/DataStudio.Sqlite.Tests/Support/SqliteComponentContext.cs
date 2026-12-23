using Bunit;
using Bunit.TestDoubles;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Marten.Tests.Support;
using DataStudio.Services;

namespace DataStudio.Sqlite.Tests.Support;

/// <summary>
/// A bUnit context wired as a host wires a circuit: the shell and the SQLite module as <c>AddDataStudio().AddSqlite()</c> register them - the real services, over real files the test makes -
/// and a visitor who is signed in. Nothing is faked but the visitor, so a page is rendered over what a host's circuit would hold.
/// </summary>
internal sealed class SqliteComponentContext : BunitContext
{
    public SqliteComponentContext(Action<SqliteOptions> configure, Action<IServiceCollection>? register = null)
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
        Services.AddDataStudio().AddSqlite(configure);

        // The shell registers the circuit's own navigation manager, which no one initialized here: bUnit's is the one a test can read.
        Services.AddSingleton<NavigationManager>(new BunitNavigationManager(this));

        // The same for the JavaScript runtime: the shell registers the circuit's own, which refuses every call outside a circuit, and a component that asks for the browser's storage
        // (the console's saved queries) would be refused for ever. bUnit's is the one a test can read and answer.
        Services.AddSingleton<Microsoft.JSInterop.IJSRuntime>(JSInterop.JSRuntime);
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "DataStudio.Sqlite.Tests";

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public string EnvironmentName { get; set; } = "Development";

        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

        public string WebRootPath { get; set; } = AppContext.BaseDirectory;
    }

    /// <summary>The circuit's scope selector, settled on the first source.</summary>
    public StudioState State => Services.GetRequiredService<StudioState>();

    /// <summary>The Activity ring: what a mutating or write-like read would have been written to.</summary>
    public StudioActivity Activity => Services.GetRequiredService<StudioActivity>();

    /// <summary>The address the circuit is at, so that a page reads its query string as it would in the browser.</summary>
    public string CurrentUri => Services.GetRequiredService<NavigationManager>().Uri;

    /// <summary>Moves the circuit to <paramref name="relativeUri" />, below the base address.</summary>
    /// <param name="relativeUri">The address, as the browser's bar spells it.</param>
    public SqliteComponentContext Navigate(string relativeUri)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(relativeUri);
        return this;
    }

    /// <summary>The scope selector initialized over the real source provider.</summary>
    public async Task<SqliteComponentContext> ReadyAsync()
    {
        await State.EnsureInitializedAsync();
        return this;
    }
}
