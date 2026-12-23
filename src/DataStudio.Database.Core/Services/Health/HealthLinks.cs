using System.Text;

namespace DataStudio.Database.Services.Health;

/// <summary>How to link to a page about health - and to one finding on it, or from a finding to a screen.</summary>
/// <remarks>Where a module's Health page is served is the module's: it adds that address and its own short forms as extension members.</remarks>
internal static class HealthLinks
{
    /// <summary>A link to one finding's card on a module's Health page.</summary>
    /// <param name="sourceParameter">The studio's source parameter.</param>
    /// <param name="route">The Health page's address below the mount.</param>
    /// <param name="scope">The scope to carry, or <see langword="null" />.</param>
    /// <param name="finding">The finding.</param>
    public static string ToFinding(string sourceParameter, string route, StudioScope? scope, HealthReportFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return To(sourceParameter, route, scope) + "#" + finding.Anchor;
    }

    /// <summary>
    /// A link to <paramref name="route" />, an address below the mount and so relative to the studio-rooted <c>&lt;base href&gt;</c>, with the page's own
    /// <paramref name="parameters" /> first and then the scope (D9) - the same shape every studio link has, so a finding's
    /// link to a screen (<see cref="HealthLink" />) and the screen's own links read alike.
    /// </summary>
    /// <param name="sourceParameter">The studio's source parameter.</param>
    /// <param name="route">The page's address below the mount.</param>
    /// <param name="scope">The scope to carry, or <see langword="null" />.</param>
    /// <param name="parameters">The page's own parameters; an entry whose value is blank is left out.</param>
    public static string To(
        string sourceParameter,
        string route,
        StudioScope? scope,
        params IReadOnlyList<KeyValuePair<string, string?>> parameters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceParameter);

        StringBuilder builder = new(route);
        AppendQuery(builder, sourceParameter, scope, parameters);
        return builder.ToString();
    }

    /// <summary>
    /// The same link as <see cref="To" />, as a diagnostics API hands it to a host: relative to the studio's
    /// mount path with no leading slash, and so starting with the module's segment, whichever studio is mounted.
    /// </summary>
    /// <param name="sourceParameter">The studio's source parameter.</param>
    /// <param name="route">The page's address below the mount, with no leading slash.</param>
    /// <param name="scope">The scope to carry, or <see langword="null" />.</param>
    /// <param name="parameters">The page's own parameters; an entry whose value is blank is left out.</param>
    public static string Relative(
        string sourceParameter,
        string route,
        StudioScope? scope,
        params IReadOnlyList<KeyValuePair<string, string?>> parameters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceParameter);
        ArgumentNullException.ThrowIfNull(route);

        StringBuilder builder = new(route);
        AppendQuery(builder, sourceParameter, scope, parameters);
        return builder.ToString();
    }

    private static void AppendQuery(
        StringBuilder builder,
        string sourceParameter,
        StudioScope? scope,
        IReadOnlyList<KeyValuePair<string, string?>> parameters)
    {
        bool first = true;

        foreach (KeyValuePair<string, string?> parameter in parameters)
        {
            Append(builder, ref first, parameter.Key, parameter.Value);
        }

        if (scope is not null)
        {
            Append(builder, ref first, sourceParameter, scope.StoreKey);
            Append(builder, ref first, DatabasePageRoutes.DatabaseIdParameter, scope.DatabaseId);
            Append(builder, ref first, DatabasePageRoutes.TenantIdParameter, scope.TenantId);
        }
    }

    private static void Append(StringBuilder builder, ref bool first, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        builder.Append(first ? '?' : '&')
            .Append(Uri.EscapeDataString(key))
            .Append('=')
            .Append(Uri.EscapeDataString(value));

        first = false;
    }
}
