using System.Data.Common;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Sources;
using DataStudio.Marten.Tests.Support;
using DataStudio.Services;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>A host with the module and the SQL console on, over one database: what the Query page calls, scope, policy and audit included.</summary>
internal sealed class ConsoleHost : IAsyncDisposable
{
    private readonly WebApplication app;
    private readonly AsyncServiceScope services;

    private ConsoleHost(WebApplication app, AsyncServiceScope services, StudioScope scope)
    {
        this.app = app;
        this.services = services;
        Scope = scope;
    }

    public StudioScope Scope { get; }

    /// <summary>The host's services, of the one scope.</summary>
    public IServiceProvider Services => services.ServiceProvider;

    public IDatabaseConsoleEngine Engine => services.ServiceProvider.GetRequiredService<IDatabaseConsoleEngine>();

    /// <summary>The audit ring, the newest first.</summary>
    public IReadOnlyList<StudioActionLogEntry> Audit => services.ServiceProvider.GetRequiredService<StudioActionLogService>().GetLatest();

    /// <summary>A host with the module and one source, its console on.</summary>
    /// <param name="connectionString">The application's data source, or <see langword="null" /> for none, when <paramref name="configure" /> names the one source.</param>
    /// <param name="configure">What else the host asks of the module.</param>
    public static async Task<ConsoleHost> CreateAsync(string? connectionString, Action<FirebirdOptions>? configure = null)
    {
        WebApplicationBuilder web = WebApplication.CreateBuilder();
        web.Logging.ClearProviders();

        if (connectionString is not null)
        {
            web.Services.AddSingleton<DbDataSource>(FirebirdClientFactory.Instance.CreateDataSource(connectionString));
        }

        web.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        web.Services.AddDataStudio().AddFirebird(options =>
        {
            options.Capabilities.RunSql = true;
            configure?.Invoke(options);
        });

        WebApplication app = web.Build();
        AsyncServiceScope services = app.Services.CreateAsyncScope();

        IStudioSourceProvider sources = services.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
        StudioSourceRegistration registration = sources.Registrations().Single();
        sources.TryResolve(registration, out IStudioSource? source);
        IStudioDatabase database = (await source!.DatabasesAsync(CancellationToken.None)).Single();

        return new ConsoleHost(app, services, new StudioScope(registration.Key, database.Identity, null));
    }

    public Task<SqlConsoleResult> RunAsync(string statement, SqlExplain explain = SqlExplain.None, CancellationToken cancellationToken = default) =>
        services.ServiceProvider.GetRequiredService<IDatabaseConsoleService>()
            .RunSqlAsync(Scope, new SqlConsoleRequest(statement) { Explain = explain }, cancellationToken);

    /// <summary>Where the editor's caret goes for a result's error.</summary>
    public int Caret(SqlConsoleResult result, string statement) => Engine.ErrorOffset(result.Error!, Engine.Wrap(statement, SqlExplain.None));

    public async ValueTask DisposeAsync()
    {
        await services.DisposeAsync();
        await app.DisposeAsync();
    }
}
