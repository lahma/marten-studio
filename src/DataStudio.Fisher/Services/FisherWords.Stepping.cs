namespace DataStudio.Fisher.Services;

/// <summary>The sentences of time travel, the stepper and the compaction dialog's fold check (P402-4).</summary>
internal static partial class FisherWords
{
    /// <summary>A type name a request carried that is not one the store offers for a replay.</summary>
    /// <param name="typeName">The visitor's text, escaped and bounded.</param>
    public static string ReplayNotAnAggregateType(string typeName) => "'" + typeName + "' is not one of this store's aggregate types.";

    /// <summary>A stream id the store's stream identity cannot read.</summary>
    /// <param name="isGuid">Whether the store keys its streams by GUID.</param>
    public static string ReplayStreamIdNotUsable(bool isGuid) =>
        isGuid
            ? "This store keys its streams by GUID, and that stream id is not one."
            : "This store keys its streams by string, and that stream id is empty.";

    /// <summary>The empty GUID, or the empty key, which is not a stream the studio replays.</summary>
    public static string ReplayEmptyStreamId =>
        "This stream's id is the empty GUID (or an empty key), which names no stream a fold can be limited to. The studio does not replay it.";

    /// <summary>A stream with more events than a replay holds.</summary>
    /// <param name="limit">The most events a replay folds, formatted.</param>
    public static string ReplayTooLong(string limit) =>
        "This stream holds more than " + limit + " events up to that version, which is more than a replay reads at once. Step it instead: the stepper reads a window of the stream at a time.";

    /// <summary>A stepper or replay call that ran past the studio's query timeout.</summary>
    /// <param name="what">What was being done, as a sentence start.</param>
    /// <param name="seconds">The timeout in whole seconds, formatted.</param>
    public static string FoldOverBudget(string what, string seconds) =>
        what + " took longer than the studio's query timeout (" + seconds + " s), so it was stopped. Each window folds every event before it; a stream this long, or a projection this slow, needs a longer "
        + FisherText.OptionsName + ".QueryTimeout.";

    /// <summary>An event the studio will not fold because Fisher would have changed it first.</summary>
    /// <param name="sequence">The event's sequence.</param>
    /// <param name="eventType">The event type name the row carries, escaped and bounded.</param>
    public static string EventNeedsUpcasting(long sequence, string eventType) =>
        "Event " + sequence.ToString(System.Globalization.CultureInfo.InvariantCulture) + " (" + eventType
        + ") is an event type the store upcasts before a projection sees it, and Data Studio does not run an application's upcasts, so it is not folded: the aggregate it would produce is not the one Fisher's own fold would.";

    /// <summary>An event whose .NET type this process does not map.</summary>
    /// <param name="sequence">The event's sequence.</param>
    /// <param name="eventType">The event type name the row carries, escaped and bounded.</param>
    public static string EventNotMapped(long sequence, string eventType) =>
        "Event " + sequence.ToString(System.Globalization.CultureInfo.InvariantCulture) + " (" + eventType
        + ") is not mapped in this process: its stored .NET type is not one of the store's event types here. It is not folded, and the studio does not register it on the application's store to find out.";

    /// <summary>A binary event whose type has no serializer in this process.</summary>
    /// <param name="sequence">The event's sequence.</param>
    /// <param name="eventType">The event type name the row carries, escaped and bounded.</param>
    public static string EventBinaryNotReadable(long sequence, string eventType) =>
        "Event " + sequence.ToString(System.Globalization.CultureInfo.InvariantCulture) + " (" + eventType
        + ") has a binary body, and no binary serializer is registered for its type in this process, so it cannot be read back. It is not folded.";

    /// <summary>An event whose body would not deserialize.</summary>
    /// <param name="sequence">The event's sequence.</param>
    /// <param name="eventType">The event type name the row carries, escaped and bounded.</param>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string EventBodyNotReadable(long sequence, string eventType, string exceptionType) =>
        "Event " + sequence.ToString(System.Globalization.CultureInfo.InvariantCulture) + " (" + eventType + ") could not be read back as its .NET type (" + exceptionType + "). It is not folded.";

    /// <summary>The fold check cannot say, because the stream is not one the dialog offers.</summary>
    public static string FoldCheckNotOffered => "the stream is not offered for compaction";

    /// <summary>The fold check cannot address the stream.</summary>
    public static string FoldCheckNotAddressable => "the stream's id cannot be addressed";

    /// <summary>The fold check cannot read the stream's events.</summary>
    public static string FoldCheckNotRead => "the studio cannot read this stream's events the way Fisher does";

    /// <summary>The fold check found no events.</summary>
    public static string FoldCheckNoEvents => "the studio's read found no events to fold";

    /// <summary>The fold check found a stream that is not this scope's.</summary>
    public static string FoldCheckNotInScope => "the stream is not in this scope";

    /// <summary>The fold check threw.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string FoldCheckThrew(string exceptionType) => "the fold threw " + exceptionType;

    /// <summary>The fold check ran past the timeout.</summary>
    /// <param name="seconds">The timeout in whole seconds, formatted.</param>
    public static string FoldCheckOverBudget(string seconds) => "it took longer than the studio's query timeout of " + seconds + " s";

    /// <summary>A read of a stream failed in a way the studio words itself.</summary>
    /// <param name="what">What was being read, as a verb phrase.</param>
    /// <param name="exceptionType">The exception's type name, never its words, which may be the application's own.</param>
    public static string ReplayReadFailed(string what, string exceptionType) => "Data Studio could not " + what + " (" + exceptionType + ").";

    /// <summary>The refusal a visitor who may not reach the scope is given.</summary>
    public static string ReplayNotAuthorized => "Not authorized for this store, database or tenant.";

    /// <summary>A step past the first events of a stream whose projection must be folded from the start each time.</summary>
    /// <param name="limit">The most events such a walk folds, formatted.</param>
    public static string StepFromTheStartPastLimit(string limit) =>
        "Folding from the stream's first event for every step is something the studio does for the first " + limit + " events of a stream, and this step is past them.";

    /// <summary>A compacted stream whose projection must be folded from the start each time.</summary>
    public static string StepCompactedFromTheStart =>
        "This stream is compacted, and folding it from its first event more than once would start each fold from the snapshot the fold before it changed - so the studio does not step it this way.";

    /// <summary>The stepper's search was asked with no path.</summary>
    public static string StepSearchNeedsAPath => "Name a value of the aggregate to watch - a path such as total, items[0].sku or $.status.";

    /// <summary>The stepper's search found no such stream in the scope.</summary>
    public static string StepSearchNoSuchStream => "There is no such stream in this scope to search.";

    /// <summary>The dead letters beside a window of steps could not be read.</summary>
    /// <param name="why">Why, in the studio's own words.</param>
    public static string StepDeadLettersNotRead(string why) => "The dead letters that name these events could not be read: " + why;
}
