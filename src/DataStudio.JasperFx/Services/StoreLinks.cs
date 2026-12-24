using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;

namespace DataStudio.StoreKit.Services;

/// <summary>
/// The <see cref="IStudioLinks" /> of a module that brings the store kit: what the database pages link into Documents, Streams, the feed and Projections, built by the
/// same link builders those pages' own links use.
/// </summary>
/// <remarks>
/// Every link is pure and relative to the studio-rooted <c>&lt;base href&gt;</c>, and the page it lands on resolves and authorizes its own scope again, so one instance
/// serves every circuit. The Schema page is not the kit's: each module has its own, or none, and says so by overriding <see cref="ToSchema" />.
/// </remarks>
internal class StoreLinks : IStudioLinks
{
    /// <inheritdoc />
    public string? ToDocuments(StudioScope? scope) => DocumentLinks.ToIndex(scope);

    /// <inheritdoc />
    public string? ToCollection(StudioScope? scope, string alias) => DocumentLinks.ToCollection(scope, alias);

    /// <inheritdoc />
    public string? ToDocument(StudioScope? scope, string alias, string id) => DocumentLinks.ToDocument(scope, alias, id);

    /// <inheritdoc />
    public string? ToStreams(StudioScope? scope) => EventLinks.To(EventLinks.StreamsRoute, scope);

    /// <inheritdoc />
    public string? ToFeed(StudioScope? scope) => EventLinks.To(EventLinks.FeedRoute, scope);

    /// <inheritdoc />
    public string? ToProjections(StudioScope? scope) => EventLinks.To(EventLinks.ProjectionsRoute, scope);

    /// <inheritdoc />
    /// <remarks>None: a module whose Schema page describes the store's own tables one by one says where it is.</remarks>
    public virtual string? ToSchema(StudioScope? scope, string tab = "tables") => null;
}
