namespace DataStudio.Services.Settings;

/// <summary>
/// What the rail last read for its badges, kept for the circuit so that the front page's tiles can show the same badges without reading anything (D55: what needs
/// attention is not folded away, and the front page reads nothing of its own). The rail (<c>NavMenu</c>) is the only writer: it reads through its modules' rails on
/// its own poll, and publishes the merged answer here; a page that shows the badges reads <see cref="Current" /> and redraws on <see cref="Changed" />.
/// </summary>
/// <remarks>
/// Scoped, so it is the circuit's, as the rail is. It holds no read of its own, no timer and no module state: with no rail drawn, <see cref="Current" /> stays empty.
/// </remarks>
internal sealed class StudioRailBadges
{
    private static readonly IReadOnlyDictionary<string, StudioNavBadge> None = new Dictionary<string, StudioNavBadge>(StringComparer.Ordinal);

    private readonly Lock gate = new();
    private IReadOnlyDictionary<string, StudioNavBadge> current = None;

    /// <summary>Raised after <see cref="Current" /> was replaced. Every handler is awaited, in turn.</summary>
    public event Func<Task>? Changed;

    /// <summary>The badges the rail last read, by badge key; empty until it has read.</summary>
    public IReadOnlyDictionary<string, StudioNavBadge> Current
    {
        get
        {
            lock (gate)
            {
                return current;
            }
        }
    }

    /// <summary>Replaces what the rail last read and tells whoever shows it.</summary>
    /// <param name="badges">The rail's merged badges.</param>
    public async Task PublishAsync(IReadOnlyDictionary<string, StudioNavBadge> badges)
    {
        ArgumentNullException.ThrowIfNull(badges);

        lock (gate)
        {
            current = badges;
        }

        if (Changed is not { } handlers)
        {
            return;
        }

        foreach (Func<Task> handler in handlers.GetInvocationList().Cast<Func<Task>>())
        {
            await handler();
        }
    }
}
