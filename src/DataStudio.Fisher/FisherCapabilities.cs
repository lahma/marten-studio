namespace DataStudio.Fisher;

/// <summary>
/// The operations Data Studio is allowed to perform on a Fisher store beyond browsing it: the mutating ones, and the reads that are authorized like writes - the three that reach
/// past the store's own documents and events (<see cref="RunSql" />, <see cref="BrowseDatabase" /> and <see cref="ViewDefinitions" />). Every property defaults to
/// <see langword="false" />: a freshly mapped studio is a read-only browser of the store until the host enables what it needs, one switch at a time, or calls <see cref="All" />.
/// <see cref="FisherOptions.ReadOnly" /> overrides every property here.
/// </summary>
/// <remarks>
/// There is no capability to delete, replay or skip a dead letter: Fisher offers no operation for it, and the studio writes none of Fisher's tables itself.
/// </remarks>
public sealed class FisherCapabilities
{
    /// <summary>Edit a document's JSON and save it through the store's own diagnostics writer.</summary>
    public bool EditDocuments { get; set; }

    /// <summary>Delete, soft-delete or undelete documents.</summary>
    public bool DeleteDocuments { get; set; }

    /// <summary>Archive event streams.</summary>
    public bool ArchiveStreams { get; set; }

    /// <summary>Start and stop projection agents and the async daemon hosted in this process.</summary>
    public bool ControlDaemon { get; set; }

    /// <summary>Rebuild projections.</summary>
    public bool RebuildProjections { get; set; }

    /// <summary>Advance the high-water mark or correct projection progression in the database.</summary>
    public bool CorrectProgression { get; set; }

    /// <summary>Apply pending schema changes to a store's database.</summary>
    public bool ApplySchemaChanges { get; set; }

    /// <summary>
    /// Compact event streams: replace a long stream's history with a snapshot of its aggregate, through Fisher's own <c>CompactStreamAsync</c>. It is for the people who own the event
    /// store, and it changes what a stream's events are.
    /// </summary>
    public bool CompactStreams { get; set; }

    /// <summary>
    /// Run read-only SQL from the Query page, on the studio's own read-only, interruptible connection. It reads everything the file holds; grant this only to people you would give the
    /// database file to.
    /// </summary>
    public bool RunSql { get; set; }

    /// <summary>
    /// Read the rows and the definitions of the database's objects - the tables, views and triggers - and see its structure at all. Like <see cref="RunSql" /> it is a read treated as a
    /// write for authorization, and <see cref="FisherOptions.ReadOnly" /> turns it off with everything else. It implies <see cref="ViewDefinitions" />.
    /// </summary>
    public bool BrowseDatabase { get; set; }

    /// <summary>
    /// Read the definitions - a view's query, a trigger's statement - of the database's objects, without their rows. Like <see cref="BrowseDatabase" /> it is a read treated as a write for
    /// authorization; <see cref="BrowseDatabase" /> implies it.
    /// </summary>
    public bool ViewDefinitions { get; set; }

    /// <summary>A capabilities object with every capability on.</summary>
    /// <returns>A new instance, so a host can switch one off after.</returns>
    public static FisherCapabilities All() => new()
    {
        EditDocuments = true,
        DeleteDocuments = true,
        ArchiveStreams = true,
        ControlDaemon = true,
        RebuildProjections = true,
        CorrectProgression = true,
        ApplySchemaChanges = true,
        CompactStreams = true,
        RunSql = true,
        BrowseDatabase = true,
        ViewDefinitions = true,
    };
}
