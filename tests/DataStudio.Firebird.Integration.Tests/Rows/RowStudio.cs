using System.Data.Common;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Sources;
using DataStudio.Marten.Tests.Support;

namespace DataStudio.Firebird.Integration.Tests.Rows;

/// <summary>A host with the module over one database, with the row service of a signed-in visitor who may browse.</summary>
internal sealed class RowStudio : IAsyncDisposable
{
    private readonly ServiceProvider provider;
    private readonly AsyncServiceScope scope;

    private RowStudio(ServiceProvider provider, AsyncServiceScope scope, StudioScope studio)
    {
        this.provider = provider;
        this.scope = scope;
        Scope = studio;
        Rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();
    }

    public StudioScope Scope { get; }

    public ITableRowService Rows { get; }

    /// <summary>The module's row source of this scope.</summary>
    public IDatabaseRowSource Source => scope.ServiceProvider.GetRequiredService<IDatabaseRowSource>();

    public static async Task<RowStudio> OpenAsync(string connectionString, Action<FirebirdOptions>? configure = null)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddAuthorization();

        WebApplicationBuilder web = WebApplication.CreateBuilder();
        services.AddSingleton<IConfiguration>(_ => web.Configuration);
        services.AddSingleton<IWebHostEnvironment>(web.Environment);
        services.AddSingleton<IHostEnvironment>(web.Environment);
        services.AddSingleton<IHostApplicationLifetime, NoLifetime>();
        services.AddScoped<AuthenticationStateProvider>(static _ => new TestAuthenticationStateProvider());
        services.AddSingleton<DbDataSource>(_ => FirebirdClientFactory.Instance.CreateDataSource(connectionString));

        services.AddDataStudio().AddFirebird(options =>
        {
            options.Capabilities = FirebirdCapabilities.All();
            configure?.Invoke(options);
        });

        ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        AsyncServiceScope scope = provider.CreateAsyncScope();

        IStudioSourceProvider sources = scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
        StudioSourceRegistration registration = sources.Registrations().Single();
        sources.TryResolve(registration, out IStudioSource? source).IsAvailable.Should().BeTrue();
        IStudioDatabase database = (await source!.DatabasesAsync(CancellationToken.None)).Single();

        return new RowStudio(provider, scope, new StudioScope(registration.Key, database.Identity, null));
    }

    public async ValueTask DisposeAsync()
    {
        await scope.DisposeAsync();
        await provider.DisposeAsync();
    }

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
