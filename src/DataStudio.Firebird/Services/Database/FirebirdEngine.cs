using System.Globalization;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Database;

/// <summary>
/// What Firebird says about itself to the database kit's services (<see cref="IDatabaseEngine" />): how its exceptions read - by SQLSTATE, never by its own message, which can
/// carry a path or a name no gate has masked - what an identifier it can quote is, and how a row with no key is told from the others: by its <c>rdb$db_key</c>.
/// </summary>
/// <remarks>
/// Registered by the Firebird module's registration, with its catalog source and its row source: one per process (D51). There is no reading role that the module sets
/// (<see cref="ReadIdentity" /> is empty), so no sentence names one.
/// </remarks>
internal sealed class FirebirdEngine : IDatabaseEngine
{
    private const int InputOutput = 335544344; // isc_io_error
    private const int ShutDown = 335544528; // isc_shutdown

    /// <summary>The server cannot be reached, or the database cannot be opened.</summary>
    private static readonly HashSet<int> Unreachable =
    [
        InputOutput,
        ShutDown,
        335544721, // isc_network_error
        335544722, // isc_net_connect_err
        335544375, // isc_unavailable
        335544421, // isc_connect_reject
        335544726, // isc_net_read_err
        335544727, // isc_net_write_err
        335544741, // isc_lost_db_connection
    ];

    /// <summary>The one instance: it holds no state.</summary>
    public static FirebirdEngine Instance { get; } = new();

    /// <summary>Whether the server's error code says that it cannot be reached, or cannot open the database.</summary>
    /// <param name="errorCode">The code.</param>
    public static bool IsUnreachable(int errorCode) => Unreachable.Contains(errorCode);

    /// <summary>What a page says of a code that <see cref="IsUnreachable" /> holds for.</summary>
    /// <param name="errorCode">The code.</param>
    public static string UnreachableWords(int errorCode) => errorCode switch
    {
        InputOutput => FirebirdWords.DatabaseNotOpened,
        ShutDown => FirebirdWords.DatabaseShutDown,
        _ => FirebirdWords.ReadConnectionLost,
    };

    /// <inheritdoc />
    public string ReadIdentity => string.Empty;

    /// <inheritdoc />
    public string LocatorName => "rdb$db_key";

    /// <inheritdoc />
    public bool IsSystemSchema(string schema) => false;

    /// <inheritdoc />
    public bool IsQuotable(string? name) => name is not null && FirebirdSqlText.Quote(name) is not null;

    /// <inheritdoc />
    public bool IsCatalogFailure(Exception exception) =>
        exception is FbException or InvalidOperationException or TimeoutException or NotSupportedException
        && exception is not OperationCanceledException;

    /// <inheritdoc />
    public string DescribeCatalogFailure(Exception exception, IReadOnlySet<string>? withheldSchemas) => StudioHostFailure.Words(exception, FirebirdText.Instance);

    /// <inheritdoc />
    public string? DescribeEngineFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is FbException ? StudioHostFailure.Words(exception, FirebirdText.Instance) : null;
    }

    /// <inheritdoc />
    public string? RedactMessage(string? message, IReadOnlySet<string> withheldSchemas)
    {
        ArgumentNullException.ThrowIfNull(withheldSchemas);

        return string.IsNullOrEmpty(message) || withheldSchemas.Count == 0 ? message : WithheldNames.RedactText(message, withheldSchemas) ?? message;
    }

    /// <inheritdoc />
    public DatabaseEngineFailureInfo ClassifyScopeFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is FbException firebird
            ? Unreachable.Contains(firebird.ErrorCode)
                ? new DatabaseEngineFailureInfo(DatabaseEngineFailure.Unreachable, string.Empty)
                : new DatabaseEngineFailureInfo(DatabaseEngineFailure.Refused, firebird.SQLSTATE ?? firebird.ErrorCode.ToString(CultureInfo.InvariantCulture))
            : DatabaseEngineFailureInfo.Other;
    }

    /// <inheritdoc />
    public bool IsKeyValue(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        // An empty string is a key: a CHAR or VARCHAR column may hold one.
        return !key.Contains('\0', StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public KeyPresentation PresentKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        return new KeyPresentation(key, false);
    }

    /// <summary>
    /// A row is titled with what its key's cell shows where the key says it another way: a zoned time's names it at UTC, so that it is one instant, and a UUID's is its bytes.
    /// </summary>
    public string? KeyShownAs(string key, SqlCell cell)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(cell);

        return cell switch
        {
            { IsTruncated: true } => null,
            { Kind: SqlCellKind.Uuid } when FirebirdValues.TryHex(key, out byte[] bytes) && bytes.Length == 16 => FirebirdValues.UuidText(new Guid(bytes, bigEndian: true)),
            { Kind: SqlCellKind.Timestamp } when key.EndsWith(" UTC", StringComparison.Ordinal) => cell.Text,
            _ => null,
        };
    }

    /// <inheritdoc />
    public string? KeyFromCell(SqlCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);

        // A binary value's cell shows its first bytes and its length, never the value; a UUID's and a floating number's carry the form a key is read in.
        return cell.Kind is SqlCellKind.Null or SqlCellKind.Binary or SqlCellKind.Array ? null : cell.Exact ?? cell.Text;
    }

    /// <inheritdoc />
    public string FailureTitle(TableRowError error, bool rowSecurity)
    {
        ArgumentNullException.ThrowIfNull(error);

        return FirebirdWords.FailureTitleOther;
    }

    /// <inheritdoc />
    /// <remarks>
    /// A table has a record key to walk by, and it names no row: a new record can take a deleted one's, so it is in no link, address or audit entry. A view's is not walked.
    /// </remarks>
    public RowLocator? LocatorFor(CatalogRelation relation)
    {
        ArgumentNullException.ThrowIfNull(relation);

        return relation.Kind == DatabaseObjectKind.Table
            ? new RowLocator(LocatorName, Stable: false, FirebirdWords.LocatorNote, OpensRows: false, NamesRows: false)
            : null;
    }
}
