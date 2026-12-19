using DataStudio.Services;
using DataStudio.Services.Settings;

using Microsoft.Extensions.Options;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// The Wolverine module as a module of the studio the host registered (D34, D57): its pages, its rail section, its words and its capabilities, composed into the
/// shell's descriptor when it is first resolved. Everything here is pure and reads only the module's own options, read live on every call so the chip follows the
/// options exactly.
/// </summary>
/// <param name="options">The Wolverine module's options.</param>
internal sealed class WolverineModule(IOptions<WolverineModuleOptions> options) : IStudioModule
{
    /// <summary>The compile-time root every Wolverine page's <c>@page</c> starts with.</summary>
    internal const string PageRoot = "/wolverine";

    private readonly IReadOnlyList<StudioPageAssembly> pages = [new(typeof(WolverineModule).Assembly, PageRoot)];

    private readonly IReadOnlyList<StudioNavSection> navigation =
    [
        new StudioNavSection(
            WolverineText.RailSection,
            [
                new StudioNavItem(WolverineText.MessageStoresLabel, WolverineText.Key, "grid"),
                new StudioNavItem(WolverineText.DeadLettersLabel, WolverineAddress.DeadLettersRoute, "alert"),
                new StudioNavItem(WolverineText.StuckLabel, WolverineAddress.StuckRoute, "pulse"),
                new StudioNavItem(WolverineText.ScheduledLabel, WolverineAddress.ScheduledRoute, "list"),
                new StudioNavItem(WolverineText.NodesLabel, WolverineAddress.NodesRoute, "flow"),
                new StudioNavItem(WolverineText.HandlersLabel, WolverineAddress.HandlersRoute, "doc"),
            ]),
    ];

    /// <inheritdoc />
    public string Key => WolverineText.Key;

    /// <inheritdoc />
    public string ProductName => WolverineText.ProductName;

    /// <inheritdoc />
    public IReadOnlyList<StudioPageAssembly> PageAssemblies => pages;

    /// <inheritdoc />
    public IReadOnlyList<StudioNavSection> Navigation => navigation;

    /// <inheritdoc />
    public Type? ScopeSelector => typeof(Components.Layout.WolverineStoreSelector);

    /// <inheritdoc />
    public Type? HeaderSearch => null;

    /// <inheritdoc />
    public Type? CircuitHost => null;

    /// <inheritdoc />
    public Type? ScopeGate => null;

    /// <inheritdoc />
    public string HomeRoute => WolverineText.Key;

    /// <inheritdoc />
    public string Summary => WolverineText.Summary;

    /// <inheritdoc />
    public string ExposedSentence => WolverineText.ExposedSentence;

    /// <inheritdoc />
    public IReadOnlyList<StudioModuleCapabilityGroup> CapabilityGroups
    {
        get
        {
            WolverineCapabilities capabilities = options.Value.Capabilities;

            return
            [
                new StudioModuleCapabilityGroup(
                    WolverineText.CapabilitiesGroup,
                    [
                        new StudioModuleCapability(nameof(WolverineCapabilities.ReplayDeadLetters), WolverineText.ReplayDeadLettersOption, capabilities?.ReplayDeadLetters == true),
                        new StudioModuleCapability(nameof(WolverineCapabilities.DiscardDeadLetters), WolverineText.DiscardDeadLettersOption, capabilities?.DiscardDeadLetters == true),
                    ]),
            ];
        }
    }

    /// <inheritdoc />
    public string? ReadOnlyOption => options.Value.ReadOnly ? WolverineText.ReadOnlyOption : null;

    /// <inheritdoc />
    public string? AllCapabilitiesOption => WolverineText.AllCapabilitiesOption;

    /// <inheritdoc />
    public IReadOnlyList<StudioShortcutGroup> Shortcuts { get; } = [];

    /// <inheritdoc />
    public string AuditEventIds => WolverineText.AuditEventIds;
}
