using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Services.Database;

using Marten.Schema;
using Marten.Schema.Identity;

namespace DataStudio.Marten.Services;

/// <summary>
/// What a store's configuration says of a column's type that the catalog cannot: how Marten fills a document table's id, and that a
/// duplicated field declared <c>varchar</c> or <c>decimal</c> carries no size. Pure functions of <c>StoreOptions</c>; no connection, no row.
/// </summary>
internal static class MartenColumnTypes
{
    /// <summary>
    /// How Marten fills a document type's <c>Guid</c> id: <c>sequential</c> under <see cref="SequentialGuidIdGeneration" />, <c>v4</c> under
    /// <see cref="GuidIdGeneration" />, and nothing for any other id type or strategy (a strong-typed id's <c>IdType</c> is its wrapper).
    /// </summary>
    /// <param name="documentType">The document type, or <see langword="null" />.</param>
    /// <returns>The note, or <see langword="null" /> where the configuration does not say.</returns>
    public static ColumnTypeNote? IdNote(IDocumentType? documentType)
    {
        if (documentType is null || documentType.IdType != typeof(Guid))
        {
            return null;
        }

        return documentType.IdStrategy switch
        {
            SequentialGuidIdGeneration => new ColumnTypeNote(MartenColumnTypeText.SequentialIdLabel, MartenColumnTypeText.SequentialIdTitle),
            GuidIdGeneration => new ColumnTypeNote(MartenColumnTypeText.RandomIdLabel, MartenColumnTypeText.RandomIdTitle),
            _ => null,
        };
    }

    /// <summary>The note for a duplicated field's declared Postgres type: <c>varchar</c> and <c>decimal</c> (or their arrays) with no size.</summary>
    /// <param name="pgType">The type as <c>DuplicatedField.PgType</c> spells it.</param>
    /// <returns>The note, or <see langword="null" /> for any other type, a declared size included.</returns>
    public static ColumnTypeNote? DeclaredTypeNote(string? pgType)
    {
        if (string.IsNullOrWhiteSpace(pgType))
        {
            return null;
        }

        return pgType.Trim().ToLowerInvariant() switch
        {
            "varchar" or "character varying" => new ColumnTypeNote(PostgresTypeWords.AnyLengthLabel, PostgresTypeWords.AnyLengthTitle),
            "varchar[]" or "character varying[]" => new ColumnTypeNote(PostgresTypeWords.AnyLengthLabel, PostgresTypeWords.AnyLengthElementsTitle),
            "decimal" or "numeric" => new ColumnTypeNote(PostgresTypeWords.AnyPrecisionLabel, PostgresTypeWords.AnyPrecisionTitle),
            "decimal[]" or "numeric[]" => new ColumnTypeNote(PostgresTypeWords.AnyPrecisionLabel, PostgresTypeWords.AnyPrecisionElementsTitle),
            _ => null,
        };
    }
}
