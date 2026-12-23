namespace DataStudio.Database.Services.Database;

/// <summary>
/// The <see cref="IDatabaseObjectClassifier" /> of a database with no store: every object is somebody else's - the application's own - and none is hidden. No naming rule applies,
/// and nothing is declared.
/// </summary>
/// <remarks>
/// For a module whose sources declare no store. A module whose objects a store may own answers the classification itself (D27).
/// </remarks>
internal sealed class NoStoreObjectClassifier : IDatabaseObjectClassifier
{
    private static readonly DatabaseObjectOwnership Other = new(DatabaseObjectOwner.Other);

    /// <summary>The one instance: it holds no state.</summary>
    public static NoStoreObjectClassifier Instance { get; } = new();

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
