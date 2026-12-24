using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Services.Settings;

using Npgsql;

namespace DataStudio.Postgres.Services.Database;

/// <summary>
/// What Postgres says about itself to the database kit's services (<see cref="IDatabaseEngine" />): how its exceptions read, which schemas are its own,
/// what an identifier it can quote is, and how a row with no key is told from the others - by its <c>ctid</c>.
/// </summary>
/// <remarks>
/// Registered by the Postgres module's registration, and so by the Marten module's, which uses it: one per process (D51). Everything here is what
/// <c>DatabaseAccess</c>, <c>DatabaseGate</c> and <c>DatabaseObjectService</c> hard-coded before the kit took them over, and none of it changes.
/// </remarks>
internal sealed class PostgresEngine : IDatabaseEngine
{
    private static readonly RowLocator Ctid = new(
        "ctid",
        Stable: false,
        "A row that is updated can move and appear again.");

    private readonly Func<string?> role;

    /// <summary>Creates the engine over the module's settings, whose <c>SqlConsoleRole</c> is the reading guard's identity.</summary>
    /// <param name="settings">The module's settings.</param>
    public PostgresEngine(IStudioSettings settings)
        : this(() => settings.SqlConsoleRole)
    {
        ArgumentNullException.ThrowIfNull(settings);
    }

    private PostgresEngine(Func<string?> role)
    {
        this.role = role;
    }

    /// <summary>The engine for reads that run as <paramref name="sqlConsoleRole" />, with no settings behind it: what a test builds a gate with.</summary>
    /// <param name="sqlConsoleRole">The role, or <see langword="null" /> for none.</param>
    internal static PostgresEngine ForRole(string? sqlConsoleRole = null) => new(() => sqlConsoleRole);

    /// <inheritdoc />
    public string ReadIdentity => role() ?? string.Empty;

    /// <inheritdoc />
    public string LocatorName => Ctid.Name;

    /// <inheritdoc />
    public bool IsSystemSchema(string schema) => PostgresDescriptor.Instance.IsSystemSchema(schema);

    /// <inheritdoc />
    public bool IsQuotable(string? name) => DatabaseCatalogQueries.IsQuotable(name);

    /// <inheritdoc />
    public bool IsCatalogFailure(Exception exception) =>
        exception is NpgsqlException or InvalidOperationException or TimeoutException
        && exception is not OperationCanceledException;

    /// <inheritdoc />
    public string DescribeCatalogFailure(Exception exception, IReadOnlySet<string>? withheldSchemas)
    {
        ArgumentNullException.ThrowIfNull(exception);

        string message = exception switch
        {
            PostgresException postgres => postgres.SqlState + " " + postgres.MessageText,
            NpgsqlException => exception.Message,

            // Anything else can be the application's code, whose words can hold a connection string.
            _ => StudioHostFailure.Words(exception, PostgresText.Instance),
        };

        return withheldSchemas is null ? message : PostgresErrorText.Redact(message, withheldSchemas) ?? message;
    }

    /// <inheritdoc />
    public string? DescribeEngineFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            PostgresException postgres => postgres.SqlState + ": " + postgres.MessageText,
            NpgsqlException => "The database could not be reached: " + exception.Message,
            _ => null,
        };
    }

    /// <inheritdoc />
    public string? RedactMessage(string? message, IReadOnlySet<string> withheldSchemas)
    {
        ArgumentNullException.ThrowIfNull(withheldSchemas);

        return PostgresErrorText.Redact(message, withheldSchemas);
    }

    /// <inheritdoc />
    public DatabaseEngineFailureInfo ClassifyScopeFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is PostgresException postgres
            ? new DatabaseEngineFailureInfo(DatabaseEngineFailure.Refused, postgres.SqlState)
            : exception is NpgsqlException
                ? new DatabaseEngineFailureInfo(DatabaseEngineFailure.Unreachable, string.Empty)
                : DatabaseEngineFailureInfo.Other;
    }

    /// <inheritdoc />
    /// <remarks>Postgres carries a key as the text its own cast gave it, and takes any text: its input function decides whether it fits the column.</remarks>
    public bool IsKeyValue(string key) => true;

    /// <inheritdoc />
    public KeyPresentation PresentKey(string key) => new(key, false);

    /// <inheritdoc />
    public string? KeyFromCell(DataStudio.Database.Services.Query.SqlCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);

        return cell.Text;
    }

    /// <inheritdoc />
    public string FailureTitle(TableRowError error, bool rowSecurity)
    {
        ArgumentNullException.ThrowIfNull(error);

        return error.SqlState switch
        {
            "55000" => "Never refreshed",
            "42501" => "No privilege to read these rows",
            "57014" => "The read timed out",
            "42704" when rowSecurity => "Row-level security stopped the read",
            "55P03" => "The table is locked",
            "42P01" or "42703" => "The table changed under this page",
            _ when error.SqlState.StartsWith("22", StringComparison.Ordinal) => "A value does not fit its column",
            _ => "The read failed",
        };
    }

    /// <inheritdoc />
    public RowLocator? LocatorFor(CatalogRelation relation)
    {
        ArgumentNullException.ThrowIfNull(relation);

        return relation.Kind is DatabaseObjectKind.Table or DatabaseObjectKind.MaterializedView ? Ctid : null;
    }
}
