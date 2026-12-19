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

    /// <inheritdoc />
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(5);
}
