using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using DataStudio.Marten.Tests.Support;

namespace DataStudio.Sqlite.Tests.Support;

/// <summary>
/// A container as a host with the SQLite module builds it: the shell, the module, a visitor who is signed in, and the host's own authorization policies - and what a web host brings that
/// ASP.NET Core's own services take (its configuration, its environment, its lifetime), so that the container is built with every service validated, as a Development host's is
/// (REVIEW-2A, finding 1).
/// </summary>
internal static class SqliteHost
{
    /// <summary>The visitor of every scoped service this host resolves.</summary>
    public static TestAuthenticationStateProvider Visitor { get; } = new();

    /// <summary>Builds the container. Nothing is resolved from it: a test resolves what it asks about.</summary>
    /// <param name="configure">The module's options.</param>
    /// <param name="register">The host's own registrations, before the studio's.</param>
    /// <param name="shell">The shell's options.</param>
    public static ServiceProvider Build(Action<SqliteOptions>? configure = null, Action<IServiceCollection>? register = null, Action<DataStudioOptions>? shell = null)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddAuthorization();

        // What WebApplication.CreateBuilder() registers and the framework's Blazor and connection services ask for. Its configuration holds file watchers (appsettings.json is reloaded on
        // change), so it is handed to the container as a factory: the container owns the one it creates, and disposes it with the provider.
        WebApplicationBuilder web = WebApplication.CreateBuilder();

        try
        {
            services.AddSingleton<IConfiguration>(_ => web.Configuration);
            services.AddSingleton<IWebHostEnvironment>(web.Environment);
            services.AddSingleton<IHostEnvironment>(web.Environment);
            services.AddSingleton<IHostApplicationLifetime, NoLifetime>();
            services.AddScoped<AuthenticationStateProvider>(static _ => new TestAuthenticationStateProvider());
            register?.Invoke(services);
            services.AddDataStudio(shell).AddSqlite(configure);

            ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

            // Created now, so that the provider owns it from here on, whatever the test resolves.
            _ = provider.GetRequiredService<IConfiguration>();

            return provider;
        }
        catch
        {
            ((IDisposable) web.Configuration).Dispose();
            throw;
        }
    }

    /// <summary>A host's lifetime that is never started or stopped.</summary>
    private sealed class NoLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }
}
