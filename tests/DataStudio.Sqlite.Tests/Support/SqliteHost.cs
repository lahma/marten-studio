using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Marten.Tests.Support;

namespace DataStudio.Sqlite.Tests.Support;

/// <summary>A container as a host with the SQLite module builds it: the shell, the module, a visitor who is signed in, and the host's own authorization policies.</summary>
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
        services.AddScoped<AuthenticationStateProvider>(static _ => new TestAuthenticationStateProvider());
        register?.Invoke(services);
        services.AddDataStudio(shell).AddSqlite(configure);

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = false });
    }
}
