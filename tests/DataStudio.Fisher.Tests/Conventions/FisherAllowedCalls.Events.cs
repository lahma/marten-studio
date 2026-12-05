namespace DataStudio.Fisher.Tests.Conventions;

/// <summary>The calls each area's gated writes may make: this file is the events area's.</summary>
internal static partial class FisherAllowedCalls
{
    private const string Writer = "DataStudio.Fisher.Services.Events.FisherEventWriter";

    /// <summary>
    /// The Events area's gated writes: the outermost type that makes each call (full name), the member it calls, the type that declares it (its name) and what gates it, as
    /// <see cref="FisherStorageEnsuringCallTests" />'s own list is written. All are made by <c>FisherEventWriter</c>, which the event data service calls after the capability, both policies, rule W-T
    /// (the file Fisher will pick is the file the scope resolved), a read that found the stream in the scope and, for a compaction, the typed confirmation and the version the dialog described. The
    /// session is pinned to the resolved file with the database the tenancy handed out, so it is never resolved from a tenant.
    /// </summary>
    public static (string Type, string Member, string Target, string Needs)[] Events =>
    [
        (Writer, "OpenSession", "IEventStore",
            "ArchiveStreams, CompactStreams: Fisher's own session pinned to one database (the one the daemon writes through), never resolved from a tenant, so it creates no file and registers no tenant; the session ensures event storage under the file's own AutoCreate, and the service has read the stream's table in that file first"),
        (Writer, "get_Events", "IDocumentSession",
            "ArchiveStreams, CompactStreams: the session's event operations, on the session the writer has just opened; nothing is read or written by asking for them"),
        (Writer, "SaveChangesAsync", "IDocumentSession",
            "ArchiveStreams: commits the queued archive of one stream, in one transaction, on the pinned file; the compaction commits through Fisher's own typed call on the same session"),
    ];
}
