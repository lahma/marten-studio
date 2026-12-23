using DataStudio.Database.Services.Health;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Services.Health;

/// <summary>
/// What the module says of a visitor's report (<see cref="IHealthVisitorModule" />). A SQLite database has no server line, no share of a pool and no statement of another
/// program to mask, so the report gets no part of its own.
/// </summary>
internal sealed class SqliteHealthVisitor : IHealthVisitorModule
{
    /// <summary>The Data Protection purpose of the key a browser's mute keys are kept under. A new one forgets every mute a browser holds.</summary>
    public const string MuteKeyPurpose = "DataStudio.Sqlite.Health.MuteKeys.v1";

    /// <inheritdoc />
    public string LogCategory => "DataStudio.Sqlite.Services.Health.HealthService";

    /// <inheritdoc />
    public string BadgeLogCategory => "DataStudio.Sqlite.Services.Health.NavIndicatorService";

    /// <inheritdoc />
    public string DatabaseGateReason => SqliteWords.HealthDatabaseGateReason;
}
