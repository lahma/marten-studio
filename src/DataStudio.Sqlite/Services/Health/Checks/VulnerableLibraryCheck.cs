using DataStudio.Database.Services.Health;

namespace DataStudio.Sqlite.Services.Health.Checks;

/// <summary>L07: a SQLite library older than the last listed problem that reading or querying can reach.</summary>
[SqliteHealthCheck("L07", HealthCostTier.InProcess, "SQLite library with a known vulnerability")]
internal sealed class VulnerableLibraryCheck : SqliteHealthCheck<string>
{
    /// <summary>
    /// The lowest version with no problem listed at https://www.sqlite.org/cves.html that a statement, or a database file being read or queried, can reach. Read on
    /// 2026-12-23: the newest entries there (CVE-2026-119371 to 119379 and 119591: crashes, a read of memory that is not the statement's and an authorizer
    /// bypass in a RIGHT or FULL JOIN) are fixed in 3.54.0; before them CVE-2026-11822 and 11824 in 3.53.2, CVE-2025-7709 in 3.50.3 and CVE-2025-6965 in
    /// 3.50.2. Moving this is a change of what the check says, not of what it is.
    /// </summary>
    internal static readonly Version Fixed = new(3, 54, 0);

    /// <inheritdoc />
    public override Task<string> GatherAsync(SqliteHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.LibraryVersionAsync();
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(string facts, SqliteHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);

        if (!Version.TryParse(facts, out Version? library))
        {
            throw new HealthCheckUnavailableException("The library's version could not be read.");
        }

        if (library >= Fixed)
        {
            return new HealthVerdict([], null);
        }

        return HealthVerdict.Of(new HealthFinding
        {
            Code = "L07",
            Severity = HealthSeverity.Warning,
            Title = "The SQLite library has a known vulnerability",
            WhyItMatters =
                "sqlite.org lists problems fixed after this version that a statement or a database file being read can trigger: a crash of the process, or a read of "
                + "memory that is not the statement's. Update the package that brings the native library, or the operating system's.",
            Evidence =
            [
                new HealthEvidence("Loaded library", facts),
                new HealthEvidence("Lowest version with no listed problem", Fixed.ToString(3)),
            ],
            Caveat =
                "Only the version number is read: a distribution, or a patch release of an older line, may have the fixes under a lower number. Several of the problems need an extension "
                + "(FTS3, FTS5, R-Tree) or SQL a visitor writes.",
        });
    }
}
