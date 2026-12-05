using DataStudio.Database.Services.Live;
using DataStudio.Services.Settings;

namespace DataStudio.StoreKit.Services;

/// <summary>
/// The sidebar entries every store module shows for the store itself, which a module's descriptor composes with its own: the "Data" section's first entries and the whole "Events" section.
/// </summary>
internal static class StoreNavigation
{
    /// <summary>The "Data" section's title.</summary>
    public const string DataTitle = "Data";

    /// <summary>The "Events" section's title.</summary>
    public const string EventsTitle = "Events";

    /// <summary>The dead-letter entry's badge key.</summary>
    public const string DeadLettersBadge = "dead-letters";

    /// <summary>The projections entry's badge key.</summary>
    public const string ProjectionsBadge = "projections";

    /// <summary>
    /// The "Data" section's entries a store shows before the module's own (Query, Plan): Overview, Stores - drawn only while the visitor may see two or more stores - Tenants - drawn where the header
    /// draws a tenant picker - and Documents.
    /// </summary>
    public static IReadOnlyList<StudioNavItem> DataItems() =>
    [
        new("Overview", StoreRoutes.Root, "grid") { Exact = true },

        // 1.2 (SCOPE-1): every store the visitor may see, drawn only while there are two or more - the header's store picker's own
        // test. A single-store host never sees it; the address still works and shows the one store.
        new("Stores", StoreRoutes.StoresRoute, "grid", Title: "Every store you may see: whether it builds, its tenancy, its databases and their health")
        {
            ShownWhen = DatabaseRailConditions.SeveralSources,
        },

        // 1.2 (SCOPE-2): the tenants the visitor may address, drawn where the header draws a tenant picker.
        new("Tenants", StoreRoutes.TenantsRoute, "list", Title: "The tenants you may address, where each lives and how big it is")
        {
            ShownWhen = DatabaseRailConditions.TenantSelector,
        },
        new("Documents", StoreRoutes.DocumentsRoute, "doc"),
    ];

    /// <summary>The "Events" section: streams, the feed, event types, the event flow and dead letters.</summary>
    /// <param name="deadLettersShown">
    /// Whether the dead-letter entry is drawn: false while the host hides the dead-letter type, which fails closed (a hidden document type is absent, D27). Pure and cheap: it is asked on every
    /// render of the sidebar.
    /// </param>
    public static StudioNavSection EventsSection(Func<bool> deadLettersShown)
    {
        ArgumentNullException.ThrowIfNull(deadLettersShown);

        return new StudioNavSection(
            EventsTitle,
            [
                new("Streams", StoreRoutes.StreamsRoute, "stream"),
                new("Feed", StoreRoutes.FeedRoute, "feed"),
                new("Event types", StoreRoutes.EventTypesRoute, "tag"),
                new("Event flow", StoreRoutes.EventFlowRoute, "flow", Title: "Which projections read each event type, and what they write"),

                // Absent while the host hides DeadLetterEvent, failing closed: a hidden document type is absent (D27), as the Overview's tile is, and the
                // page it would link to says why if reached by address.
                new("Dead letters", StoreRoutes.DeadLettersRoute, "alert", DeadLettersBadge)
                {
                    IsShown = _ => deadLettersShown(),
                },
            ]);
    }
}
