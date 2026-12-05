using DataStudio.Database.Services.Query;
using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Postgres.Services.Query;

/// <summary>Adapts <see cref="ReadOnlySqlGuard" />'s answer to the kit's neutral one: the guard is the Postgres engine's, the refusal is the editor's.</summary>
internal static class SqlGuardAdapter
{
    /// <summary>The guard's answer as the kit's. A statement that is an <c>EXPLAIN</c> already is flagged, for an Explain button to refuse.</summary>
    public static ConsoleGuardResult ToConsole(this SqlGuardResult result)
    {
        return new ConsoleGuardResult(
            result.Allowed,
            result.Reason.ToString(),
            result.Message,
            result.Token,
            result.Position,
            result.Allowed && string.Equals(result.Token, "explain", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The guard's refusal as the value the editor can point at; the reason keeps the guard's own name for it.</summary>
    public static SqlRejection ToRejection(this SqlGuardResult result) => SqlRejection.From(result.ToConsole());
}
