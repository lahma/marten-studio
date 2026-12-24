using System.Globalization;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>
/// The statement the monitoring page hands to a person who may end another connection: text to copy, built here with the connection's id as a number, and never run by
/// the studio (the module's one statement that changes anything is the reader's stop of its own statements).
/// </summary>
internal static class FirebirdSessionHandOver
{
    /// <summary><c>DELETE FROM MON$ATTACHMENTS WHERE MON$ATTACHMENT_ID = 42</c></summary>
    /// <param name="connectionId">The connection's id.</param>
    public static string End(long connectionId) =>
        "DELETE FROM MON$ATTACHMENTS WHERE MON$ATTACHMENT_ID = " + connectionId.ToString(CultureInfo.InvariantCulture);
}
