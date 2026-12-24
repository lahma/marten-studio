using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;

namespace DataStudio.Marten.Services;

/// <summary>
/// The Marten module's <see cref="IStudioLinks" />: the store kit's links into Documents, Streams, the feed and Projections (<see cref="StoreLinks" />), and into the
/// module's own Schema page.
/// </summary>
internal sealed class MartenLinks : StoreLinks
{
    /// <inheritdoc />
    public override string? ToSchema(StudioScope? scope, string tab = "tables") =>
        EventLinks.To(MartenRoutes.Page("schema"), scope, [new KeyValuePair<string, string?>(DatabaseLinks.TabParameter, tab)]);
}
