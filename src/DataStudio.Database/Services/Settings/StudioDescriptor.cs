using DataStudio.Database.Services.Database;
using DataStudio.Services.Settings;
using DataStudio.Services;

namespace DataStudio.Database.Services.Settings;

/// <summary>
/// What makes one database module this module: its name, its pages, its navigation, how it names a source, and how it builds the
/// resource an authorization handler is asked about.
/// </summary>
/// <remarks>
/// <para>
/// A singleton, registered by a module's <c>Add…()</c> and read by every shared service and component in place of
/// that module's own types. Nothing on it is about a visitor, and nothing on it does IO: it is data plus two pure
/// functions (<see cref="CreateResource" />, and each navigation entry's optional <see cref="StudioNavItem.IsShown" />).
/// </para>
/// <para>
/// <b>Text is here so that shared markup says the right noun.</b> A page refusal says "this Marten store" in the Marten module;
/// the same shared component says what <c>SourceNoun</c> says in any other module.
/// </para>
/// </remarks>
internal sealed class StudioDescriptor : DiagnosticsDescriptor
{
    /// <summary>
    /// Every assembly whose pages this studio serves, each with its compile-time root: the database module's own
    /// (<see cref="DatabaseStudioModule" />). The shell's route table and the endpoint re-rooting are built from every module's
    /// list (<see cref="StudioShellDescriptor.PageAssemblies" />); a relative route two of them claim is an error.
    /// </summary>
    public required IReadOnlyList<StudioPageAssembly> PageAssemblies { get; init; }

    /// <summary>
    /// The sidebar, section by section, built for the settings the studio is registered with: an entry whose condition needs more than the
    /// master switch (<see cref="StudioNavConditions.RunSqlEnabled" />) closes over them, so the navigation is built once per registration
    /// (by <see cref="DatabaseStudioModule" />) and never held in a static.
    /// </summary>
    public required Func<IDatabaseSettings, IReadOnlyList<StudioNavSection>> Navigation { get; init; }

    /// <summary>One sentence of what the module offers, drawn on the shell's front page under its name (<see cref="IStudioModule.Summary" />).</summary>
    public required string Summary { get; init; }

    /// <summary>
    /// The body the studio's shared <c>query</c> page (<c>QueryPage</c>) renders - the Marten module's three-mode page, or
    /// the shared SQL console panel alone. A component with no <c>@page</c> of its own, so two modules' bodies never claim the route twice.
    /// </summary>
    public required Type QueryComponent { get; init; }

    /// <summary>
    /// The segment, below the mount, the kit's pages are served at - <c>postgres</c> for the Postgres module and the Marten module, whose
    /// addresses are unchanged. Every link the kit builds to one of its own pages starts with it (<see cref="DatabaseLinks" />).
    /// </summary>
    public required string PagesSegment { get; init; }

    /// <summary>
    /// The body the kit's front page (<c>StudioHome</c>) renders for this module: a component with no <c>@page</c> of its own, so two modules'
    /// bodies never claim the route twice.
    /// </summary>
    public required Type HomeComponent { get; init; }

    /// <summary>
    /// The keyboard shortcuts the module's own components answer to, listed on the shortcut sheet after <see cref="StudioShortcuts.Shared" />
    /// and before <see cref="ExtraShortcuts" />.
    /// </summary>
    public required IReadOnlyList<StudioShortcutGroup> Shortcuts { get; init; }

    /// <summary>
    /// The address of the module's Sessions page for a scope, or <see langword="null" /> where the module has none - the rail shows a Sessions link
    /// only when this is set and answers an address. Pure: it builds a relative URL and does no IO.
    /// </summary>
    public Func<StudioDescriptor, StudioScope?, string?>? SessionsLink { get; init; }

    /// <summary>
    /// The component that draws a plan an engine returns as JSON, in the console's Plan tab and in the plan a query page shows, or
    /// <see langword="null" /> when the module has none: the kit then draws a plan as the tree of text the engine gave. Its parameters are
    /// <c>Json</c> (the plan, a string), <c>Caption</c> (a line under it, a string), <c>Statement</c> (the statement an Explain button planned, a
    /// string, for a what-if) and <c>WhatIf</c> (an object the page hands over). The Postgres module names its plan view (D32).
    /// </summary>
    public Type? PlanComponent { get; init; }

    /// <summary>
    /// The address of the module's plan page for a statement in the editor, or <see langword="null" /> where the module has none (or the
    /// statement is too long for an address) - the console's "Open in Plan" link is drawn only when this answers an address. Pure: it
    /// builds a relative URL and does no IO.
    /// </summary>
    public Func<StudioDescriptor, StudioScope?, string, string?>? PlanLink { get; init; }

    /// <summary>
    /// Whether a schema is one of the database's own - never browsable, however <c>BrowsableSchemas</c> is written - as the module's database says
    /// (the Postgres module: <c>pg_*</c> and <c>information_schema</c>). Pure.
    /// </summary>
    public required Func<string, bool> IsSystemSchema { get; init; }

    /// <summary>The module's dialect for the SQL text the kit shows a person (<see cref="IDatabaseSqlText" />).</summary>
    public required IDatabaseSqlText SqlText { get; init; }

    /// <summary>
    /// What a page served to anyone exposes, in the module's sentence of the banner and the startup guard: "every document, event stream and schema in
    /// this process".
    /// </summary>
    public required string ExposedContent { get; init; }

    /// <summary>
    /// The resource an authorization handler is shown for a scope and a capability (or
    /// <see langword="null" /> for a read): the Marten module's public <c>MartenStoreResource</c>. Pure, and called for every
    /// policy question, so it must not allocate more than the resource itself or do any IO.
    /// </summary>
    public required Func<StudioScope, string?, object> CreateResource { get; init; }

    /// <summary>
    /// The kinds of object the module's database has, as the browser's tabs and the rail's counts draw them, in the order they are drawn. Every kind by default
    /// (Postgres and Marten); SQLite has tables, views and triggers and draws those only. A link that asks for another kind opens the first.
    /// </summary>
    public IReadOnlyList<DatabaseObjectCategory> ObjectCategories { get; init; } = AllObjectCategories;

    /// <summary>Every kind of object the browser can draw, in the order the tabs list them.</summary>
    public static IReadOnlyList<DatabaseObjectCategory> AllObjectCategories { get; } =
    [
        DatabaseObjectCategory.Tables,
        DatabaseObjectCategory.Views,
        DatabaseObjectCategory.Functions,
        DatabaseObjectCategory.Triggers,
        DatabaseObjectCategory.Sequences,
        DatabaseObjectCategory.Types,
    ];

    /// <summary>
    /// The keyboard shortcuts only this studio's pages answer to (1.2), listed on the shortcut sheet after
    /// <see cref="StudioShortcuts.Shared" />: the Marten module's document list and document editor. Empty for a studio with none, so a
    /// The Postgres module host is never told about a key that does nothing on its pages.
    /// </summary>
    public IReadOnlyList<StudioShortcutGroup> ExtraShortcuts { get; init; } = [];
}

/// <summary>The conditions a sidebar entry may carry (<see cref="StudioNavItem.IsShown" />), shared by both studios' descriptors.</summary>
internal static class StudioNavConditions
{
    /// <summary>
    /// Whether the SQL console's capability is effectively on: <c>RunSql</c> set and the master switch off. The entries that
    /// are only a door to a page that runs SQL (the Postgres module's Query) are absent otherwise, so an
    /// administrator is not offered a page whose one sentence is addressed to the developer who configures the host
    /// (issue #37). The page keeps its notice for anyone who reaches it by address.
    /// </summary>
    public static bool RunSqlEnabled(IDatabaseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return !settings.ReadOnly && settings.IsConfigured(StudioCapability.RunSql);
    }
}
