using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Sources;

namespace DataStudio.Sqlite.Tests.Support;

/// <summary>
/// A declarations source for a database a store module owns tables in: the classifier hides one table (<c>o</c>) from the studio, as a store hides a document type's, and says a text names
/// it when it spells <c>REFERENCES o</c>. What a module that sets <c>TablesHaveDefinitions</c> over such a database must never print.
/// </summary>
internal sealed class HidingDeclarations : IDatabaseDeclarationsSource
{
    private static readonly DatabaseDeclarations Declared = new(new HidingClassifier(), ["main"], null);

    public DatabaseDeclarations Read(ResolvedSource resolved) => Declared;

    public DatabaseDeclarations Read(IStudioSource source) => Declared;

    public DatabaseDeclarations ReadUncached(ResolvedSource resolved) => Declared;

    public Task<IReadOnlyDictionary<string, DatabaseStoreAccess>> OtherSourcesAsync(
        ResolvedSource resolved,
        IDatabaseObjectClassifier classifier,
        bool capabilityEnabled,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, DatabaseStoreAccess>>(new Dictionary<string, DatabaseStoreAccess>());

    private sealed class HidingClassifier : IDatabaseObjectClassifier
    {
        private static readonly DatabaseObjectOwnership Other = new(DatabaseObjectOwner.Other);

        public IReadOnlyList<StoreDeclarations> Stores => [];

        public IReadOnlyCollection<string> HiddenTables => ["main.o"];

        public bool MayHideDocumentTypes => true;

        public bool IsHiddenTable(string schema, string name) => name == "o";

        public bool IsUndeclaredDocumentTable(string schema, string name) => false;

        public bool DeclaresDocumentTableNamed(string name) => false;

        public DatabaseObjectOwnership? ClassifyRelation(string schema, string name) => name == "o" ? null : Other;

        public bool IsHiddenRoutine(string schema, string name) => false;

        public IReadOnlyList<string> HiddenTablesAndRoutines() => ["main.o"];

        public bool MentionsHiddenTable(string? text) => text is not null && text.Contains("REFERENCES o ", StringComparison.OrdinalIgnoreCase);

        public DatabaseObjectOwnership? ClassifyRoutine(string schema, string name) => Other;

        public DatabaseObjectOwnership? ClassifySequence(string schema, string name, string? ownerSchema, string? ownerTable) => Other;

        public DatabaseObjectOwnership? ClassifyTrigger(string schema, string table, string name) => Other;

        public DatabaseObjectOwnership ClassifyType(string schema, string name) => Other;

        public bool IsPerTenantEventSequence(string name) => false;

        public bool IsEventSequence(string name) => false;
    }
}
