using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Settings;

namespace DataStudio.Postgres.Services.Relationships;

/// <summary>
/// The read-only session the Postgres module's own reads for Relationships run in, and the command timeouts they run under: what the Marten module's node
/// source reads its own statements with, beside the kit's <c>RelationshipReads</c>.
/// </summary>
internal sealed class PostgresRelationshipSession
{
    private readonly IStudioSettings settings;

    /// <summary>Creates the session over the module's settings.</summary>
    /// <param name="settings">The module's settings.</param>
    public PostgresRelationshipSession(IStudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        this.settings = settings;
    }

    /// <summary>The command timeout a catalog estimate runs under: the studio's query timeout, at least a second.</summary>
    internal int CommandTimeoutSeconds => Math.Max(1, (int) settings.QueryTimeout.TotalSeconds);

    /// <summary>
    /// A little past the server-side <c>statement_timeout</c>, which is what should fire: it produces 57014 with a
    /// message, where a client-side timeout only breaks the connection.
    /// </summary>
    internal int SessionCommandTimeoutSeconds => (int) Math.Ceiling(settings.QueryTimeout.TotalSeconds) + 5;

    /// <summary>
    /// The read-only session every read of an object Marten does not own runs in: read-only transaction,
    /// <c>statement_timeout</c> from the studio's query timeout, a short <c>lock_timeout</c>, and <c>SqlConsoleRole</c>
    /// when one is set.
    /// </summary>
    internal ReadOnlySqlSession Session() =>
        new(new ReadOnlySqlOptions
        {
            StatementTimeout = settings.QueryTimeout,
            Role = settings.SqlConsoleRole,
        });
}
