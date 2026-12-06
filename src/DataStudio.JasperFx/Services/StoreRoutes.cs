namespace DataStudio.StoreKit.Services;

/// <summary>
/// The segments the store kit's addresses are built from, assigned once by the store module that brings the kit: its own segment (<c>marten</c>) and the segment the database kit's pages are
/// served at (<c>postgres</c>). A kit serves one module per process (D51), so a second assignment with other values is a mistake and throws.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not constants.</b> A constant cannot hold the segment of whichever module brought the kit. The link classes' route members (<c>EventLinks.StreamsRoute</c>, <c>DocumentLinks.Root</c>) are
/// <see langword="static" /> properties over these, so the 226 sites that name them compile as they did and read the module's own segment at run time.
/// </para>
/// <para>
/// Reading either before the module assigned it throws <see cref="InvalidOperationException" />: an address built from nothing is never served. The store module's registration assigns them (<c>AddMarten()</c>); the test projects'
/// own module initializers assign the same values, so a test that builds an address needs no host.
/// </para>
/// </remarks>
internal static class StoreRoutes
{
    private static readonly object Gate = new();
    private static Segments? configured;

    /// <summary>The store module's segment below the mount: <c>marten</c>.</summary>
    public static string Root => Read().Root;

    /// <summary>The segment the database kit's pages are served at in this host: <c>postgres</c>.</summary>
    public static string PagesSegment => Read().PagesSegment;

    /// <summary>The address of one of the store module's pages below the mount: <c>Page("projections")</c> is <c>marten/projections</c>.</summary>
    /// <param name="relative">The page's path below the module's segment, with no leading slash.</param>
    public static string Page(string relative) => Root + "/" + relative;

    /// <summary>The Stores page.</summary>
    public static string StoresRoute => Page("stores");

    /// <summary>The Tenants page.</summary>
    public static string TenantsRoute => Page("tenants");

    /// <summary>The documents root.</summary>
    public static string DocumentsRoute => Page("documents");

    /// <summary>The streams list.</summary>
    public static string StreamsRoute => Page("events/streams");

    /// <summary>One stream's detail page.</summary>
    public static string StreamDetailRoute => Page("events/streams/s");

    /// <summary>The projection stepper over one stream.</summary>
    public static string StreamStepperRoute => Page("events/streams/step");

    /// <summary>The global feed.</summary>
    public static string FeedRoute => Page("events/feed");

    /// <summary>The event types screen.</summary>
    public static string EventTypesRoute => Page("events/types");

    /// <summary>The event flow screen.</summary>
    public static string EventFlowRoute => Page("events/flow");

    /// <summary>The projections screen.</summary>
    public static string ProjectionsRoute => Page("projections");

    /// <summary>The dead letters screen.</summary>
    public static string DeadLettersRoute => Page("events/dead-letters");

    /// <summary>The parked identities of one projection.</summary>
    public static string ParkedIdentitiesRoute => Page("projections/parked");

    /// <summary>The Query page's address below the mount: the database kit's page, served at the module's pages segment.</summary>
    public static string QueryRoute => PagesSegment + "/query";

    /// <summary>Assigns the segments, once per process.</summary>
    /// <param name="root">The module's own segment.</param>
    /// <param name="pagesSegment">The segment the database kit's pages are served at.</param>
    /// <exception cref="InvalidOperationException">The segments were already assigned other values.</exception>
    public static void Configure(string root, string pagesSegment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(pagesSegment);

        lock (Gate)
        {
            if (configured is { } existing)
            {
                if (existing.Root != root || existing.PagesSegment != pagesSegment)
                {
                    throw new InvalidOperationException(
                        "The store kit's routes were assigned " + existing.Root + "/" + existing.PagesSegment + " and are now asked to be " + root + "/" + pagesSegment
                        + ": one store module serves the kit in a process (D51).");
                }

                return;
            }

            Volatile.Write(ref configured, new Segments(root, pagesSegment));
        }
    }

    // Assigned once, then only read: a reader needs no lock for an immutable holder published with Volatile.Write.
    private static Segments Read() =>
        Volatile.Read(ref configured)
            ?? throw new InvalidOperationException("The store kit's routes were read before a store module assigned them: register the store module first.");

    private sealed record Segments(string Root, string PagesSegment);
}
