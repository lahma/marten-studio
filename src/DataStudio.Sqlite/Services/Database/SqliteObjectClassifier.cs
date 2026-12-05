using DataStudio.Database.Services.Database;

namespace DataStudio.Sqlite.Services.Database;

/// <summary>
/// The SQLite module's <see cref="IDatabaseObjectClassifier" />: a SQLite database has no store, so every object is somebody else's - the application's own - and none is
/// hidden. No naming rule applies (a table called <c>mt_doc</c> is a table), and nothing is declared.
/// </summary>
internal sealed class SqliteObjectClassifier : IDatabaseObjectClassifier
{
    private static readonly DatabaseObjectOwnership Other = new(DatabaseObjectOwner.Other);

    /// <summary>The one instance: it holds no state.</summary>
    public static SqliteObjectClassifier Instance { get; } = new();

    /// <inheritdoc />
    public IReadOnlyList<StoreDeclarations> Stores => [];

    /// <inheritdoc />
    public IReadOnlyCollection<string> HiddenTables => [];

    /// <inheritdoc />
    public bool MayHideDocumentTypes => false;

    /// <inheritdoc />
    public bool IsHiddenTable(string schema, string name) => false;

    /// <inheritdoc />
    public bool IsUndeclaredDocumentTable(string schema, string name) => false;

    /// <inheritdoc />
    public bool DeclaresDocumentTableNamed(string name) => false;

    /// <inheritdoc />
    public DatabaseObjectOwnership? ClassifyRelation(string schema, string name) => Other;

    /// <inheritdoc />
    public bool IsHiddenRoutine(string schema, string name) => false;

    /// <inheritdoc />
    public IReadOnlyList<string> HiddenTablesAndRoutines() => [];

    /// <inheritdoc />
    public bool MentionsHiddenTable(string? text) => false;

    /// <inheritdoc />
    public DatabaseObjectOwnership? ClassifyRoutine(string schema, string name) => Other;

    /// <inheritdoc />
    public DatabaseObjectOwnership? ClassifySequence(string schema, string name, string? ownerSchema, string? ownerTable) => Other;

    /// <inheritdoc />
    public DatabaseObjectOwnership? ClassifyTrigger(string schema, string table, string name) => Other;

    /// <inheritdoc />
    public DatabaseObjectOwnership ClassifyType(string schema, string name) => Other;

    /// <inheritdoc />
    public bool IsPerTenantEventSequence(string name) => false;

    /// <inheritdoc />
    public bool IsEventSequence(string name) => false;
}
