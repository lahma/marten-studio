using Marten.Storage;

using DataStudio.Marten.Services;
using DataStudio.Database.Services;
using DataStudio.Postgres.Services.Database;
using DataStudio.Marten.Services.Documents;
using DataStudio.Database.Components.Shared;
using DataStudio.Database.Services.Database;

namespace DataStudio.Marten;

/// <summary>
/// The Marten module's spellings of the database browser's and Sessions' shared members, whose shared form no longer names a
/// Marten type - C# 14 static extension members, so that Marten-only code compiles unchanged.
/// </summary>
/// <remarks>
/// <para>
/// <b>A bridge, not an API</b>, on <see cref="Services.MartenServiceBridges" />' terms: Marten-only code may keep calling
/// these; a file bound for the shared assembly must not. Each member lists its callers, every one of them the Marten module's
/// own since PS-1e, which deleted the members nothing called any more (<c>SessionLockLabels.For</c>,
/// <c>DatabaseAccess.DeclareEveryStore</c>, <c>DatabasePoolSettings.IsPoolOf</c>, <c>DatabaseLinks.ToRelationships</c>)
/// and moved their last test callers onto the members they forwarded to.
/// </para>
/// <para>
/// <b>Declared in the root namespace</b> so that every caller sees it without a <c>using</c> of its own.
/// </para>
/// </remarks>
internal static class MartenDatabaseBridges
{
    extension(DatabasePoolSettings)
    {
        /// <summary>
        /// The pool settings of a Marten database (<see cref="DatabasePoolSettings.Of(DataStudio.Database.Services.Sources.IStudioDatabase)" />).
        /// Callers: <c>ConnectionBudgetCheck</c> and <c>DaemonPoolCheck</c>.
        /// </summary>
        /// <param name="database">The Marten database.</param>
        public static DatabasePoolSettings? Of(IMartenDatabase database) =>
            DatabasePoolSettings.Of(MartenSourceDatabase.Of(database));
    }

    extension(DatabaseLinks)
    {
        /// <summary>
        /// One relation's detail page, with the Marten module's descriptor. Callers: <c>Schema.razor</c> and
        /// <c>ReferencedBy.razor</c>.
        /// </summary>
        /// <param name="scope">The scope to carry.</param>
        /// <param name="schema">The relation's schema.</param>
        /// <param name="name">The relation's name.</param>
        /// <param name="tab">The tab to open, or <see langword="null" />.</param>
        /// <param name="extra">Further parameters to carry.</param>
        public static string ToObject(
            StudioScope? scope,
            string schema,
            string name,
            DatabaseObjectTab? tab = null,
            IReadOnlyList<KeyValuePair<string, string?>>? extra = null) =>
            DatabaseLinks.ToObject(MartenDescriptor.Instance, scope, schema, name, tab, extra);

        /// <summary>
        /// A relation's Rows tab, with the Marten module's descriptor. Caller: <c>ReferencedBy.razor</c>.
        /// </summary>
        /// <param name="scope">The scope to carry.</param>
        /// <param name="schema">The relation's schema.</param>
        /// <param name="name">The relation's name.</param>
        /// <param name="filter">A row filter, or <see langword="null" />.</param>
        public static string ToRows(StudioScope? scope, string schema, string name, string? filter = null) =>
            DatabaseLinks.ToRows(MartenDescriptor.Instance, scope, schema, name, filter);
    }

    extension(SafeReturnLink)
    {
        /// <summary>
        /// A document page's return link, into the documents area. Caller: <c>DocumentDetail.razor</c>.
        /// </summary>
        /// <param name="from">The <c>?from=</c> value.</param>
        /// <param name="settings">The module's settings, whose shell's mount path a return link may carry.</param>
        public static string? Sanitize(string? from, DataStudio.Postgres.Services.Settings.IStudioSettings settings) =>
            SafeReturnLink.Sanitize(from, settings, DocumentLinks.Root);
    }
}
