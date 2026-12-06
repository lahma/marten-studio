namespace DataStudio.Fisher.Services;

/// <summary>The sentences of the documents' reads: the rail, the list, one document and the probes (<c>FisherDocumentDataService</c>).</summary>
internal static partial class FisherWords
{
    /// <summary>The option that sets how large a collection may be before the studio declines an exact count.</summary>
    public const string ExactCountOption = "FisherOptions.ExactCountThreshold";

    /// <summary>A collection that no mapping of the store names.</summary>
    /// <param name="alias">The alias, escaped and bounded.</param>
    public static string NoCollection(string alias) => "This store has no collection called '" + alias + "'.";

    /// <summary>A collection whose table the file does not have yet: the studio reads what Fisher created and creates nothing.</summary>
    /// <param name="alias">The alias, escaped and bounded.</param>
    /// <param name="table">The table's name.</param>
    public static string CollectionNotCreated(string alias, string table) =>
        "Collection '" + alias + "' has no table in this database yet: Fisher creates '" + table + "' the first time it stores a document of the type, and Data Studio never creates one.";

    /// <summary>A table of a collection's name that exists but lacks <c>id</c> or <c>data</c>: it is not the table Fisher writes, so it is a fault and not a table nobody created yet.</summary>
    /// <param name="alias">The alias, escaped and bounded.</param>
    /// <param name="table">The table's name.</param>
    public static string CollectionTableNotFishers(string alias, string table) =>
        "The table '" + table + "' of collection '" + alias + "' has no id or data column, so it is not the table Fisher writes, and the studio does not read it.";

    /// <summary>A search typed in a store whose search is not offered yet.</summary>
    public static string SearchNotAvailable =>
        "Searching is not available for this store yet: the document search of Data Studio does not read a Fisher store. Clear the search to list the collection.";

    /// <summary>A page the list could not read because the cursor or the offset is not one the list issued.</summary>
    public static string CursorInvalid => "The page the address names is not one this list issued: open the collection again.";

    /// <summary>An offset past the studio's bound.</summary>
    /// <param name="maximum">The largest offset.</param>
    public static string OffsetTooLarge(int maximum) =>
        "The list will not skip more than " + maximum.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " rows: page by the keyset instead.";

    /// <summary>An id that does not fit the collection's id column.</summary>
    /// <param name="alias">The alias, escaped and bounded.</param>
    /// <param name="idType">What the id must be, in words.</param>
    public static string IdMalformed(string alias, string idType) =>
        "The id is not " + idType + ", which is what the ids of '" + alias + "' are.";

    /// <summary>What an id of a Guid-keyed collection is, for <see cref="IdMalformed" />.</summary>
    public const string IdIsGuid = "a Guid";

    /// <summary>What an id of an integer-keyed collection is, for <see cref="IdMalformed" />.</summary>
    public const string IdIsNumber = "a whole number";

    /// <summary>A document that is not in the collection.</summary>
    /// <param name="alias">The alias, escaped and bounded.</param>
    /// <param name="id">The id, escaped and bounded.</param>
    /// <param name="tenant">The selected tenant, escaped and bounded, or <see langword="null" />.</param>
    public static string DocumentNotFound(string alias, string id, string? tenant) =>
        "No document with id '" + id + "' is in '" + alias + "'" + (tenant is null ? "." : " for tenant '" + tenant + "'.");

    /// <summary>An id several tenants of a conjoined collection each hold, read with no tenant selected.</summary>
    /// <param name="alias">The alias, escaped and bounded.</param>
    /// <param name="id">The id, escaped and bounded.</param>
    public static string DocumentInSeveralTenants(string alias, string id) =>
        "More than one tenant holds a document with id '" + id + "' in '" + alias + "': select the tenant to read.";

    /// <summary>A read that failed for a reason of the file or the statement; never the exception's own words, which may carry the host's.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string ReadFailed(string exceptionType) =>
        "The read failed (" + exceptionType + "): the application's own log has the detail at Debug level.";

    /// <summary>The documents of the hierarchy the rail lists under a collection: how it is described to a person who hovers it.</summary>
    /// <param name="alias">The root's alias.</param>
    public static string SubclassOf(string alias) => "A subclass of '" + alias + "', stored in its table.";

    /// <summary>The <c>_recent</c> region of a store whose collections keep no <c>last_modified</c>.</summary>
    public static string RecentNeedsLastModified =>
        "No collection of this store keeps the moment a document was last written, so there is nothing to order the recent documents by.";
}
