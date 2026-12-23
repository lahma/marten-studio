namespace DataStudio.Database.Services.Settings;

/// <summary>What the shared health sweep reads from a module's settings, on top of what every database module's core reads.</summary>
/// <remarks><b>Live, never a copy,</b> as <see cref="IDatabaseCoreSettings" />'s members are: an implementation reads its options object on every access.</remarks>
internal interface IHealthSettings : IDatabaseCoreSettings
{
    /// <summary>The health sweep interval, never shorter than <c>RefreshInterval</c>.</summary>
    TimeSpan EffectiveHealthInterval { get; }

    /// <summary>
    /// The checks the host accepted, by code with its reason (<c>AcceptedChecks</c>), keys compared ignoring case. Host
    /// configuration, validated at startup. Empty by default, so a settings object built without one accepts nothing.
    /// </summary>
    IReadOnlyDictionary<string, string> AcceptedChecks => EmptyAcceptedChecks.Instance;
}

/// <summary>The accepted checks of a settings object that has none.</summary>
internal static class EmptyAcceptedChecks
{
    /// <summary>No check accepted, keys compared ignoring case.</summary>
    public static IReadOnlyDictionary<string, string> Instance { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}
