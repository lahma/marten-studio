namespace DataStudio.Firebird.Services.Firebird;

/// <summary>The pages of Firebird's documentation the storage page links to.</summary>
internal static class FirebirdDocs
{
    private const string Gfix = "https://firebirdsql.org/file/documentation/html/en/firebirddocs/gfix/firebird-gfix.html";
    private const string LanguageReference = "https://firebirdsql.org/file/documentation/html/en/refdocs/fblangref50/firebird-50-language-reference.html";

    /// <summary>The statistics utility, <c>gstat</c>.</summary>
    public const string Gstat = "https://firebirdsql.org/file/documentation/html/en/firebirddocs/gstat/firebird-gstat.html";

    /// <summary>The page size, set when a database is created.</summary>
    public const string PageSize = LanguageReference + "#fblangref50-ddl-db-create";

    /// <summary>The page cache.</summary>
    public const string Buffers = Gfix + "#gfix-buffers";

    /// <summary>The sweep.</summary>
    public const string Sweep = Gfix + "#gfix-housekeeping-sweep";

    /// <summary>Forced writes.</summary>
    public const string ForcedWrites = Gfix + "#gfix-sync";

    /// <summary>The reserved space.</summary>
    public const string Reserve = Gfix + "#gfix-pagespace";

    /// <summary>Changing a database: linger and encryption.</summary>
    public const string AlterDatabase = LanguageReference + "#fblangref50-ddl-db-alter";

    /// <summary>The physical backup's lock.</summary>
    public const string Nbackup = "https://firebirdsql.org/file/documentation/html/en/firebirddocs/nbackup/firebird-nbackup.html#nbackup-lock-unlock";

    /// <summary>Changing a table, which makes a new record format.</summary>
    public const string AlterTable = LanguageReference + "#fblangref50-ddl-tbl-alter";

    /// <summary>Recomputing an index's selectivity.</summary>
    public const string SetStatistics = LanguageReference + "#fblangref50-ddl-idx-setsttstcs";
}
