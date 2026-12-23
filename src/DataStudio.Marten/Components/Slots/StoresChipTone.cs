using DataStudio.Database.Services.Health;

namespace DataStudio.Marten.Components.Slots;

/// <summary>
/// The tone word of the chip family and the hook class that the Stores page's Health chip is drawn in, as the markup spells the class (<c>ms-chip-</c> and the word). A severity is
/// drawn in the tone the Health page's own colours give it: its fill is the tone's tint and its text the tone's token (critical is danger, warning is warning, the lower severities info).
/// </summary>
internal static class StoresChipTone
{
    /// <summary>The tone and the hook of the chip for a database's last sweep: the worst finding the visitor may see, and never green while any is withheld.</summary>
    /// <param name="glance">The last sweep's glance, or <see langword="null" /> when there is none.</param>
    /// <returns>The tone word (empty for a chip with no tone, which is the chip as it is) and the hook class the markup keeps for tests and scripts.</returns>
    public static (string Tone, string Hook) Of(HealthGlance? glance)
    {
        if (glance is null)
        {
            return (string.Empty, "ms-stores-chip-muted");
        }

        if (glance.Critical > 0)
        {
            return ("danger", "ms-stores-chip-critical");
        }

        // A check that could not run is never an all-clear: the sweep is incomplete, and green would say it is not.
        if (glance.Warning > 0 || glance.FailedChecks > 0)
        {
            return ("warning", "ms-stores-chip-warning");
        }

        if (glance.Withheld > 0)
        {
            return ("info", "ms-stores-chip-info");
        }

        return ("success", "ms-stores-chip-ok");
    }
}
