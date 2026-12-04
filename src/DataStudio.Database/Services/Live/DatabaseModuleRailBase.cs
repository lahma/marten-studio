using DataStudio.Database.Components;
using DataStudio.Database.Services.Settings;
using DataStudio.Services.Settings;

namespace DataStudio.Database.Services.Live;

/// <summary>The conditions the database's rail answers for an entry (<see cref="StudioNavItem.ShownWhen" />).</summary>
internal static class DatabaseRailConditions
{
    /// <summary>Drawn while the visitor may see two or more stores or sources: the header's picker's own test (the Marten module's Stores entry).</summary>
    public const string SeveralSources = "several-sources";

    /// <summary>Drawn where the header draws a tenant picker (the Marten module's Tenants entry).</summary>
    public const string TenantSelector = "tenant-selector";

    /// <summary>
    /// What a condition key says for a scope state: <see langword="true" /> for no key, the key's test otherwise, and <see langword="false" /> for a key
    /// nothing here knows (fail closed). Pure and in-memory: it reads what <see cref="StudioState" /> already holds.
    /// </summary>
    /// <param name="key">The entry's <see cref="StudioNavItem.ShownWhen" />.</param>
    /// <param name="state">The circuit's scope state.</param>
    public static bool IsShown(string? key, StudioState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        return key switch
        {
            null => true,
            SeveralSources => state.KnownStoreCount > 1,
            TenantSelector => state.ShowTenantSelector,
            _ => false,
        };
    }
}

/// <summary>
/// The scope half of what the shell's rail needs of a database module (D34): its links carry the studio's scope, and some of its entries are drawn only for
/// some scope states. A module adds what it reads for the badges, and nothing else: <see cref="PlainDatabaseModuleRail" /> is the one with none.
/// </summary>
/// <remarks>
/// <para>
/// Moved from the Postgres module's rail, not rewritten. Scoped, because the scope it reads for is the circuit's.
/// </para>
/// <para>
/// A host's <see cref="Changed" /> handler is subscribed to <see cref="StudioState.ScopeChanged" /> itself, at the moment the host subscribes - the
/// slot <c>NavMenu</c> had when it subscribed in its own <c>OnInitializedAsync</c>, after the circuit host's, which is what keeps 1.2's N5b window
/// (the address follows the scope before anything else reacts) as narrow as it was. A module that raises <see cref="Changed" /> for more than the scope
/// overrides the event and calls the base accessors where its own subscriptions belong.
/// </para>
/// </remarks>
internal abstract class DatabaseModuleRailBase : IStudioModuleRail
{
    private readonly StudioDescriptor descriptor;

    /// <summary>Creates the rail for the circuit.</summary>
    /// <param name="state">The circuit's scope.</param>
    /// <param name="descriptor">The studio's descriptor: the name of the source parameter the links carry.</param>
    protected DatabaseModuleRailBase(StudioState state, StudioDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(descriptor);

        State = state;
        this.descriptor = descriptor;
    }

    /// <summary>The circuit's scope.</summary>
    protected StudioState State { get; }

    /// <inheritdoc />
    public string ModuleKey => descriptor.Key;

    /// <summary>
    /// The rail's href for a page: the page, carrying the scope the studio is about (1.2). A rail click is a client-side navigation, and
    /// an address without <c>store=&amp;db=</c> would show the previous scope's page under no scope until the shell rewrote it. Read at
    /// render, and the rail renders again on every location change and, synchronously, whenever the scope its links carry moves
    /// (<see cref="StudioState.LinkScopeChanged" />), so it is never older than the address. The scope is
    /// <see cref="StudioState.LinkScope" />: the one being applied while the catalog is read (a pasted address, a picker just
    /// moved), else the active one.
    /// </summary>
    /// <param name="href">The entry's href below the mount.</param>
    public string Decorate(string href) => StudioScopeQuery.Append(href, State.LinkScope, descriptor.SourceQueryParameter);

    /// <summary>
    /// Whether an entry is drawn for the visitor's scope state: every one with no condition, and otherwise what its key says (1.2). Pure and
    /// in-memory: the sidebar asks it on every render and redraws on every scope change, so it reads what <see cref="StudioState" /> already
    /// holds and does no I/O. A key this rail does not know is not shown, failing closed.
    /// </summary>
    /// <param name="item">The entry.</param>
    public bool IsShown(StudioNavItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        return DatabaseRailConditions.IsShown(item.ShownWhen, State);
    }

    /// <inheritdoc />
    /// <remarks>The scope's own synchronous event, forwarded: the host's handler is the one <see cref="StudioState" /> raises.</remarks>
    public event Action? LinksChanged
    {
        add => State.LinkScopeChanged += value;
        remove => State.LinkScopeChanged -= value;
    }

    /// <inheritdoc />
    /// <remarks>The scope's own event, forwarded: a host is told when the scope moves.</remarks>
    public virtual event Func<Task>? Changed
    {
        add => State.ScopeChanged += value;
        remove => State.ScopeChanged -= value;
    }

    /// <inheritdoc />
    public abstract ValueTask StartAsync(Microsoft.JSInterop.IJSRuntime js, CancellationToken cancellationToken);

    /// <inheritdoc />
    public abstract ValueTask<IReadOnlyDictionary<string, StudioNavBadge>?> ReadBadgesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The rail of a database module with nothing to badge: the links carry the scope and the entries follow its state, and no entry wears a badge.
/// </summary>
internal sealed class PlainDatabaseModuleRail : DatabaseModuleRailBase
{
    /// <summary>Creates the rail for the circuit.</summary>
    /// <param name="state">The circuit's scope.</param>
    /// <param name="descriptor">The studio's descriptor.</param>
    public PlainDatabaseModuleRail(StudioState state, StudioDescriptor descriptor)
        : base(state, descriptor)
    {
    }

    /// <inheritdoc />
    public override ValueTask StartAsync(Microsoft.JSInterop.IJSRuntime js, CancellationToken cancellationToken) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public override ValueTask<IReadOnlyDictionary<string, StudioNavBadge>?> ReadBadgesAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyDictionary<string, StudioNavBadge>?>(new Dictionary<string, StudioNavBadge>());
}
