using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Health;

/// <summary>
/// What the module says of a visitor's report (<see cref="IHealthVisitorModule" />). No finding of the module shows another program's statement, so there is
/// nothing to mask and the report gets no part of its own.
/// </summary>
internal sealed class FirebirdHealthVisitor : IHealthVisitorModule
{
    /// <summary>The Data Protection purpose of the key a browser's mute keys are kept under. A new one forgets every mute a browser holds.</summary>
    public const string MuteKeyPurpose = "DataStudio.Firebird.Health.MuteKeys.v1";

    /// <inheritdoc />
    public string LogCategory => "DataStudio.Firebird.Services.Health.HealthService";

    /// <inheritdoc />
    public string BadgeLogCategory => "DataStudio.Firebird.Services.Health.NavIndicatorService";

    /// <inheritdoc />
    public string DatabaseGateReason => FirebirdWords.HealthDatabaseGateReason;
}
