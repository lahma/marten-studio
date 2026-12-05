
namespace DataStudio.StoreKit.Services.Documents;

/// <summary>
/// The Postgres type of a document table's <c>id</c> column, which is what decides the CLR type of every
/// id parameter the studio binds.
/// </summary>
/// <remarks>
/// Deliberately the <em>column</em> type and not <c>IDocumentType.IdType</c>: a strong-typed id, an
/// <c>UseIdentityKey</c> mapping or an F# discriminated union all present a CLR type Marten wraps, while
/// the column underneath is still one of five things. <c>FromUdtName</c>
/// reads it from <c>information_schema.columns</c> (see <c>ColumnCatalog</c>);
/// <c>FromClrType</c> is the offline guess used before a connection exists.
/// </remarks>
internal enum DocumentIdColumnType
{
    /// <summary>Not known, or not one of the four Marten supports — bound as an untyped literal.</summary>
    Unknown,

    /// <summary><c>uuid</c> — bound as <see cref="Guid"/>.</summary>
    Uuid,

    /// <summary><c>int4</c> — bound as <see cref="int"/>.</summary>
    Int4,

    /// <summary><c>int8</c> — bound as <see cref="long"/>.</summary>
    Int8,

    /// <summary><c>text</c> — bound as <see cref="string"/>.</summary>
    Text,

    /// <summary><c>varchar</c> — bound as <see cref="string"/>.</summary>
    Varchar,
}

/// <summary>
/// One of Marten's optional metadata columns, named the way <c>DocumentMetadataCollection</c> names it.
/// </summary>
/// <remarks>
/// Every one of these is optional (AGENTS.md hard rule 10): a store configured with
/// <c>DisableInformationalFields()</c> has no <c>mt_last_modified</c> at all, so the enum says which
/// columns <em>could</em> exist and <c>MetadataColumns</c> says which ones do.
/// </remarks>
internal enum DocumentMetadataColumn
{
    /// <summary><c>mt_deleted</c>.</summary>
    IsSoftDeleted,

    /// <summary><c>mt_deleted_at</c>.</summary>
    SoftDeletedAt,

    /// <summary><c>mt_version</c>, the Guid version used for optimistic concurrency.</summary>
    Version,

    /// <summary>The numeric revision, which Marten keeps in the same <c>mt_version</c> column.</summary>
    Revision,

    /// <summary><c>mt_last_modified</c>.</summary>
    LastModified,

    /// <summary><c>mt_created_at</c>.</summary>
    CreatedAt,

    /// <summary><c>tenant_id</c>.</summary>
    TenantId,

    /// <summary><c>mt_dotnet_type</c>.</summary>
    DotNetType,

    /// <summary><c>mt_doc_type</c>, present only for a hierarchy.</summary>
    DocumentType,

    /// <summary><c>causation_id</c>.</summary>
    CausationId,

    /// <summary><c>correlation_id</c>.</summary>
    CorrelationId,

    /// <summary><c>last_modified_by</c>.</summary>
    LastModifiedBy,

    /// <summary><c>headers</c>.</summary>
    Headers,
}
