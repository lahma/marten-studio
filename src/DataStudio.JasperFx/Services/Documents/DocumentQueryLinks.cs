using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;

namespace DataStudio.StoreKit.Services.Documents;

/// <summary>Where "Open in Query" points and what its title says.</summary>
/// <param name="Href">The address, relative to the studio root.</param>
/// <param name="Title">The link's title, or <see langword="null" /> for none.</param>
internal sealed record DocumentQueryLink(string Href, string? Title);

/// <summary>
/// What "Open in Query" opens from the document pages. A Query page that has a way of asking with no capability (<see cref="IStoreSettings.QueryOpensWithoutRunSql" />)
/// takes the collection and the filter (<see cref="DocumentLinks.ToQuery" />). One that is the SQL console alone takes a statement in its editor, written by the module's
/// own <see cref="IDatabaseSqlText" /> and never run until the visitor presses Run; the list's filter is the documents' own grammar, not SQL, and does not travel.
/// </summary>
internal static class DocumentQueryLinks
{
    /// <summary>The title of the list's link where the filter travels with it.</summary>
    public const string FilterTitle = "Open this filter on the query screen";

    /// <summary>The link of a collection's list, or <see langword="null" /> when there is no statement to write.</summary>
    /// <param name="settings">The module's settings.</param>
    /// <param name="descriptor">The studio's descriptor: the console's address and the module's SQL text.</param>
    /// <param name="scope">The page's scope.</param>
    /// <param name="alias">The collection's alias.</param>
    /// <param name="search">The list's filter.</param>
    /// <param name="collection">The collection as the page's rail read it, or <see langword="null" />.</param>
    public static DocumentQueryLink? ForCollection(
        IStoreSettings settings,
        StudioDescriptor descriptor,
        StudioScope? scope,
        string alias,
        string? search,
        CollectionInfo? collection)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(descriptor);

        if (settings.QueryOpensWithoutRunSql)
        {
            return new(DocumentLinks.ToQuery(scope, alias, search), FilterTitle);
        }

        return collection is null
            ? null
            : Console(descriptor, scope, descriptor.SqlText.SelectStatement(collection.Schema, collection.Table), DatabaseLinks.SelectRelationTitle);
    }

    /// <summary>The link of one document's page, or <see langword="null" /> when there is no statement to write.</summary>
    /// <param name="settings">The module's settings.</param>
    /// <param name="descriptor">The studio's descriptor: the console's address and the module's SQL text.</param>
    /// <param name="scope">The page's scope.</param>
    /// <param name="alias">The collection's alias.</param>
    /// <param name="detail">The document.</param>
    public static DocumentQueryLink? ForDocument(
        IStoreSettings settings,
        StudioDescriptor descriptor,
        StudioScope? scope,
        string alias,
        DocumentDetail detail)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(detail);

        if (settings.QueryOpensWithoutRunSql)
        {
            return new(DocumentLinks.ToQuery(scope, alias, $"id = '{detail.Id}'"), null);
        }

        return detail.Row is { } row
            ? Console(descriptor, scope, descriptor.SqlText.RowStatement(row.Schema, row.Table, row.Key), DatabaseLinks.SelectRowTitle)
            : null;
    }

    private static DocumentQueryLink? Console(StudioDescriptor descriptor, StudioScope? scope, string? statement, string title) =>
        statement is null
            ? null
            : new(DatabaseLinks.ToQueryConsole(descriptor, scope, statement), title);
}
