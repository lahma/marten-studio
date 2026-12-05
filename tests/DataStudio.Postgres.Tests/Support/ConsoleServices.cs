using DataStudio.Database.Services;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Query;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Tests.Components;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataStudio.Postgres.Tests.Support;

/// <summary>The Postgres module's real console service - the kit's gate over the Postgres engine - built over a component context's services, with no database.</summary>
internal static class ConsoleServices
{
    /// <summary>The adapter and the kit's service under it, as the container wires them.</summary>
    public static SqlConsoleService Create(PostgresComponentContext context)
    {
        StudioCapabilityGuard capabilities = context.Services.GetRequiredService<StudioCapabilityGuard>();
        StudioActionLog audit = context.Services.GetRequiredService<StudioActionLog>();
        IStudioSettings settings = context.Services.GetRequiredService<IStudioSettings>();

        DatabaseConsoleService console = new(
            ActivatorUtilities.CreateInstance<StudioSourceResolver>(context.Services),
            capabilities,
            audit,
            settings,
            context.Services.GetRequiredService<IDatabaseConsoleEngine>(),
            NullLogger<DatabaseConsoleService>.Instance,
            context.Services.GetRequiredService<AuthenticationStateProvider>());

        return new SqlConsoleService(console, capabilities, audit, settings, NullLogger<SqlConsoleService>.Instance);
    }
}
