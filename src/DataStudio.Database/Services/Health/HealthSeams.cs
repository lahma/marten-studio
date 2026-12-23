using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Sources;

namespace DataStudio.Database.Services.Health;

/// <summary>
/// What only a module knows of the text its database and other programs wrote: how another program's statement is masked for a
/// visitor, and how the server's own words are redacted and introduced.
/// </summary>
/// <remarks>
/// <b>Fail closed.</b> With no implementation registered the report shows neither: a statement's evidence reads
/// <see cref="HealthEvidence.StatementPending" />, and a failed check says the server's words are withheld.
/// </remarks>
internal interface IHealthStatementMask
{
    /// <summary>Another program's statement as this visitor may read it: the masked text, or a note saying why there is none.</summary>
    /// <param name="text">The statement, as read.</param>
    /// <param name="truncated">Whether the server or the read cut it.</param>
    /// <param name="gate">
    /// The database browser's gate for this visitor and the database as a whole, or <see langword="null" /> when none was read -
    /// which withholds the text.
    /// </param>
    /// <remarks>A module that masks no statement shows none: the default withholds every one.</remarks>
    HealthStatementReading Present(string text, bool truncated, DatabaseGateRead? gate) => new(null, null);

    /// <summary>The server's words, introduced as the server's, with every withheld schema's name masked out of them.</summary>
    /// <param name="words">What the server said.</param>
    /// <param name="withheld">The schemas this visitor may not see.</param>
    string ServerSaid(string words, IReadOnlySet<string> withheld);

    /// <summary>What is said in their place when the schemas they may name could not be checked for this visitor.</summary>
    string ServerSaidWithheld { get; }
}

/// <summary>A statement as one visitor reads it.</summary>
/// <param name="Text">The masked text, or <see langword="null" /> when it is not shown.</param>
/// <param name="Note">Why it is not shown, when there is something to say.</param>
internal sealed record HealthStatementReading(string? Text, string? Note);

/// <summary>What a module says and reads about a visitor's report that the shared service cannot.</summary>
internal interface IHealthVisitorModule
{
    /// <summary>
    /// The category the report's service logs under. The module names it, so that a host's filter on the category it has always
    /// seen keeps holding whichever assembly the service is in.
    /// </summary>
    string LogCategory { get; }

    /// <summary>
    /// The category the sidebar's badge reader (<see cref="Live.NavIndicatorService" />) logs under, named by the module for the same reason.
    /// </summary>
    string BadgeLogCategory { get; }

    /// <summary>What it takes to pass the database-wide gate, after "needs" - naming the module's policy.</summary>
    string DatabaseGateReason { get; }

    /// <summary>
    /// What the module adds to the report of a visitor through the database-wide gate (<see cref="HealthReport.Engine" />).
    /// Asked for nobody else. Nothing, for a module that adds nothing.
    /// </summary>
    /// <param name="whole">The database, resolved with no tenant.</param>
    /// <param name="regular">The regular sweep the report is of.</param>
    object? ReportPart(ResolvedSource whole, HealthSweep regular) => null;
}
