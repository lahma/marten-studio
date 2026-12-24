using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Services.Database;

/// <summary>
/// What a row read's failure is to a page: one sentence of the module's by the server's error code, the SQLSTATE, and the server's own words, which the page shows only as
/// far as the kit's withheld names leave them.
/// </summary>
internal static class FirebirdRowErrors
{
    // The server's error codes (iberror.h).
    private const int ArithmeticOrTruncation = 335544321;
    private const int ConversionError = 335544334;
    private const int NoPrivilege = 335544352;
    private const int UnknownColumn = 335544578;
    private const int UnknownRelation = 335544580;

    /// <summary>Whether <paramref name="exception" /> is a failure of a read, said on the page rather than thrown.</summary>
    /// <param name="exception">The failure.</param>
    public static bool IsReadFailure(Exception exception) =>
        exception is FbException or InvalidOperationException or TimeoutException or InvalidCastException or FormatException or OverflowException or NotSupportedException
        && exception is not OperationCanceledException;

    /// <summary>The failure as the page's error.</summary>
    /// <param name="exception">The failure.</param>
    public static TableRowError Describe(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            // The reader's own sentences: the time limit, a database trigger that could not run, a database that did not open, a statement the server ended.
            StudioSourceTimeoutException or FirebirdModuleException => new TableRowError(string.Empty, exception.Message, null),
            FbException firebird => new TableRowError(firebird.SQLSTATE ?? string.Empty, Sentence(firebird), firebird.Message),
            FormatException or InvalidCastException or OverflowException => new TableRowError(string.Empty, FirebirdWords.ReadValueNotOfType, null),
            TimeoutException => new TableRowError(string.Empty, FirebirdWords.ReadConnectionLost, null),
            _ => new TableRowError(string.Empty, FirebirdWords.ReadFailed, null),
        };
    }

    /// <summary>Whether the failure is one the module knows the reason of, so that it is logged as expected.</summary>
    /// <param name="error">The failure as <see cref="Describe" /> said it.</param>
    public static bool IsExpected(TableRowError error)
    {
        ArgumentNullException.ThrowIfNull(error);

        return error.Sentence != FirebirdWords.ReadRefused && error.Sentence != FirebirdWords.ReadFailed;
    }

    private static string Sentence(FbException exception)
    {
        HashSet<int> codes = [exception.ErrorCode, .. exception.Errors.Select(static x => x.Number)];

        if (codes.Contains(UnknownRelation))
        {
            return FirebirdWords.ReadNoSuchRelation;
        }

        if (codes.Contains(UnknownColumn))
        {
            return FirebirdWords.ReadNoSuchColumn;
        }

        if (codes.Contains(NoPrivilege))
        {
            return FirebirdWords.ReadNoPrivilege;
        }

        if (codes.Contains(ConversionError) || codes.Contains(ArithmeticOrTruncation))
        {
            return FirebirdWords.ReadValueNotOfType;
        }

        return FirebirdEngine.IsUnreachable(exception.ErrorCode) ? FirebirdEngine.UnreachableWords(exception.ErrorCode) : FirebirdWords.ReadRefused;
    }
}
