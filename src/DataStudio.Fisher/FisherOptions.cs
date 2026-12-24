namespace DataStudio.Fisher;

/// <summary>
/// The Fisher module's options: who may reach the host's Fisher stores, what the studio may do to them and beyond reading them, and how long it lets any one read run.
/// </summary>
/// <remarks>
/// There is no connection string anywhere here: the studio reads the stores <em>this application</em> registered, through a read-only connection of its own. Every capability is off by
/// default (D4). The one options object also answers the SQLite pages the module brings, with the names the SQLite module's own options carry.
/// </remarks>
public sealed class FisherOptions
{
    /// <summary>
    /// The authorization policy asked, with a <see cref="FisherStoreResource" /> naming the store and database as the resource, before anything of a store or database is listed or
    /// read. <see langword="null" /> asks none, and the shell's own policy still decides who reaches the studio at all.
    /// </summary>
    public string? StoreAuthorizationPolicy { get; set; }

    /// <summary>
    /// The authorization policy asked, with the capability named on the <see cref="FisherStoreResource" />, for every mutating call and every read authorized like a write.
    /// <see langword="null" /> falls back to <see cref="StoreAuthorizationPolicy" />.
    /// </summary>
    public string? WriteAuthorizationPolicy { get; set; }

    /// <summary>Turns every capability of this module off, whatever <see cref="Capabilities" /> says; the shell's own <c>ReadOnly</c> turns off every module's.</summary>
    public bool ReadOnly { get; set; }

    /// <summary>What the studio may do to a store beyond reading its structure: every capability off by default.</summary>
    public FisherCapabilities Capabilities { get; set; } = new();

    /// <summary>The page size a grid opens with: between 1 and <see cref="MaxPageSize" />.</summary>
    public int DefaultPageSize { get; set; } = 50;

    /// <summary>The largest page size a visitor may ask for: between 1 and 5000.</summary>
    public int MaxPageSize { get; set; } = 500;

    /// <summary>
    /// How long a sweep of the health checks is shared before another is run: the Health page asks again while it is open, never more often than the shell refreshes, and
    /// Fisher's Overview asks for none. Between fifteen seconds and one hour.
    /// </summary>
    public TimeSpan HealthInterval { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>The longest any one read may run before the studio interrupts it: between one second and ten minutes.</summary>
    public TimeSpan QueryTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>The largest value, in bytes, rendered inline before it is offered on demand: between 1 and 64 MiB.</summary>
    public int MaxInlineValueBytes { get; set; } = 512 * 1024;

    /// <summary>The most rows the SQL console returns: between 1 and 10000.</summary>
    public int MaxSqlConsoleRows { get; set; } = 500;

    /// <summary>Above this many rows a count is refused, and the page says that there are more; SQLite keeps no estimate, so a count below it is exact. Never negative.</summary>
    public long ExactCountThreshold { get; set; } = 100_000;
}
