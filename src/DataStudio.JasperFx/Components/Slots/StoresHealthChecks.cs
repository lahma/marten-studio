namespace DataStudio.StoreKit.Components.Slots;

/// <summary>
/// What the Stores page and the module's Health cells (<see cref="StoresHealthCellSlot" />) share: one <see cref="StoresHealthRow" /> a database, the failure of the last action, whether
/// "Check all" is running, and the event that tells the page and every cell to draw again.
/// </summary>
/// <remarks>
/// <para>
/// The page owns one per instance and hands it to every cell as the slot's <c>Checks</c> parameter (an <see cref="object" />: a public component parameter cannot be an internal type). The kit holds
/// no health vocabulary, so a row's glance is an <see cref="object" /> the module's cell reads back as its own type, and "run the sweep for this row" is a delegate the module's cell registers on
/// its row - which is how the page's "Check all" runs one sweep after another without naming the engine.
/// </para>
/// <para>Not thread-safe, and not meant to be: every member is used on the circuit's renderer.</para>
/// </remarks>
internal sealed class StoresHealthChecks
{
    private readonly Dictionary<string, StoresHealthRow> rows = new(StringComparer.Ordinal);

    /// <summary>Raised after the state changed, so the page and every cell draw again.</summary>
    public event Func<Task>? Changed;

    /// <summary>Whether "Check all" is running: every cell's Check is off while it is.</summary>
    public bool CheckingAll { get; set; }

    /// <summary>What went wrong in the last action (a load, a Check, a Check all), or <see langword="null" />.</summary>
    public string? ActionError { get; set; }

    /// <summary>The row of one database of one store: made on first ask, and kept for as long as the page lives.</summary>
    /// <param name="storeKey">The store's registered key.</param>
    /// <param name="identity">The database's identity.</param>
    public StoresHealthRow Row(string storeKey, string identity)
    {
        string key = storeKey + "|" + identity;

        if (!rows.TryGetValue(key, out StoresHealthRow? row))
        {
            row = new StoresHealthRow();
            rows[key] = row;
        }

        return row;
    }

    /// <summary>Tells the page and every cell to draw again.</summary>
    public async Task ChangedAsync()
    {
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

/// <summary>What one database row of the Stores page knows about its Health cell.</summary>
internal sealed class StoresHealthRow
{
    /// <summary>The module's glance at the database's last sweep, or <see langword="null" /> for none recent: the kit does not read it, the module's cell does.</summary>
    public object? Glance { get; set; }

    /// <summary>Whether a sweep is running for the row.</summary>
    public bool Checking { get; set; }

    /// <summary>Whether a Check was tried and left the row without a sweep: Check all does not try it again.</summary>
    public bool Attempted { get; set; }

    /// <summary>Runs the one regular sweep a database's Overview would, and keeps its glance: registered by the module's cell, <see langword="null" /> while there is none.</summary>
    public Func<CancellationToken, Task>? Check { get; set; }
}
