using DataStudio.Database.Services;
using DataStudio.Postgres.Services.Health;

namespace DataStudio.Marten.Tests.Health;

/// <summary>
/// What the Health page, the Overview's Health region and the sidebar's badge are told, said outright by a test.
/// </summary>
/// <remarks>
/// The real <c>HealthService</c> resolves a scope against a store and sweeps it; a page test is about what the
/// page draws from a report, so the report is handed over as it is. It answers an empty, healthy report by
/// default, and records every request so a test can say what the page asked for - and when.
/// </remarks>
internal sealed class FakeHealthService : IHealthService
{
    private readonly List<HealthReportRequest> requests = [];

    /// <summary>The report <see cref="GetReportAsync" /> answers.</summary>
    public HealthReport Report { get; set; } = new()
    {
        StoreKey = "default",
        DatabaseId = "localhost.marten",
        MeasuredAt = new DateTimeOffset(2026, 10, 15, 9, 0, 0, TimeSpan.Zero),
        History = "Watching for under a minute (one sample): rates appear after the next check.",
    };

    /// <summary>What <see cref="GlanceAsync" /> answers.</summary>
    public HealthGlance? Glance { get; set; }

    /// <summary>What <see cref="GetReportAsync" /> throws, when a test is about a page that must survive it.</summary>
    public Exception? Failure { get; set; }

    /// <summary>When set, <see cref="GetReportAsync" /> waits for it before answering: a page that has asked and not yet been answered.</summary>
    public TaskCompletionSource? Hold { get; set; }

    /// <summary>Every report request, in order.</summary>
    public IReadOnlyList<HealthReportRequest> Requests => requests;

    /// <summary>How many glances the sidebar asked for.</summary>
    public int Glances { get; private set; }

    public Task<HealthReport> GetReportAsync(StudioScope scope, HealthReportRequest request, CancellationToken cancellationToken = default)
    {
        requests.Add(request);

        if (Hold is { } hold)
        {
            return AnswerAfterAsync(hold, cancellationToken);
        }

        return Failure is not null ? Task.FromException<HealthReport>(Failure) : Task.FromResult(Report);
    }

    private async Task<HealthReport> AnswerAfterAsync(TaskCompletionSource hold, CancellationToken cancellationToken)
    {
        await hold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

        return Failure is not null ? throw Failure : Report;
    }

    public Task<HealthGlance?> GlanceAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        Glances++;
        Glanced.Add(scope);

        return Task.FromResult(GlanceResults.TryGetValue(scope.DatabaseId, out HealthGlance? glanced) ? glanced : Glance);
    }

    /// <summary>Every scope <see cref="CheckAsync" /> was asked for, in order (1.2: the Stores page's Check).</summary>
    public List<StudioScope> Checks { get; } = [];

    /// <summary>What <see cref="CheckAsync" /> answers per scope's database identity, when a test says; <see cref="Glance" /> otherwise.</summary>
    public Dictionary<string, HealthGlance?> CheckResults { get; } = new(StringComparer.Ordinal);

    /// <summary>Every scope <see cref="GlanceAsync" /> was asked for, in order.</summary>
    public List<StudioScope> Glanced { get; } = [];

    /// <summary>What <see cref="GlanceAsync" /> answers per database identity, when a test says; <see cref="Glance" /> otherwise.</summary>
    public Dictionary<string, HealthGlance?> GlanceResults { get; } = new(StringComparer.Ordinal);

    public Task<HealthGlance?> CheckAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        Checks.Add(scope);

        HealthGlance? swept = CheckResults.TryGetValue(scope.DatabaseId, out HealthGlance? checkedGlance) ? checkedGlance : Glance;

        // The sweep a Check starts is the shared one, so the cache-only read finds it afterwards.
        if (swept is not null)
        {
            GlanceResults[scope.DatabaseId] = swept;
        }

        return Task.FromResult(swept);
    }

    /// <summary>What answers a banner read instead of <see cref="Report" />, for a test about which read a banner keeps (the scope it was asked for, and when it finished).</summary>
    public Func<StudioScope, IReadOnlyCollection<string>, CancellationToken, Task<IReadOnlyList<HealthReportFinding>>>? CachedReadOverride { get; set; }

    /// <summary>How many banner reads were asked for, and with which codes.</summary>
    public List<IReadOnlyCollection<string>> CachedReads { get; } = [];

    /// <summary>
    /// The report's findings with these codes - what a banner is shown. Like the real one, it starts no sweep:
    /// it reads <see cref="Report" /> and nothing else, and counts nothing towards <see cref="Requests" />.
    /// </summary>
    public Task<IReadOnlyList<HealthReportFinding>> CachedFindingsAsync(
        StudioScope scope,
        IReadOnlyCollection<string> codes,
        CancellationToken cancellationToken = default)
    {
        CachedReads.Add(codes);

        if (CachedReadOverride is { } overridden)
        {
            return overridden(scope, codes, cancellationToken);
        }

        return Task.FromResult<IReadOnlyList<HealthReportFinding>>(
            [.. Report.Findings.Where(x => codes.Contains(x.Code, StringComparer.Ordinal))]);
    }

    /// <summary>A report with these findings, measured now-ish, the way a sweep would hand them over.</summary>
    public FakeHealthService WithFindings(params HealthFinding[] findings)
    {
        Report = Report with
        {
            Findings =
            [
                .. findings.Select(static finding => new HealthReportFinding(
                    finding,
                    finding.Evidence,
                    HealthService.MuteKeyOf("default", "localhost.marten", finding),
                    "https://example.invalid/docs/health/" + finding.Code.ToLowerInvariant(),
                    RemedyAvailable: true,
                    HostRuns: null)),
            ],
        };

        return this;
    }

    /// <summary>A finding with the fields an evaluator fills in, and the ones a sweep stamps.</summary>
    public static HealthFinding Finding(
        string code,
        HealthSeverity severity,
        string title,
        HealthArea area = HealthArea.Configuration,
        string? subject = null) => new()
    {
        Code = code,
        Severity = severity,
        Title = title,
        WhyItMatters = "Because the test says so.",
        Subject = subject,
        AreaInfo = PostgresHealthAreas.Of(area),
        CheckTitle = code + " check",
        MeasuredAt = new DateTimeOffset(2026, 10, 15, 9, 0, 0, TimeSpan.Zero),
        Evidence = [new HealthEvidence("Setting", "value")],
        Remedy = new HealthRemedy("opts.Something = true;", "It makes things better."),
    };
}
