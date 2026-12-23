using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;

namespace DataStudio.Sqlite.Services.Health;

/// <summary>What a finding about a table's indexes says when the table is a store's, or may be.</summary>
/// <param name="Sentence">Why no statement is given, added to why the finding matters.</param>
/// <param name="Evidence">Whose the table is, as far as the classification knows.</param>
internal sealed record SqliteStoreTable(string Sentence, IReadOnlyList<HealthEvidence> Evidence);

/// <summary>
/// Whether a store owns a table, asked of the classification the database browser uses (D27). A store sets the indexes of its tables from its options whenever it
/// applies its schema, so a statement that created or dropped one there would not last: L01 and L02 give none.
/// </summary>
/// <param name="declarations">Every registered store's declarations; a module with no store declares nothing.</param>
internal sealed class SqliteTableOwners(DatabaseDeclarations declarations)
{
    private const string StoreSentence =
        " The table is a store's, which sets its indexes from its options when it applies its schema, so no statement is given: change the indexes in the store's options.";

    private const string UnknownSentence =
        " Whether a store owns the table could not be read, so no statement is given: the indexes of a store's table are changed in the store's options.";

    /// <summary>What to say of <paramref name="table" />, or <see langword="null" /> when it is the application's own.</summary>
    /// <param name="table">A table of <c>main</c>.</param>
    public SqliteStoreTable? Of(string table)
    {
        ArgumentNullException.ThrowIfNull(table);

        // Fails closed, as the browser does: a table nobody could classify is not taken for the application's.
        if (!declarations.Succeeded)
        {
            return new SqliteStoreTable(UnknownSentence, []);
        }

        DatabaseObjectOwnership? ownership = declarations.Classifier.ClassifyRelation("main", table);

        return ownership is { IsStore: false }
            ? null
            : new SqliteStoreTable(StoreSentence, OwnedBy(ownership) is { } owner ? [new HealthEvidence("Owned by", owner)] : []);
    }

    private static string? OwnedBy(DatabaseObjectOwnership? ownership)
    {
        if (ownership?.StoreKey is not { } key)
        {
            return ownership?.RecognisedAs;
        }

        string store = "store \"" + key + "\"";

        return ownership.Owner switch
        {
            DatabaseObjectOwner.StoreDocument when ownership.Alias is { } alias => store + ", document type \"" + alias + "\"",
            DatabaseObjectOwner.StoreEventStore => store + ", its event tables",
            DatabaseObjectOwner.StoreProjectionOrExtended => store + ", a table it declares for the application's data",
            _ => store,
        };
    }
}
