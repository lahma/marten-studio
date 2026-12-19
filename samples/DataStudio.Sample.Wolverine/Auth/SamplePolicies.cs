using DataStudio.Marten;
using DataStudio.Wolverine;

using Microsoft.AspNetCore.Authorization;

namespace DataStudio.Sample.Wolverine.Auth;

/// <summary>
/// The policies the demo hands the studio it hosts: who may open it, and, for each module, which store and tenant a visitor may read and who may change anything.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Studio" /> decides who gets in at all; it is what the mapping requires. <see cref="WolverineStores" /> is asked about a <see cref="WolverineStoreResource" /> on every read of the Wolverine module and
/// <see cref="WolverineWrite" /> about each replay and discard. <see cref="MartenStores" /> is the Marten module's store policy: the Marten half is read-only for everybody here (its capabilities are not set), and
/// the policy only keeps a one-tenant visitor to their tenant.
/// </para>
/// <para>
/// <b>The tenant rule.</b> A whole-store read asks with no tenant and a tenant-only user is refused it; a read filtered to a tenant, and one opened message, asks with the tenant, which that user is allowed for their own.
/// </para>
/// </remarks>
internal static class SamplePolicies
{
    /// <summary>Claim type the demo's users carry their permissions in.</summary>
    public const string ScopeClaim = "scope";

    /// <summary>Who may open the studio at all.</summary>
    public const string Studio = "DataStudio";

    /// <summary>Which message store and tenant a visitor may read in the Wolverine module.</summary>
    public const string WolverineStores = "WolverineStores";

    /// <summary>Who may replay and discard dead letters.</summary>
    public const string WolverineWrite = "WolverineWrite";

    /// <summary>Which store and tenant a visitor may read in the Marten module.</summary>
    public const string MartenStores = "MartenStores";

    /// <summary>Registers every policy the sample uses.</summary>
    /// <param name="options">The application's authorization options.</param>
    public static void Configure(AuthorizationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.AddPolicy(Studio, policy => policy.RequireAuthenticatedUser().RequireClaim(ScopeClaim, DevUsers.ReadScope));

        options.AddPolicy(WolverineStores, policy => policy.RequireAuthenticatedUser().AddRequirements(new TenantRequirement()));
        options.AddPolicy(MartenStores, policy => policy.RequireAuthenticatedUser().AddRequirements(new TenantRequirement()));
        options.AddPolicy(WolverineWrite, policy => policy.RequireAuthenticatedUser().RequireClaim(ScopeClaim, DevUsers.OperateScope));
    }

    /// <summary>Registers the handler of <see cref="TenantRequirement" />.</summary>
    /// <param name="services">The application's services.</param>
    public static void AddHandlers(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IAuthorizationHandler, WolverineStoresHandler>();
        services.AddSingleton<IAuthorizationHandler, MartenStoresHandler>();
    }

    /// <summary>Whether a user may read <paramref name="tenant" /> (a whole-store read, for <see langword="null" />): the all-tenants scope reads everything, the one-tenant scope its own tenant and nothing whole.</summary>
    /// <param name="user">The user.</param>
    /// <param name="tenant">The tenant asked about, or <see langword="null" /> for none.</param>
    internal static bool MayRead(System.Security.Claims.ClaimsPrincipal user, string? tenant) =>
        user.HasClaim(ScopeClaim, DevUsers.AllTenantsScope)
        || (tenant is not null && user.HasClaim(ScopeClaim, DevUsers.OneTenantScope) && user.HasClaim(DevUsers.TenantClaim, tenant));
}

/// <summary>The requirement behind <see cref="SamplePolicies.WolverineStores" /> and <see cref="SamplePolicies.MartenStores" />.</summary>
internal sealed class TenantRequirement : IAuthorizationRequirement;

/// <summary>Decides <see cref="TenantRequirement" /> for a <see cref="WolverineStoreResource" />.</summary>
internal sealed class WolverineStoresHandler : AuthorizationHandler<TenantRequirement, WolverineStoreResource>
{
    /// <inheritdoc />
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, TenantRequirement requirement, WolverineStoreResource resource)
    {
        if (SamplePolicies.MayRead(context.User, resource.TenantId))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

/// <summary>Decides <see cref="TenantRequirement" /> for a <see cref="MartenStoreResource" />.</summary>
internal sealed class MartenStoresHandler : AuthorizationHandler<TenantRequirement, MartenStoreResource>
{
    /// <inheritdoc />
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, TenantRequirement requirement, MartenStoreResource resource)
    {
        if (SamplePolicies.MayRead(context.User, resource.TenantId))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
