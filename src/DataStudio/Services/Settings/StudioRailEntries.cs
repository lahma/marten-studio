using DataStudio.Components;

namespace DataStudio.Services.Settings;

/// <summary>One section of the rail as this visitor sees it: the entries the rail draws, in order.</summary>
/// <param name="Section">The composed section.</param>
/// <param name="Items">Its entries that are shown, including one with no route yet (drawn disabled).</param>
internal sealed record StudioRailSection(StudioNavSection Section, IReadOnlyList<StudioNavItem> Items);

/// <summary>One entry of the rail that leads to a page, as the rail draws it for this visitor.</summary>
/// <param name="Label">What the link says.</param>
/// <param name="Title">The tooltip: the entry's own, or its label.</param>
/// <param name="SectionTitle">The title of the section that holds it.</param>
/// <param name="Href">The link the rail draws, with whatever its module's links carry (the database: its scope).</param>
internal sealed record StudioRailEntry(string Label, string Title, string SectionTitle, string Href);

/// <summary>
/// What the rail shows this circuit, in one place (#204): which sections and entries are drawn, and the link each one wears. The rail
/// (<c>NavMenu</c>) draws exactly this, and Find's Page group offers exactly this - so Find can never show or open an entry the rail hides, and
/// a page it offers grants nothing the rail did not (D44, D5): the destination authorizes as always.
/// </summary>
/// <remarks>
/// Scoped, and in memory: every answer is read at the call, from the shell's settings and each module's rail, and nothing is cached, so it is
/// never older than the state the rail itself would draw from.
/// </remarks>
internal sealed class StudioRailEntries(StudioShellDescriptor shell, IShellSettings settings, IEnumerable<IStudioModuleRail> rails)
{
    private readonly IStudioModuleRail[] moduleRails = [.. rails];

    /// <summary>The sections the rail draws, in order, each with the entries that are shown.</summary>
    public IReadOnlyList<StudioRailSection> Sections() =>
        [.. shell.Navigation.Select(section => new StudioRailSection(section, [.. section.Items.Where(entry => IsShown(section, entry))]))];

    /// <summary>
    /// Whether an entry is drawn: every one whose descriptor has no condition, and otherwise what the condition says (the Marten module's Dead
    /// letters entry is absent while the host hides <c>DeadLetterEvent</c>, failing closed, as a hidden document type is absent, D27), and then
    /// what the entry's module says of it, when the module has a rail.
    /// </summary>
    /// <param name="section">The section that holds the entry.</param>
    /// <param name="item">The entry.</param>
    public bool IsShown(StudioNavSection section, StudioNavItem item) =>
        (item.IsShown is null || item.IsShown(settings)) && (RailOf(section)?.IsShown(item) ?? true);

    /// <summary>
    /// The rail's href for a page: what its module's links carry (the database's: the scope the studio is about, 1.2), or the bare link of a
    /// module with no rail (D34: its pages are about their own scope, and the host's waits in memory).
    /// </summary>
    /// <param name="section">The section that holds the entry.</param>
    /// <param name="subPath">The entry's route below the studio root.</param>
    public string Link(StudioNavSection section, string subPath)
    {
        string href = StudioLink.To(subPath);
        return RailOf(section) is { } rail ? rail.Decorate(href) : href;
    }

    /// <summary>Every shown entry that leads to a page, in rail order, with the link the rail draws: what Find's Page group offers. An entry with no route is not offered.</summary>
    public IReadOnlyList<StudioRailEntry> Entries()
    {
        List<StudioRailEntry> entries = [];
        foreach (StudioRailSection shown in Sections())
        {
            foreach (StudioNavItem item in shown.Items)
            {
                if (item.Route is not null)
                {
                    entries.Add(new StudioRailEntry(item.Label, item.Title ?? item.Label, shown.Section.Title, Link(shown.Section, item.Route)));
                }
            }
        }

        return entries;
    }

    /// <summary>The rail of the module that contributed <paramref name="section" />, or <see langword="null" /> for a module with none.</summary>
    private IStudioModuleRail? RailOf(StudioNavSection section) =>
        section.ModuleKey is null
            ? null
            : moduleRails.FirstOrDefault(rail => string.Equals(rail.ModuleKey, section.ModuleKey, StringComparison.Ordinal));
}
