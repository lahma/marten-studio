namespace DataStudio.Database.Services.Settings;

/// <summary>The sentences built from <see cref="IDatabaseCoreSettings" /> that more than one place writes.</summary>
internal static class DatabaseCoreSettingsText
{
    /// <summary>
    /// The source picker's label: what <paramref name="settings" /> says for this configuration, or the descriptor's.
    /// </summary>
    public static string SourceLabelOf(this IDatabaseCoreSettings settings, DiagnosticsDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(descriptor);
        return settings.SourceLabel ?? descriptor.SourceLabel;
    }
}
