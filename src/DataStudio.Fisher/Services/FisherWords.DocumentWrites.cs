using System.Globalization;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The sentences of the document writes (<c>FisherDocumentWriteService</c>): what a refused preview, save, delete, undelete or bulk delete says. A value a visitor could shape (an alias, an id, a
/// tenant, a property path) arrives already escaped and bounded by the caller, and no sentence carries a path or a connection string.
/// </summary>
internal static partial class FisherWords
{
    /// <summary>The collection is not one of the store's document types.</summary>
    /// <param name="alias">The alias, escaped and bounded.</param>
    /// <param name="storeKey">The store's key.</param>
    public static string WriteNoSuchCollection(string alias, string storeKey) =>
        "'" + alias + "' is not a document collection of Fisher store '" + storeKey + "'. Nothing was written.";

    /// <summary>The collection's table is not in the file: a write would make Fisher create it, and Data Studio never creates one.</summary>
    /// <param name="alias">The alias, escaped and bounded.</param>
    /// <param name="file">The file's name, without its directory.</param>
    public static string WriteTableNotCreated(string alias, string file) =>
        "The table of '" + alias + "' has not been created in file '" + file + "', and Fisher would create it to write (or refuse, where the store's AutoCreate is None): Data Studio never creates one. Apply the schema from the application first (the Schema page's preview shows what is missing). Nothing was written.";

    /// <summary>The table does not have the column the collection's concurrency is kept in.</summary>
    /// <param name="alias">The alias, escaped and bounded.</param>
    /// <param name="file">The file's name, without its directory.</param>
    /// <param name="column">The column's name.</param>
    public static string WriteVersionColumnMissing(string alias, string file, string column) =>
        "The table of '" + alias + "' in file '" + file + "' has no '" + column + "' column that the store's configuration declares, so a write could not be checked against a concurrent change. Apply the schema from the application first (the Schema page's preview shows what is missing). Nothing was written.";

    /// <summary>A collection kept per tenant, reached with no tenant selected: Fisher would write the default tenant's row.</summary>
    /// <param name="alias">The alias, escaped and bounded.</param>
    public static string WriteNeedsATenant(string alias) =>
        "'" + alias + "' keeps one document of each id for every tenant, and Data Studio changes one tenant's at a time: select a tenant first. Nothing was written.";

    /// <summary>An id that is not a value of the id type the collection is keyed by.</summary>
    /// <param name="alias">The alias, escaped and bounded.</param>
    /// <param name="id">The id, escaped and bounded.</param>
    public static string WriteIdNotValid(string alias, string id) =>
        "'" + id + "' is not an id that '" + alias + "' can have, so there is no such document.";

    /// <summary>A collection whose type the studio cannot build or find the row's type for.</summary>
    /// <param name="typeName">The type's name.</param>
    /// <param name="discriminator">The row's type alias, escaped and bounded.</param>
    public static string WriteRowTypeUnknown(string typeName, string discriminator) =>
        "The document's own type ('" + discriminator + "', of '" + typeName + "') is not one this application has loaded, so the edit cannot be worked out. Nothing was written.";

    /// <summary>The edit is not JSON.</summary>
    /// <param name="where">Where in the text it went wrong, or empty.</param>
    /// <param name="message">The parser's own words, escaped and bounded.</param>
    public static string WriteEditNotJson(string where, string message) =>
        "That is not valid JSON" + where + ": " + message;

    /// <summary>What the audit records for an edit that is not JSON.</summary>
    public const string WriteEditNotJsonAudit = "The edit is not valid JSON.";

    /// <summary>The edit could not be built into the document's type.</summary>
    /// <param name="typeName">The type's name.</param>
    /// <param name="where">Where in the text it went wrong, or empty.</param>
    /// <param name="message">The serializer's own words, escaped and bounded.</param>
    public static string WriteTypeCouldNotBeBuilt(string typeName, string where, string message) =>
        "'" + typeName + "' could not be built from this JSON" + where + ": " + message;

    /// <summary>What the audit records for an edit that could not be built into its type.</summary>
    /// <param name="typeName">The type's name.</param>
    /// <param name="where">Where in the text it went wrong, or empty.</param>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string WriteTypeCouldNotBeBuiltAudit(string typeName, string where, string exceptionType) =>
        "'" + typeName + "' could not be built from this JSON" + where + " (" + exceptionType + ").";

    /// <summary>The edit built nothing at all.</summary>
    /// <param name="typeName">The type's name.</param>
    public static string WriteEditBuiltNothing(string typeName) =>
        "The edit deserialized to nothing at all as '" + typeName + "'.";

    /// <summary>The document's type would not serialize back.</summary>
    /// <param name="typeName">The type's name.</param>
    /// <param name="message">The serializer's own words, escaped and bounded.</param>
    public static string WriteTypeCouldNotBeSerialized(string typeName, string message) =>
        "'" + typeName + "' could not be serialized back: " + message;

    /// <summary>What the audit records for a type that would not serialize back.</summary>
    /// <param name="typeName">The type's name.</param>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string WriteTypeCouldNotBeSerializedAudit(string typeName, string exceptionType) =>
        "'" + typeName + "' could not be serialized back (" + exceptionType + ").";

    /// <summary>The edit changes the document's id: Fisher would write another row.</summary>
    /// <param name="from">The document's own id, escaped and bounded.</param>
    /// <param name="to">The id the edit carries, escaped and bounded.</param>
    public static string WriteIdChanged(string from, string to) =>
        "The edit changes the document's id from '" + from + "' to '" + to + "'. Saving it would write the document under '" + to + "' - overwriting the document with that id, or creating one - and leave '" + from
        + "' as it is. Change the id back: Data Studio does not move a document to another id.";

    /// <summary>What the audit records for an edit that changes the id.</summary>
    public const string WriteIdChangedAudit = "The edit changes the document's id, so it was refused.";

    /// <summary>The note on a preview of a collection that keeps no version column.</summary>
    public static string WriteNoVersionColumn =>
        "This collection keeps no version column, so Fisher checks the save against a hash of the stored row instead: a change to the row since it was opened is still refused.";

    /// <summary>The note on a preview whose row has a version column Data Studio cannot read a version from.</summary>
    public static string WriteVersionUnreadable =>
        "This row's version cannot be read, so the save cannot be checked against a concurrent change and will be refused.";

    /// <summary>A save that would lose properties the document's type has no member for, not acknowledged.</summary>
    /// <param name="typeName">The type's name.</param>
    /// <param name="count">How many properties.</param>
    /// <param name="paths">The paths, sanitized.</param>
    public static string WriteWouldDrop(string typeName, int count, string paths) =>
        "Saving would drop " + count.ToString(CultureInfo.InvariantCulture) + " propert" + (count == 1 ? "y" : "ies") + " that '" + typeName + "' has no member for: " + paths + ". Nothing was saved.";

    /// <summary>A save that did not carry the version the editor was opened on.</summary>
    public static string WriteNoVersionOnTheEdit =>
        "This edit did not carry the document's version, so it could not be checked against a concurrent change. Reopen the document and apply the edit again.";

    /// <summary>The row was deleted between the editor opening and the save.</summary>
    public static string WriteDeletedWhileOpen =>
        "The document was deleted while it was open, so there was nothing to save over.";

    /// <summary>A document that is soft-deleted, which an edit does not bring back.</summary>
    public static string WriteDocumentIsDeleted =>
        "The document is soft-deleted, and saving over it would bring it back with the edit. Undelete it first, or leave it.";

    /// <summary>Fisher refused the request itself (an unknown type, an id that disagrees, JSON its serializer rejects).</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    /// <param name="message">Fisher's own words, escaped and bounded.</param>
    public static string WriteRefusedByTheStore(string exceptionType, string message) =>
        "Fisher refused the write (" + exceptionType + "): " + message + " Nothing was written.";

    /// <summary>What the audit records for a write Fisher refused.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string WriteRefusedByTheStoreAudit(string exceptionType) =>
        "Fisher refused the write (" + exceptionType + ").";

    /// <summary>An undelete of a collection that deletes for good.</summary>
    /// <param name="alias">The alias, escaped and bounded.</param>
    public static string WriteNotSoftDeleted(string alias) =>
        "'" + alias + "' is not soft-deleted, so a deleted document of this type is gone and there is nothing to bring back.";

    /// <summary>An undelete of a document that is not deleted.</summary>
    public static string WriteNotDeleted => "The document was not deleted; nothing was changed.";

    /// <summary>A delete of a document that is already soft-deleted.</summary>
    public static string WriteAlreadyDeleted => "The document is already soft-deleted; nothing was changed.";

    /// <summary>Fisher's undelete answered that the collection cannot do it.</summary>
    /// <param name="alias">The alias, escaped and bounded.</param>
    public static string WriteUndeleteNotSupported(string alias) =>
        "Fisher cannot undelete a document of '" + alias + "'. Nothing was changed.";

    /// <summary>The row moved between Data Studio's read and Fisher's write, so Fisher's own check refused.</summary>
    public static string WriteMovedUnderTheWrite =>
        "The document changed while the write was being made, so Fisher refused it. Nothing was changed; reload the document.";

    /// <summary>More ids than one bulk delete takes.</summary>
    /// <param name="count">How many ids.</param>
    /// <param name="max">The limit.</param>
    public static string WriteBulkTooMany(int count, int max) =>
        count.ToString(CultureInfo.InvariantCulture) + " documents is more than the " + max.ToString(CultureInfo.InvariantCulture) + " this screen will delete at once. Narrow the selection, or use a migration.";

    /// <summary>An id of a bulk delete that was not attempted because an earlier one failed.</summary>
    public static string WriteBulkNotAttempted =>
        "Not attempted: an earlier document of this selection could not be deleted. Fisher deletes one document at a time, so the ones before it are deleted.";

    /// <summary>A document a projection writes: an edit would be overwritten by the projection's next event, and a revision it keeps would move off its stream's version.</summary>
    /// <param name="id">The document's id, escaped and bounded.</param>
    public static string WriteProjectionOwned(string id) =>
        "The document '" + id + "' is written by a projection from the events it reads: the projection rewrites it at the next event that touches it, and a revision it keeps as its stream's version would be moved off it. Change the events, or rebuild the projection.";

    /// <summary>The note on a document a projection writes.</summary>
    /// <param name="id">The document's id, as the page shows it.</param>
    public static string ProjectionOwnedNote(string id) =>
        "The document '" + id + "' is written by a projection from the events it reads: the studio does not edit it.";

    /// <summary>The stem of the note a cancelled bulk delete leaves in the audit entry.</summary>
    public const string WriteBulkCancelledStem = "Cancelled after ";

    /// <summary>What the audit entry of a bulk delete says when it was cancelled part of the way: the deletes already made stay made.</summary>
    /// <param name="deleted">How many documents were deleted before it stopped.</param>
    public static string WriteBulkCancelled(int deleted) =>
        WriteBulkCancelledStem + deleted.ToString(CultureInfo.InvariantCulture) + " deleted; Fisher commits each document on its own, so those stay deleted.";

    /// <summary>An id of a cancelled bulk delete that was not started.</summary>
    public static string WriteBulkNotAttemptedCancelled =>
        "Not attempted: the delete was cancelled before it reached this document.";

    /// <summary>The id a bulk delete was cancelled in the middle of.</summary>
    public static string WriteBulkCancelledInFlight =>
        "The delete was cancelled while this document was being deleted, so it is not known whether it went: look at the document.";

    /// <summary>An id of a bulk delete that Fisher failed on.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string WriteBulkFailed(string exceptionType) =>
        "The delete failed (" + exceptionType + "); this document was not deleted.";

    /// <summary>The store does not offer the writes Data Studio makes through it.</summary>
    /// <param name="storeKey">The store's key.</param>
    public static string WriteStoreHasNoWriter(string storeKey) =>
        "Fisher store '" + storeKey + "' does not offer the writes Data Studio makes through it. Nothing was written.";

    /// <summary>The note a bulk delete's audit entry ends with: it is not one transaction.</summary>
    public static string WriteBulkNotAtomic =>
        "Fisher deletes one document at a time, so each id has its own outcome.";
}
