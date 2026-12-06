using DataStudio.Sqlite.Internal.Sql;

namespace DataStudio.Fisher.Services.Schema;

/// <summary>What the check found of one database file against this host's Fisher options.</summary>
internal enum FisherSchemaStatus
{
    /// <summary>The file has every object this host's options declare, as declared.</summary>
    Matches,

    /// <summary>At least one declared object is missing from the file or differs from it.</summary>
    Differs,

    /// <summary>The file does not exist. Nothing was opened, and Data Studio never creates one.</summary>
    NotCreated,

    /// <summary>The file could not be read this time: the check says why in its notice.</summary>
    Unreadable,
}

/// <summary>One declared object that is not as the file has it.</summary>
/// <param name="Name">The object's name.</param>
/// <param name="Kind">What it is: a table, an index, ...</param>
/// <param name="Difference">The difference in words: missing, or differs.</param>
internal sealed record FisherSchemaObject(string Name, string Kind, string Difference);

/// <summary>What the check read of the file itself, on the studio's own read-only connection.</summary>
/// <param name="FileName">The file's name without its directory.</param>
/// <param name="SizeBytes">Its size on disk, or <see langword="null" /> when the file is not there.</param>
/// <param name="Connection">What the file said of itself (its journal mode, <c>user_version</c> and <c>application_id</c>, the library's version), or <see langword="null" /> when it was not read.</param>
/// <param name="RuntimeTenant">The id of the runtime tenant whose file this is, when the store's tenants come from a source and an apply registers the tenant (D-5); <see langword="null" /> otherwise.</param>
/// <param name="ConfirmationPhrase">What the visitor types to apply this file: its name and the store and database it belongs to, which the service compares again.</param>
internal sealed record FisherSchemaFileFacts(string FileName, long? SizeBytes, SqliteConnectionFacts? Connection, string? RuntimeTenant = null, string ConfirmationPhrase = "");

/// <summary>What this host's Fisher options say, read from the store's configuration and nothing else.</summary>
/// <param name="FisherVersion">The Fisher version the host runs.</param>
/// <param name="StoreName">The store's name.</param>
/// <param name="DatabaseSchemaName">The store's <c>DatabaseSchemaName</c>, the prefix of its table names.</param>
/// <param name="AutoCreate">The store's <c>AutoCreateSchemaObjects</c>.</param>
internal sealed record FisherSchemaHostFacts(string FisherVersion, string StoreName, string DatabaseSchemaName, string AutoCreate);

/// <summary>The result of the check: this file against this host's Fisher options.</summary>
/// <param name="Refusal">The sentence for a scope the policy refused or a store that is not there, or <see langword="null" />.</param>
/// <param name="Status">What the check found.</param>
/// <param name="File">What the file said of itself, when it was read.</param>
/// <param name="Host">What the host's options declare, when the store was built.</param>
/// <param name="Examined">How many declared objects were compared.</param>
/// <param name="Differences">The declared objects that are not as the file has them.</param>
/// <param name="Notice">Why the check could not complete, or a note about it.</param>
internal sealed record FisherSchemaCheck(
    string? Refusal,
    FisherSchemaStatus Status,
    FisherSchemaFileFacts? File,
    FisherSchemaHostFacts? Host,
    int Examined,
    IReadOnlyList<FisherSchemaObject> Differences,
    string? Notice)
{
    /// <summary>A check of nothing: the scope was refused or the store is not there.</summary>
    public static FisherSchemaCheck Refused(string reason) => new(reason, FisherSchemaStatus.Unreadable, null, null, 0, [], null);
}

/// <summary>The SQL Fisher's own migration would run, rendered and never applied.</summary>
/// <param name="Refusal">The sentence for a scope the policy refused or a store that is not there, or <see langword="null" />.</param>
/// <param name="Sql">The script, or empty.</param>
/// <param name="ObjectCount">How many declared objects it touches.</param>
/// <param name="Differences">The objects it touches.</param>
/// <param name="Notice">Why nothing could be rendered, or a note about it.</param>
internal sealed record FisherSchemaPreview(
    string? Refusal,
    string Sql,
    int ObjectCount,
    IReadOnlyList<FisherSchemaObject> Differences,
    string? Notice)
{
    /// <summary>Nothing rendered and nothing to say.</summary>
    public static FisherSchemaPreview None { get; } = new(null, string.Empty, 0, [], null);

    /// <summary>Whether there is a script to read.</summary>
    public bool HasSql => Sql.Length > 0;

    /// <summary>A preview of nothing: the scope was refused or the store is not there.</summary>
    public static FisherSchemaPreview Refused(string reason) => new(reason, string.Empty, 0, [], null);
}

/// <summary>What an apply did.</summary>
/// <param name="Succeeded">Whether Fisher applied the changes.</param>
/// <param name="Difference">What Weasel reported, or <c>Invalid</c> for a failure.</param>
/// <param name="ObjectCount">How many declared objects the script touched.</param>
/// <param name="Message">The sentence the page shows.</param>
internal sealed record FisherSchemaApplyResult(bool Succeeded, string Difference, int ObjectCount, string Message);
