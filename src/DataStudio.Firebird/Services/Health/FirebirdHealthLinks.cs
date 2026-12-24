using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Health;

/// <summary>Where a finding that names a table, an index or a trigger leads in the database browser.</summary>
internal static class FirebirdHealthLinks
{
    /// <summary>A table's page: an index is shown under its Keys tab, and a trigger under its Triggers tab.</summary>
    /// <param name="table">The table's name.</param>
    /// <param name="tab">The tab to open, or <see langword="null" /> for the page's own.</param>
    public static HealthLink Table(string table, DatabaseObjectTab? tab = null) => new(
        "Open " + table,
        FirebirdRoutes.Page("database/object"),
        [
            new(DatabaseLinks.SchemaParameter, FirebirdSettings.Schema),
            new(DatabaseLinks.NameParameter, table),
            new(DatabaseLinks.TabParameter, tab is { } value ? DatabaseLinks.TabToken(value) : null),
        ]);

    /// <summary>A trigger of no table (a database trigger): the browser's list of triggers, filtered to it, since it has no page of its own.</summary>
    /// <param name="trigger">The trigger's name.</param>
    public static HealthLink Trigger(string trigger) => new(
        "Open " + trigger + " among the triggers",
        FirebirdRoutes.Page("database"),
        [
            new(DatabaseLinks.KindParameter, DatabaseLinks.KindToken(DatabaseObjectCategory.Triggers)),
            new(DatabaseLinks.FilterParameter, trigger),
        ]);
}
