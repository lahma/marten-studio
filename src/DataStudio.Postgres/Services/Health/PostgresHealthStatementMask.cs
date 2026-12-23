using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Settings;

namespace DataStudio.Postgres.Services.Health;

/// <summary>
/// How a Postgres statement, and Postgres' own words, are read by one visitor (<see cref="IHealthStatementMask" />): Database ›
/// Sessions' own rule for a statement (<see cref="SessionQueryText" />) and the database browser's mask for the words
/// (<see cref="PostgresErrorText" />).
/// </summary>
internal sealed class PostgresHealthStatementMask(IStudioSettings settings) : IHealthStatementMask
{
    /// <inheritdoc />
    public HealthStatementReading Present(string text, bool truncated, DatabaseGateRead? gate)
    {
        bool hidesDocumentTypes = settings.IsDocumentTypeVisible is not null;

        StatementScreen screen = gate is null ? StatementScreen.Unchecked(hidesDocumentTypes) : StatementScreen.Of(gate, hidesDocumentTypes);

        SessionStatementText masked = SessionQueryText.Present(text, truncated, screen);
        return new HealthStatementReading(masked.Text, masked.Note);
    }

    /// <inheritdoc />
    public string ServerSaid(string words, IReadOnlySet<string> withheld) => "Postgres said: " + PostgresErrorText.Redact(words, withheld);

    /// <inheritdoc />
    public string ServerSaidWithheld => "What Postgres said is withheld: the schemas it may name could not be checked for this visitor.";
}
