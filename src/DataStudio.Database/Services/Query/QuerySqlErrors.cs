namespace DataStudio.Database.Services.Query;

/// <summary>
/// The one-line summary of an engine's error that the audit ring and the toast show. The sentence a module puts above its engine's own message
/// is the module's (<see cref="IDatabaseConsoleEngine.DescribeError" />): the kit knows no engine's error codes.
/// </summary>
internal static class QuerySqlErrors
{
    /// <summary>
    /// The one-line summary that goes into the audit ring and the toast: the error's code and the engine's message.
    /// </summary>
    public static string Summarize(SqlError error)
    {
        ArgumentNullException.ThrowIfNull(error);

        return error.SqlState + ": " + error.MessageText;
    }
}
