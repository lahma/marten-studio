using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>
/// The Firebird module's <see cref="IStudioLinks" />: it has no documents, event store, projections or schema screen, so every link is <see langword="null" /> and the
/// shared screens draw what they would have linked as plain text.
/// </summary>
internal sealed class FirebirdLinks : IStudioLinks
{
    /// <summary>The one instance: it holds nothing.</summary>
    public static FirebirdLinks Instance { get; } = new();

    /// <inheritdoc />
    public string? ToDocuments(StudioScope? scope) => null;

    /// <inheritdoc />
    public string? ToCollection(StudioScope? scope, string alias) => null;

    /// <inheritdoc />
    public string? ToDocument(StudioScope? scope, string alias, string id) => null;

    /// <inheritdoc />
    public string? ToStreams(StudioScope? scope) => null;

    /// <inheritdoc />
    public string? ToFeed(StudioScope? scope) => null;

    /// <inheritdoc />
    public string? ToProjections(StudioScope? scope) => null;

    /// <inheritdoc />
    public string? ToSchema(StudioScope? scope, string tab = "tables") => null;
}
