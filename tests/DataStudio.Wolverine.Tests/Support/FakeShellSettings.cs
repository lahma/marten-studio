using DataStudio.Services.Settings;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>The shell's settings as a test sets them: only what the module reads is meaningful.</summary>
internal sealed class FakeShellSettings : IShellSettings
{
    /// <inheritdoc />
    public string ProductName => "Data Studio";

    /// <inheritdoc />
    public string Title => "Data Studio";

    /// <inheritdoc />
    public string TrimmedPath => "/studio";

    /// <inheritdoc />
    public string EscapedPath => "/studio";

    /// <inheritdoc />
    public bool HasCustomPath => false;

    /// <inheritdoc />
    public string? ApplicationPath => null;

    /// <inheritdoc />
    public string? AuthorizationPolicy => null;

    /// <inheritdoc />
    public bool ReadOnly { get; set; }

    /// <inheritdoc />
    public string ReadOnlyOptionName => "DataStudioOptions.ReadOnly";

    /// <summary>Whether reading the refresh interval throws, which a snapshot cache built over these settings does on every ask: a read that fails outside the runner.</summary>
    public bool ThrowOnRefreshInterval { get; set; }

    /// <inheritdoc />
    public TimeSpan RefreshInterval
    {
        get => ThrowOnRefreshInterval ? throw new InvalidOperationException("the settings are broken") : field;
        set;
    } = TimeSpan.FromSeconds(5);
}
