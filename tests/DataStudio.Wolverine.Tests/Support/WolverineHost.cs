using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using DataStudio.Marten.Tests.Support;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>
/// A container as a host with the Wolverine module builds it: the shell, the module, a visitor who is signed in, and what a web host brings that ASP.NET Core's own services take
/// (its configuration, its environment, its lifetime), so that the container is built with every service validated, as a Development host's is. The host is never started and runs no Wolverine.
/// </summary>
internal static class WolverineHost
{
    /// <summary>Builds the container. Nothing is resolved from it: a test resolves what it asks about.</summary>
    /// <param name="configure">The module's options.</param>
    /// <param name="register">The host's own registrations, before the studio's.</param>
    /// <param name="calls">How many times to call <c>AddWolverine</c>.</param>
    /// <param name="registerAfter">The host's own registrations after the studio's, as a host that adds its own <c>TryAddSingleton</c> after <c>AddWolverine()</c> writes them.</param>
    public static ServiceProvider Build(Action<WolverineModuleOptions>? configure = null, Action<IServiceCollection>? register = null, int calls = 1, Action<IServiceCollection>? registerAfter = null)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddAuthorization();

        // Its configuration holds file watchers, so it is handed to the container as a factory: the container owns the one it creates, and disposes it with the provider.
        WebApplicationBuilder web = WebApplication.CreateBuilder();

        try
        {
            services.AddSingleton<IConfiguration>(_ => web.Configuration);
            services.AddSingleton<IWebHostEnvironment>(web.Environment);
            services.AddSingleton<IHostEnvironment>(web.Environment);
            services.AddSingleton<IHostApplicationLifetime, NoLifetime>();
            services.AddScoped<AuthenticationStateProvider>(static _ => new TestAuthenticationStateProvider());
            register?.Invoke(services);

            DataStudioBuilder builder = services.AddDataStudio();

            for (int call = 0; call < calls; call++)
            {
                builder.AddWolverine(configure);
            }

            registerAfter?.Invoke(services);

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
