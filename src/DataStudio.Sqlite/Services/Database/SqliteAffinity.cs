using DataStudio.Database.Services.Database;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Services.Database;

/// <summary>The affinity SQLite gives a column from its declared type (datatype3, section 3.1).</summary>
internal enum SqliteColumnAffinity
{
    /// <summary>The declared type contains <c>INT</c>.</summary>
    Integer,

    /// <summary>The declared type contains <c>CHAR</c>, <c>CLOB</c> or <c>TEXT</c>.</summary>
    Text,

    /// <summary>The declared type contains <c>BLOB</c>, or there is none.</summary>
    Blob,

    /// <summary>The declared type contains <c>REAL</c>, <c>FLOA</c> or <c>DOUB</c>.</summary>
    Real,

    /// <summary>The declared type contains none of the above.</summary>
    Numeric,
}

/// <summary>
/// SQLite's five rules that turn a column's declared type into an affinity, and the note the browser badges where the declared type does not name it. In an ordinary table the declared
/// type decides nothing else: no length or precision it names is enforced.
/// </summary>
internal static class SqliteAffinity
{
    /// <summary>The declared types whose own name says the affinity they give.</summary>
    private static readonly string[] Named = ["INT", "INTEGER", "TEXT", "REAL", "BLOB", "NUMERIC"];

    /// <summary>The affinity of a column declared as <paramref name="declaredType" />, by SQLite's rules, in their order.</summary>
    /// <param name="declaredType">The declared type as written, or <see langword="null" /> or empty when the column has none.</param>
    public static SqliteColumnAffinity Of(string? declaredType)
    {
        if (string.IsNullOrWhiteSpace(declaredType))
        {
            return SqliteColumnAffinity.Blob;
        }

        if (Has(declaredType, "INT"))
        {
            return SqliteColumnAffinity.Integer;
        }

        if (Has(declaredType, "CHAR") || Has(declaredType, "CLOB") || Has(declaredType, "TEXT"))
        {
            return SqliteColumnAffinity.Text;
        }

        if (Has(declaredType, "BLOB"))
        {
            return SqliteColumnAffinity.Blob;
        }

        if (Has(declaredType, "REAL") || Has(declaredType, "FLOA") || Has(declaredType, "DOUB"))
        {
            return SqliteColumnAffinity.Real;
        }

        return SqliteColumnAffinity.Numeric;
    }

    /// <summary>The note to badge on a column declared as <paramref name="declaredType" />, or <see langword="null" /> when that type is one of SQLite's own names, which already says its affinity.</summary>
    /// <param name="declaredType">The declared type as written, or <see langword="null" /> or empty when the column has none.</param>
    public static ColumnTypeNote? Note(string? declaredType)
    {
        if (declaredType is not null && Array.Exists(Named, x => string.Equals(x, declaredType.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        SqliteColumnAffinity affinity = Of(declaredType);

        return new ColumnTypeNote(SqliteWords.AffinityLabel(affinity), SqliteWords.AffinityTitle(affinity));
    }

    private static bool Has(string declaredType, string word) => declaredType.Contains(word, StringComparison.OrdinalIgnoreCase);
}
