using DataStudio.Services.Settings;

namespace DataStudio.Database.Services.Settings;

/// <summary>
/// Everything the database kit reads from a host's options, behind one interface - so that no shared service, component or page
/// names a module's public options type.
/// </summary>
/// <remarks>
/// <para>
/// <b>Live, never a copy.</b> An implementation reads its options object on every access. <c>MapDataStudio(pattern)</c>
/// writes <c>Path</c> onto the resolved options instance after the container is built (the pattern wins over the
/// option), and every component that builds a link or matches a route has to see that write; a snapshot taken when the
/// first circuit opened would serve pages that navigate somewhere else.
/// </para>
/// <para>
/// <b>Names, not values, are what a sentence needs.</b> A disabled control says which option a host would set, spelled
/// the way the host's own registration spells it (D4). <c>OptionName</c> composes that spelling from
/// <c>OptionsTypeName</c>, so the shared code that writes the sentence never names a module's type itself.
/// </para>
/// <para>
/// <b>What it must not do.</b> It never connects, never resolves a source and never throws for a value the host set:
/// options validation has already refused an invalid configuration at startup, and this is read on render paths. It
/// is a singleton - nothing on it is about a visitor.
/// </para>
/// </remarks>
internal interface IDatabaseSettings : IShellSettings, IDatabaseCoreSettings
{
    /// <summary>The public capabilities type's name, whose <c>All()</c> a remedy names.</summary>
    string CapabilitiesTypeName { get; }

    /// <summary>
    /// The policy asked, with the scope as the resource, before anything of a source, database or tenant is listed,
    /// framed or read - a module's <c>StoreAuthorizationPolicy</c> or <c>SourceAuthorizationPolicy</c>. <see langword="null" /> asks nothing.
    /// </summary>
    string? ScopePolicy { get; }

    /// <summary>
    /// The policy asked, with the capability named on the resource, for every mutating call and every read authorized
    /// like a write. <see langword="null" /> falls back to <see cref="ScopePolicy" />.
    /// </summary>
    string? WritePolicy { get; }

    /// <summary>
    /// The capabilities this studio offers at all, in the order the capability chip lists them. A capability not in it is
    /// a switch this studio does not have, and <see cref="IsConfigured" /> is never asked about it by shared code.
    /// </summary>
    IReadOnlyList<StudioCapability> Capabilities { get; }

    /// <summary>
    /// Whether the host switched <paramref name="capability" /> on - the individual flag, without <see cref="IShellSettings.ReadOnly" />.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="capability" /> has no flag in this studio's options. Thrown rather than answered <see langword="false" />:
    /// a <c>_ =&gt; false</c> arm is how a capability added to the enum and forgotten becomes a switch a host sets to
    /// <see langword="true" /> while the studio silently goes on refusing.
    /// </exception>
    bool IsConfigured(StudioCapability capability);

    /// <summary>The page size a grid opens with.</summary>
    int DefaultPageSize { get; }

    /// <summary>The largest page size a visitor may ask for.</summary>
    int MaxPageSize { get; }

    /// <summary>The SQL console's row cap.</summary>
    int MaxSqlConsoleRows { get; }

    /// <summary>The largest value rendered inline before it is offered on demand (every module spells the option <c>MaxInlineValueBytes</c>).</summary>
    int MaxInlineValueBytes { get; }

    /// <summary>Above this many rows an exact count is refused: the page shows the estimate, or that there are more.</summary>
    long ExactCountThreshold { get; }
}

/// <summary>The sentences built from <see cref="IDatabaseSettings" /> that more than one place writes.</summary>
internal static class StudioSettingsText
{
    /// <summary>The option a host sets to enable <paramref name="capability" />: <c>MartenOptions.Capabilities.RunSql</c>.</summary>
    public static string CapabilityOption(this IDatabaseSettings settings, StudioCapability capability)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.OptionName("Capabilities." + capability);
    }

    /// <summary>The master switch's option: <c>MartenOptions.ReadOnly</c>.</summary>
    public static string ReadOnlyOption(this IDatabaseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.ReadOnlyOptionName;
    }

    /// <summary>The one-line opt-in that turns every capability on: <c>MartenCapabilities.All()</c>.</summary>
    public static string AllCapabilities(this IDatabaseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.CapabilitiesTypeName + ".All()";
    }
}
