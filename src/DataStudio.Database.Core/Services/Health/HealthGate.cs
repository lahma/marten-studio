namespace DataStudio.Database.Services.Health;

/// <summary>Who may see a finding, or one piece of its evidence.</summary>
/// <remarks>
/// <para>
/// Asked per visitor, after the shared sweep: a sweep's facts are about the database and the same for
/// everybody, and what each visitor is shown of them is decided when the report is drawn (AGENTS.md D27).
/// </para>
/// <para>
/// A check has a gate, and so does each piece of evidence, so that a check can show a count to everybody
/// and the names behind the count only to a visitor through <see cref="Activity" /> - which is the shape the
/// sessions and statements checks need.
/// </para>
/// </remarks>
internal enum HealthGate
{
    /// <summary>
    /// Anyone the store policy passes for the scope they selected - what every studio page asks. A
    /// configuration fact is no more than the Configuration page already shows.
    /// </summary>
    None,

    /// <summary>
    /// The store policy, asked for the database as a whole (<c>TenantId = null</c>): a database-wide number
    /// is about every tenant at once.
    /// </summary>
    Database,

    /// <summary>
    /// <c>ViewDatabaseActivity</c>: the capability on (and <c>ReadOnly</c> off), the store policy for the
    /// database as a whole, and the write policy with the capability named, against the same tenant-less
    /// resource. Anything that names a session, a role, a client address, an application, a statement or a
    /// tenant is behind this.
    /// </summary>
    Activity,
}
