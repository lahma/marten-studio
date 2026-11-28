namespace DataStudio.Kafka.Core.Clusters;

/// <summary>What the settings page may show of one configuration key (D33's idea, for a driver's keys).</summary>
internal enum KafkaSettingExposure
{
    /// <summary>The value as the host set it (a URL's user info masked).</summary>
    Shown,

    /// <summary>Only whether it is set.</summary>
    Secret,

    /// <summary>A path, shown as given; the file is never opened.</summary>
    Path,

    /// <summary>A key the catalogue does not know: its value is not shown.</summary>
    Withheld,

    /// <summary>A key the engine's clients never use.</summary>
    Removed,
}

/// <summary>Which of the engine's clients a setting of the host's reaches.</summary>
internal enum KafkaSettingRole
{
    /// <summary>The scan consumer and the admin client (the configuration was one <c>ClientConfig</c>, or both configurations hold the same value).</summary>
    Both,

    /// <summary>Only the scan consumer: a consumer-only key, or a value that differs from the admin configuration's.</summary>
    ScansOnly,

    /// <summary>Only the admin client, which reads metadata: a value that differs from the consumer configuration's, or a key only it holds.</summary>
    MetadataOnly,
}

/// <summary>One of the host's settings as the page shows it. <see cref="Shown" /> is never the raw value of a secret.</summary>
/// <param name="Key">The configuration key.</param>
/// <param name="Exposure">How the key is classified.</param>
/// <param name="Shown">What the page may display.</param>
/// <param name="Role">Which client uses it.</param>
internal sealed record KafkaSettingRow(string Key, KafkaSettingExposure Exposure, string Shown, KafkaSettingRole Role);

/// <summary>A value the engine's clients set over the host's, or a key they drop (D37).</summary>
/// <param name="Key">The configuration key.</param>
/// <param name="EngineValue">What the engine's clients use; <c>removed</c> for a key they drop.</param>
/// <param name="Why">The reason, in D37's words.</param>
internal sealed record KafkaSettingOverride(string Key, string EngineValue, string Why);

/// <summary>A cluster's settings for the page.</summary>
/// <param name="Host">What the host set, ordinal by key.</param>
/// <param name="Overrides">What the engine's clients set over it, by key.</param>
/// <param name="TokenRefreshDeclared">Whether an OAuth token refresh was declared; the delegate itself never leaves the definition.</param>
internal sealed record KafkaClusterSettingsView(
    IReadOnlyList<KafkaSettingRow> Host,
    IReadOnlyList<KafkaSettingOverride> Overrides,
    bool TokenRefreshDeclared);
