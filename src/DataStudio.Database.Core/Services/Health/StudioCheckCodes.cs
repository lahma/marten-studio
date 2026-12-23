using System.Reflection;

using DataStudio.Database.Services.Settings;

namespace DataStudio.Database.Services.Health;

/// <summary>
/// The check codes a studio has, read from the same assemblies its registry discovers them in - without building the
/// registry, which runs at first use and needs a runtime: what options validation checks <c>AcceptedChecks</c> against.
/// </summary>
internal static class StudioCheckCodes
{
    /// <summary>
    /// Every code of <paramref name="descriptor" />'s checks, compared ignoring case. A studio's own registry only: one module's
    /// never holds another module's codes.
    /// </summary>
    /// <param name="descriptor">The studio.</param>
    public static IReadOnlySet<string> Of(DiagnosticsDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        return HealthRegistry.DiscoverAll(descriptor.HealthCheckAssemblies)
            .Select(static x => x.Type.GetCustomAttribute<HealthCheckAttributeBase>()?.Code)
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
