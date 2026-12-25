using DataStudio.Database.Services.Settings;

namespace DataStudio.Database.Services.Health;

/// <summary>
/// One visitor's answers to the three gates, asked lazily and at most once each per report - or per run of a
/// finding's action (a module's action service).
/// </summary>
/// <remarks>
/// <para>
/// <c>scope</c> is the swept database as a whole, by the store's registered key and the database's identity and with
/// no tenant - never the visitor's spelling of either (D29) - so the gates' tenant-less questions and a finding's
/// tenant question name the database the report's audit records.
/// </para>
/// <para>
/// This is the one implementation of the gates: the report and an action ask the same questions in the same order,
/// so the Activity order (the capability, the store policy, the write policy with the capability named) cannot drift
/// between two copies.
/// </para>
/// </remarks>
internal sealed class HealthVisitorGate(
    IDatabaseSettings settings,
    StudioAuthorization authorization,
    StudioCapabilityGuard capabilities,
    StudioScope scope,
    string databaseGateReason)
{
    private readonly Dictionary<string, bool> tenants = new(StringComparer.Ordinal);
    private bool? database;
    private bool? activity;
    private string? activityRefusal;
    private StudioPolicyKind? activityPolicy;

    /// <summary>Whether this visitor passes <paramref name="gate" />.</summary>
    /// <param name="gate">The gate.</param>
    public async ValueTask<bool> PassesAsync(HealthGate gate) => gate switch
    {
        HealthGate.None => true,
        HealthGate.Database => await DatabaseAsync().ConfigureAwait(false),
        HealthGate.Activity => await ActivityAsync().ConfigureAwait(false),
        _ => false,
    };

    /// <summary>Whether the store policy shows this visitor <paramref name="tenantId" /> in the database.</summary>
    /// <param name="tenantId">The tenant.</param>
    public async ValueTask<bool> TenantAsync(string tenantId)
    {
        if (!tenants.TryGetValue(tenantId, out bool allowed))
        {
            allowed = await authorization.IsAuthorizedAsync(scope with { TenantId = tenantId }, capability: null).ConfigureAwait(false);
            tenants[tenantId] = allowed;
        }

        return allowed;
    }

    /// <summary>What it would take to pass <paramref name="gate" />, naming the setting or the policy.</summary>
    /// <param name="gate">The gate.</param>
    public string WhyNot(HealthGate gate) => gate switch
    {
        HealthGate.Database => databaseGateReason,
        HealthGate.Activity => activityRefusal ?? "needs " + capabilities.OptionFor(StudioCapability.ViewDatabaseActivity),
        _ => "withheld",
    };

    /// <summary>
    /// The policy that shut <paramref name="gate" />, for the audit; <see langword="null" /> when none did: it is open, it was not asked, or its capability is off.
    /// </summary>
    /// <param name="gate">The gate <see cref="PassesAsync" /> refused.</param>
    public StudioPolicyKind? RefusedBy(HealthGate gate) => gate switch
    {
        HealthGate.Database when database == false => StudioPolicyKind.Scope,
        HealthGate.Activity => activityPolicy,
        _ => null,
    };

    /// <summary>
    /// The capability that shut <paramref name="gate" /> because it is off, for the audit; <see langword="null" /> when none did: it is open, it was not asked, or a policy refused.
    /// </summary>
    /// <param name="gate">The gate <see cref="PassesAsync" /> refused.</param>
    public StudioCapability? CapabilityOff(HealthGate gate) =>
        gate == HealthGate.Activity && activity == false && activityPolicy is null ? StudioCapability.ViewDatabaseActivity : null;

    private async ValueTask<bool> DatabaseAsync()
    {
        database ??= await authorization.IsAuthorizedAsync(scope with { TenantId = null }, capability: null).ConfigureAwait(false);
        return database.Value;
    }

    /// <summary>
    /// <c>ViewDatabaseActivity</c>, in the database browser's order: the capability, then the store policy
    /// for the database as a whole, then the write policy with the capability named - all tenant-less.
    /// </summary>
    private async ValueTask<bool> ActivityAsync()
    {
        if (activity is { } known)
        {
            return known;
        }

        if (!capabilities.IsEnabled(StudioCapability.ViewDatabaseActivity))
        {
            activityRefusal = capabilities.ReadOnly
                ? "needs ViewDatabaseActivity, and " + settings.ReadOnlyOption() + " is true, which turns " + settings.Text.EveryCapabilityOff(settings.ReadOnlyOption()) + " off"
                : "needs " + capabilities.OptionFor(StudioCapability.ViewDatabaseActivity);
            activity = false;
            return false;
        }

        if (!await DatabaseAsync().ConfigureAwait(false))
        {
            activityRefusal = WhyNot(HealthGate.Database);
            activityPolicy = StudioPolicyKind.Scope;
            activity = false;
            return false;
        }

        activity = await authorization
            .IsAuthorizedAsync(scope with { TenantId = null }, StudioCapability.ViewDatabaseActivity)
            .ConfigureAwait(false);

        if (activity == false)
        {
            activityRefusal = HealthService.ActivityPolicyRefusal;
            activityPolicy = StudioPolicyKind.Write;
        }

        return activity.Value;
    }
}
