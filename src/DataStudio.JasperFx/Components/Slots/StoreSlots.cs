using DataStudio.Database.Services;

using Microsoft.AspNetCore.Components;

namespace DataStudio.StoreKit.Components.Slots;

/// <summary>
/// The holes in the kit's pages a store module fills with its own components: what only one module can say - the database server's health, a what-if of an index, an accepted-checks list - is drawn by a
/// component of the module, which the kit's page renders through <see cref="DynamicComponent" />. A <see langword="null" /> member draws nothing, and the page says nothing in its place.
/// </summary>
/// <remarks>
/// <para>
/// A module registers one in the container (<c>StoreKitRegistration</c> adds <see cref="None" /> for a module with none), each member naming a component that declares the parameters of the slot's
/// contract - the static class of the slot's name below: its <c>Contract</c> lists every parameter and its type, and its <c>Parameters(...)</c> builds the dictionary a page hands to
/// <see cref="DynamicComponent" />, so a page cannot pass a parameter the contract lacks.
/// </para>
/// <para>
/// <b>Why not a base class.</b> A Razor component is public and a public <c>[Parameter]</c> cannot have an internal type, so a contract written as a base class could not name <see cref="StudioScope" />,
/// the kit's own enum or a record of the kit. A parameter is therefore a string, a number, a <see cref="RenderFragment" /> or an <see cref="EventCallback{TValue}" /> of <see cref="object" />, and the
/// scope travels as its three strings (<c>StoreKey</c>, <c>DatabaseId</c>, <c>TenantId</c>); <c>SlotsTests</c> holds each module's component to the contract by reflection. A module that needs another
/// parameter reports it, and the contract grows for every module.
/// </para>
/// <para>
/// The kit takes no health vocabulary: the Postgres module's and the engine's health types stay where they live, and a slot hands the kit only what the kit has a name for (a code, a title, a subject).
/// </para>
/// </remarks>
internal sealed record StoreSlots
{
    /// <summary>No slot filled: every hole draws nothing.</summary>
    public static StoreSlots None { get; } = new();

    /// <summary>Cached health findings by code as banners (<see cref="StoreHealthBannerSlot" />): Event types and Projections.</summary>
    public Type? HealthBanner { get; init; }

    /// <summary>The Overview's health tile and region (<see cref="StoreOverviewHealthSlot" />).</summary>
    public Type? OverviewHealth { get; init; }

    /// <summary>The Health column of the Stores page's database table (<see cref="StoresHealthCellSlot" />).</summary>
    public Type? StoresHealthCell { get; init; }

    /// <summary>The what-if of an index candidate under the documents list (<see cref="DocumentsWhatIfSlot" />).</summary>
    public Type? DocumentsWhatIf { get; init; }

    /// <summary>The accepted-checks list on the Configuration page (<see cref="ConfigurationAcceptedSlot" />).</summary>
    public Type? ConfigurationAccepted { get; init; }

    /// <summary>The link from the Configuration page to the module's connection page (<see cref="ConfigurationConnectionSlot" />).</summary>
    public Type? ConfigurationConnection { get; init; }

    /// <summary>Each slot with the component the module filled it with and the parameters that component must declare, for the one test that proves a module honours the contract.</summary>
    public IEnumerable<(string Slot, Type? Component, IReadOnlyDictionary<string, Type> Contract)> Contracts()
    {
        yield return (nameof(HealthBanner), HealthBanner, StoreHealthBannerSlot.Contract);
        yield return (nameof(OverviewHealth), OverviewHealth, StoreOverviewHealthSlot.Contract);
        yield return (nameof(StoresHealthCell), StoresHealthCell, StoresHealthCellSlot.Contract);
        yield return (nameof(DocumentsWhatIf), DocumentsWhatIf, DocumentsWhatIfSlot.Contract);
        yield return (nameof(ConfigurationAccepted), ConfigurationAccepted, ConfigurationAcceptedSlot.Contract);
        yield return (nameof(ConfigurationConnection), ConfigurationConnection, ConfigurationConnectionSlot.Contract);
    }
}

/// <summary>The slot parameters every scoped slot shares: a scope as its three strings, and the scope read back.</summary>
internal static class StoreSlotScope
{
    /// <summary>The store key; <see langword="null" /> when the page has no scope, which draws nothing.</summary>
    public const string StoreKey = nameof(StoreKey);

    /// <summary>The database id.</summary>
    public const string DatabaseId = nameof(DatabaseId);

    /// <summary>The tenant id, or <see langword="null" />.</summary>
    public const string TenantId = nameof(TenantId);

    /// <summary>The scope's three parameters, to add to a slot's dictionary.</summary>
    public static void AddTo(IDictionary<string, object?> parameters, StudioScope? scope)
    {
        parameters[StoreKey] = scope?.StoreKey;
        parameters[DatabaseId] = scope?.DatabaseId ?? string.Empty;
        parameters[TenantId] = scope?.TenantId;
    }

    /// <summary>The scope the three parameters name, or <see langword="null" /> without a store key.</summary>
    public static StudioScope? Read(string? storeKey, string? databaseId, string? tenantId) =>
        storeKey is null ? null : new StudioScope(storeKey, databaseId ?? string.Empty, tenantId);

    /// <summary>The three parameters' names and types, for a slot's contract.</summary>
    public static IEnumerable<KeyValuePair<string, Type>> Contract()
    {
        yield return new(StoreKey, typeof(string));
        yield return new(DatabaseId, typeof(string));
        yield return new(TenantId, typeof(string));
    }
}

/// <summary>
/// The health banners of one page, read from the health advisor's cache - never a sweep. A banner is a decoration: one that could not be read is no banner, never a broken page, and no banner is never a
/// claim that the store is healthy. Parameters: the scope's three strings; <c>Codes</c>, the check codes to read and draw; <c>Layout</c>, which page's markup (<see cref="EventTypes" />,
/// <see cref="Projections" />, or <see cref="Silent" />, which draws nothing and only reports); <c>FindingActions</c>, what the page draws under a finding's banner (its argument is the finding's code);
/// <c>Refresh</c>, a number the page raises whenever it wants the cache read again; and <c>OnFindings</c>, an <c>EventCallback</c> of <c>IReadOnlyList&lt;(string Code, string Title, string? Subject)&gt;</c> - what the slot read, as the finding's stable code, its title and what it is about (a projection or shard name, or <see langword="null" /> for the database as a whole) - raised when what the slot read for the scope it is given first arrives and whenever what it read changes (any finding's code, subject or title), never on a re-read that found the same.
/// </summary>
internal static class StoreHealthBannerSlot
{
    /// <summary>The Event types page's markup: a chip with the severity's label, the finding's title and why it matters.</summary>
    public const string EventTypes = nameof(EventTypes);

    /// <summary>The Projections page's markup: a chip with the severity, the finding's title, and per-finding actions.</summary>
    public const string Projections = nameof(Projections);

    /// <summary>Nothing is drawn: the slot only reads the findings and hands them to <c>OnFindings</c> - the rebuild dialog's D08 warnings, which the page words itself.</summary>
    public const string Silent = nameof(Silent);

    /// <summary>The check codes to read and draw.</summary>
    public const string Codes = nameof(Codes);

    /// <summary>Which page's markup to draw: one of <see cref="EventTypes" />, <see cref="Projections" /> and <see cref="Silent" />.</summary>
    public const string Layout = nameof(Layout);

    /// <summary>What the page draws under a finding's banner.</summary>
    public const string FindingActions = nameof(FindingActions);

    /// <summary>A number the page raises whenever it wants the cache read again (its poll tick); a change re-reads, the same value does not.</summary>
    public const string Refresh = nameof(Refresh);

    /// <summary>Raised with the findings the slot read, so a page can say what depends on them.</summary>
    public const string OnFindings = nameof(OnFindings);

    /// <summary>Every parameter the slot's component declares, with its type.</summary>
    public static IReadOnlyDictionary<string, Type> Contract { get; } = new Dictionary<string, Type>(StoreSlotScope.Contract(), StringComparer.Ordinal)
    {
        [Codes] = typeof(IReadOnlyCollection<string>),
        [Layout] = typeof(string),
        [FindingActions] = typeof(RenderFragment<string>),
        [Refresh] = typeof(long),
        [OnFindings] = typeof(EventCallback<IReadOnlyList<(string Code, string Title, string? Subject)>>),
    };

    /// <summary>The parameters of the slot, as <see cref="DynamicComponent.Parameters" /> takes them.</summary>
    public static IDictionary<string, object?> Parameters(
        StudioScope? scope,
        IReadOnlyCollection<string> codes,
        string layout,
        RenderFragment<string>? findingActions = null,
        long refresh = 0,
        EventCallback<IReadOnlyList<(string Code, string Title, string? Subject)>> onFindings = default)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal)
        {
            [Codes] = codes,
            [Layout] = layout,
            [FindingActions] = findingActions,
            [Refresh] = refresh,
            [OnFindings] = onFindings,
        };
        StoreSlotScope.AddTo(parameters, scope);

        return parameters;
    }
}

/// <summary>
/// The Overview's health tile and region: the module's health advisor's answer for the scope, which the kit's page does not read. Parameters: the scope's three strings; <c>Part</c>, <see cref="Tile" /> (the
/// stat tile of the top row) or <see cref="Region" /> (which instance answered, the three worst unmuted findings and the connection line); <c>Refresh</c>, a number the page raises whenever it wants the
/// report read again (its poll tick, which the slot honours at the module's health interval); <c>Reload</c>, a number only the visitor's Refresh raises, which the slot honours at once; and <c>Shared</c>, the page's
/// <see cref="StoreSharedRead" /> (an <see cref="object" />), so that the tile and the region make one read between them.
/// </summary>
internal static class StoreOverviewHealthSlot
{
    /// <summary>The stat tile of the Overview's top row.</summary>
    public const string Tile = nameof(Tile);

    /// <summary>The Health region.</summary>
    public const string Region = nameof(Region);

    /// <summary>Which part to draw.</summary>
    public const string Part = nameof(Part);

    /// <summary>A number the page raises whenever it wants the report read again (its poll tick): the slot reads again only once the module's health interval has passed.</summary>
    public const string Refresh = nameof(Refresh);

    /// <summary>A number only the visitor's Refresh raises: the slot reads again at once, whatever the health interval.</summary>
    public const string Reload = nameof(Reload);

    /// <summary>The page's <see cref="StoreSharedRead" />, which the tile and the region share so that a tick reads once (an <see cref="object" />: a public component parameter cannot be an internal type).</summary>
    public const string Shared = nameof(Shared);

    /// <summary>Every parameter the slot's component declares, with its type.</summary>
    public static IReadOnlyDictionary<string, Type> Contract { get; } = new Dictionary<string, Type>(StoreSlotScope.Contract(), StringComparer.Ordinal)
    {
        [Part] = typeof(string),
        [Refresh] = typeof(long),
        [Reload] = typeof(long),
        [Shared] = typeof(object),
    };

    /// <summary>The parameters of the slot, as <see cref="DynamicComponent.Parameters" /> takes them.</summary>
    public static IDictionary<string, object?> Parameters(StudioScope? scope, string part, long refresh = 0, long reload = 0, StoreSharedRead? shared = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal) { [Part] = part, [Refresh] = refresh, [Reload] = reload, [Shared] = shared };
        StoreSlotScope.AddTo(parameters, scope);

        return parameters;
    }
}

/// <summary>
/// The Health column cell of one database row of the Stores page. Parameters: the database's scope as its three strings (no tenant); <c>Identity</c>, the database's identity as the table shows it;
/// <c>Refresh</c>, a number the page raises whenever it wants the glance read again; and <c>Checks</c>, the page's <see cref="StoresHealthChecks" /> (an <see cref="object" />, because a public component
/// parameter cannot be an internal type), which holds the row's state and is how the page's "Check all" reaches the cell. The cell draws the <c>td</c> itself.
/// </summary>
internal static class StoresHealthCellSlot
{
    /// <summary>The database's identity as the table shows it.</summary>
    public const string Identity = nameof(Identity);

    /// <summary>A number the page raises whenever it wants the glance read again (its poll tick).</summary>
    public const string Refresh = nameof(Refresh);

    /// <summary>The page's <see cref="StoresHealthChecks" />.</summary>
    public const string Checks = nameof(Checks);

    /// <summary>Every parameter the slot's component declares, with its type.</summary>
    public static IReadOnlyDictionary<string, Type> Contract { get; } = new Dictionary<string, Type>(StoreSlotScope.Contract(), StringComparer.Ordinal)
    {
        [Identity] = typeof(string),
        [Refresh] = typeof(long),
        [Checks] = typeof(object),
    };

    /// <summary>The parameters of the slot, as <see cref="DynamicComponent.Parameters" /> takes them.</summary>
    public static IDictionary<string, object?> Parameters(StudioScope? scope, string identity, long refresh = 0, StoresHealthChecks? checks = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal) { [Identity] = identity, [Refresh] = refresh, [Checks] = checks };
        StoreSlotScope.AddTo(parameters, scope);

        return parameters;
    }
}

/// <summary>The what-if of an index candidate, drawn under a documents list: the module's answer, which the kit's page can only host. Parameters: the scope's three strings; <c>Alias</c>, the collection's alias; <c>Candidates</c>, what the list's page read, opaque to the kit (the module's own type); and <c>Request</c>, the <c>DocumentListRequest</c> the list was read with, which the module plans again (a public parameter cannot name the kit's internal record, so it travels as an object).</summary>
internal static class DocumentsWhatIfSlot
{
    /// <summary>The collection's alias.</summary>
    public const string Alias = nameof(Alias);

    /// <summary>The candidates the list's page read.</summary>
    public const string Candidates = nameof(Candidates);

    /// <summary>The <c>DocumentListRequest</c> the list was read with.</summary>
    public const string Request = nameof(Request);

    /// <summary>Every parameter the slot's component declares, with its type.</summary>
    public static IReadOnlyDictionary<string, Type> Contract { get; } = new Dictionary<string, Type>(StoreSlotScope.Contract(), StringComparer.Ordinal)
    {
        [Alias] = typeof(string),
        [Candidates] = typeof(IReadOnlyList<object>),
        [Request] = typeof(object),
    };

    /// <summary>The parameters of the slot, as <see cref="DynamicComponent.Parameters" /> takes them.</summary>
    public static IDictionary<string, object?> Parameters(StudioScope? scope, string? alias, IReadOnlyList<object> candidates, DocumentListRequest? request = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal) { [Alias] = alias, [Candidates] = candidates, [Request] = request };
        StoreSlotScope.AddTo(parameters, scope);

        return parameters;
    }
}

/// <summary>The list of accepted health checks on the Configuration page: the module's answer. Parameters: the scope's three strings.</summary>
internal static class ConfigurationAcceptedSlot
{
    /// <summary>Every parameter the slot's component declares, with its type.</summary>
    public static IReadOnlyDictionary<string, Type> Contract { get; } = new Dictionary<string, Type>(StoreSlotScope.Contract(), StringComparer.Ordinal);

    /// <summary>The parameters of the slot, as <see cref="DynamicComponent.Parameters" /> takes them.</summary>
    public static IDictionary<string, object?> Parameters(StudioScope? scope)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        StoreSlotScope.AddTo(parameters, scope);

        return parameters;
    }
}

/// <summary>The link from the Configuration page to the module's connection page: it draws an anchor around what the page gives it. Parameters: the scope's three strings and <c>ChildContent</c>, what the link says.</summary>
internal static class ConfigurationConnectionSlot
{
    /// <summary>What the link says; the slot draws it inside the anchor.</summary>
    public const string ChildContent = nameof(ChildContent);

    /// <summary>Every parameter the slot's component declares, with its type.</summary>
    public static IReadOnlyDictionary<string, Type> Contract { get; } = new Dictionary<string, Type>(StoreSlotScope.Contract(), StringComparer.Ordinal)
    {
        [ChildContent] = typeof(RenderFragment),
    };

    /// <summary>The parameters of the slot, as <see cref="DynamicComponent.Parameters" /> takes them.</summary>
    public static IDictionary<string, object?> Parameters(StudioScope? scope, RenderFragment? content)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal) { [ChildContent] = content };
        StoreSlotScope.AddTo(parameters, scope);

        return parameters;
    }
}
