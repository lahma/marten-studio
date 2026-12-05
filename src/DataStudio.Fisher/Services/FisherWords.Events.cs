namespace DataStudio.Fisher.Services;

/// <summary>The sentences of the Events area (P402-3): what the event reads say to a visitor that the store kit's words do not.</summary>
internal static partial class FisherWords
{
    /// <summary>A refusal of a visitor's scope on an event read; it says nothing about what is behind it (D5).</summary>
    public static string EventsNotAuthorized => "Not authorized for this store, database or tenant.";

    /// <summary>A stream id that cannot be this store's: its streams are identified by GUIDs.</summary>
    public static string NotAStreamId => "That is not a usable stream id: this store identifies its streams by GUID.";

    /// <summary>A stream that two or more tenants each have, read with no tenant selected.</summary>
    public static string StreamNeedsATenant => "More than one tenant has a stream with this id: choose a tenant to read it.";

    /// <summary>The store registers no DCB tag type.</summary>
    public static string NoTagTypes => "This store registers no DCB tag types, so there are no tags to filter on.";

    /// <summary>A tag type the store does not register.</summary>
    /// <param name="name">What the visitor typed, bounded.</param>
    /// <param name="registered">The registered types, spelled for the sentence.</param>
    public static string UnknownTagType(string name, string registered) =>
        "This store registers no tag type called '" + name + "'. Registered: " + registered + ".";

    /// <summary>A tag table the file does not have yet.</summary>
    /// <param name="type">The tag type's name.</param>
    /// <param name="table">The table's name.</param>
    public static string TagTableNotInFile(string type, string table) =>
        table + " is not in this file yet, so no event carries a " + type + " tag.";

    /// <summary>The note on a tag type whose table is declared and not in the file.</summary>
    public static string TagTableNotCreatedNote => "The table is not in this file yet: Fisher creates it with the event store's schema.";

    /// <summary>The filter verdict reason of a tag type whose table is not in the file.</summary>
    public static string NoTagTableToFilterOn => "There is no tag table to filter on.";

    /// <summary>The filter verdict reason of a tag table that has an index leading with its value.</summary>
    /// <param name="table">The table's name.</param>
    public static string TagTableIndexBacked(string table) =>
        "Index-backed: the primary key of " + table + " leads with value, so the filter reads only that value's rows.";

    /// <summary>A note on a tag table whose rows were not counted: SQLite never analysed it and it is too large to count here.</summary>
    public static string TagRowsNotCounted => "SQLite has not analysed this table and it is too large to count here, so there is no number.";

    /// <summary>A note on the number of a tag table that came from a bounded exact count.</summary>
    public static string TagRowsCounted => "Counted exactly: SQLite has not analysed this table, and it is small.";

    /// <summary>A note on the number of a tag table that came from <c>sqlite_stat1</c>.</summary>
    public static string TagRowsEstimated => "Estimated from sqlite_stat1.";

    /// <summary>The event flow could not read the daemon's shard list.</summary>
    public static string FlowSubscriptionsUnavailable => "Subscriptions could not be read from this store's options.";

    /// <summary>A projection whose declared event types the studio cannot read.</summary>
    public static string FlowUnreadableInput => "The studio cannot read which event types this declares, so it is shown as fed every event.";

    /// <summary>A projection whose event types could not be listed.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string FlowCouldNotDescribe(string exceptionType) => "could not describe its event types: " + exceptionType;

    /// <summary>A composite projection whose members could not be listed.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string FlowCouldNotListMembers(string exceptionType) => "could not list its members: " + exceptionType;

    /// <summary>A projection whose published types could not be listed.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string FlowCouldNotDescribeWrites(string exceptionType) => "could not describe what it writes: " + exceptionType;

    /// <summary>The event shape check does not read stored events back into their types yet.</summary>
    public static string EventShapeNotChecked =>
        "Checking how the stored events read back into their types is not available for this store yet: the studio can build an event from a stored row without opening a Fisher session, which time travel and the stepper use, but this check is not built on it.";

    /// <summary>
    /// What the members of the Events area that a later step supplies say until it does: time travel, the stepper, the compaction's reads, archiving and compaction. Removed with the file that says it
    /// (<c>FisherEventDataService.Pending.cs</c>).
    /// </summary>
    public static string NotAvailableYet => "This is not available for a Fisher store yet.";
}
