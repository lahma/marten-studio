using System.Globalization;
using System.Text;

using DataStudio.Database.Services.Health;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Services.Connection;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Replication;
using DataStudio.Postgres.Services.Server;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Services.Statements;
using DataStudio.Postgres.Services.Storage;
using DataStudio.Database.Services.Settings;

namespace DataStudio.Postgres.Services.Diagnostics;

/// <summary>What the Health page's Snapshot menu hands the browser: the JSON and the name to save it under.</summary>
/// <param name="Json">The snapshot, <c>schemaVersion</c> 1.</param>
/// <param name="FileName">
/// <c>{studio}-snapshot-{source}-{database}-{yyyyMMdd'T'HHmmss'Z'}.json</c>, each name kept to <c>[A-Za-z0-9._-]</c>.
/// </param>
internal sealed record VisitorSnapshot(string Json, string FileName);

/// <summary>What the Snapshot menu's Markdown items hand the browser: the report and the name to save it under (1.2-H-B).</summary>
/// <param name="Markdown">The report, CommonMark with GitHub-flavoured tables.</param>
/// <param name="FileName">The JSON's file name with <c>.md</c>.</param>
internal sealed record VisitorMarkdown(string Markdown, string FileName);

/// <summary>
/// The visitor's gated view of one database, before it is written as anything (1.2-H-B): the snapshot every output is written
/// from, the report whose checks encode the gates, and the moment of the build.
/// </summary>
/// <param name="Snapshot">The snapshot the pages' views compose.</param>
/// <param name="Report">The Health report it was composed from: each check's row says what this visitor may be told of it.</param>
/// <param name="At">When the view was built.</param>
internal sealed record VisitorView(PostgresDiagnosticsSnapshot Snapshot, HealthReport Report, DateTimeOffset At);

/// <summary>
/// The studio's snapshot download (API design §2.4 and §4.3): one visitor's view of one database as a
/// <c>schemaVersion</c> 1 file, built in that visitor's circuit from each section's own page service, as that visitor.
/// </summary>
/// <remarks>
/// <para>
/// <b>The pages' gates, never the API's.</b> It asks the Health service for the report (gated per finding and per piece of
/// evidence), and the Storage, Statements, Server and Sessions services for their views - so the file holds exactly what this
/// visitor's screens hold, masked the same way, and a section the visitor is short of is a <c>withheld</c> entry carrying that
/// page's own sentence. It never reaches the diagnostics API or its host gate, which exist only for host code; the convention
/// fence (<c>DiagnosticsApiIsNotServedTests</c>) holds it to that.
/// </para>
/// <para>
/// <b>It starts nothing costlier than the pages do.</b> The report is asked with <see cref="HealthDeeperChecks.IfCached" /> for
/// both costlier tiers and the statements from the last statement sweep that finished (<see cref="IStatementsService.GetLatestAsync" />),
/// so a download never runs a deeper or a statement sweep the visitor did not start themselves.
/// </para>
/// <para>
/// <b>No audit of its own.</b> The services it calls record what they record for a page view - the first reveal of
/// Activity-grade evidence or sessions in a circuit - and the download reveals nothing those views do not.
/// </para>
/// <para>
/// <b>The server section</b> is the Server page's, at the database-wide gate, version and platform included: one gate for the
/// whole object rather than a split no page makes. Compute is the Health page's server line, at the same gate.
/// </para>
/// <para>
/// <b>The write-ahead log section</b> is the Replication page's, at that page's gate: its WAL read, from the one cached facts
/// read the page and the API share (<see cref="IReplicationService.GetNumbersAsync" />, which shows no names and records none as
/// shown). The counters are cumulative server counts, never Activity-grade, so the gate is the page's ordinary one, the store
/// policy over the whole database: a visitor short of it gets a <c>withheld</c> entry carrying the page's sentence, and on Aurora,
/// or a release without the view, the section is <c>notApplicable</c> with the page's reason. The checksum failures and the
/// all-visible ratio are carried too: the Server and Storage pages already hold them, at the gates those pages apply.
/// </para>
/// </remarks>
internal sealed class VisitorSnapshotBuilder
{
    private readonly IHealthService health;
    private readonly IStorageService storage;
    private readonly IStatementsService statements;
    private readonly IServerPageService server;
    private readonly ISessionActivityService sessions;
    private readonly IReplicationService replication;
    private readonly IConnectionInsightService connection;
    private readonly IVisitorIndexInventory indexes;
    private readonly HealthCheckRegistry registry;
    private readonly IStudioSettings settings;
    private readonly StudioDescriptor descriptor;
    private readonly TimeProvider timeProvider;

    /// <param name="health">The Health page's service.</param>
    /// <param name="storage">The Storage page's service.</param>
    /// <param name="statements">The Statements page's service.</param>
    /// <param name="server">The Server page's service.</param>
    /// <param name="sessions">Database › Sessions' service.</param>
    /// <param name="replication">The Replication page's service, for its WAL read.</param>
    /// <param name="connection">Database › Connection's service, for its <c>connection</c> section.</param>
    /// <param name="indexes">The Health sweep's index read as this visitor may be given it, for the <c>indexes</c> section.</param>
    /// <param name="registry">The checks, for their variants.</param>
    /// <param name="settings">The studio's settings.</param>
    /// <param name="descriptor">The studio, for its key.</param>
    /// <param name="timeProvider">The clock.</param>
    public VisitorSnapshotBuilder(
        IHealthService health,
        IStorageService storage,
        IStatementsService statements,
        IServerPageService server,
        ISessionActivityService sessions,
        IReplicationService replication,
        IConnectionInsightService connection,
        IVisitorIndexInventory indexes,
        HealthCheckRegistry registry,
        IStudioSettings settings,
        StudioDescriptor descriptor,
        TimeProvider? timeProvider = null)
    {
        this.health = health;
        this.storage = storage;
        this.statements = statements;
        this.server = server;
        this.sessions = sessions;
        this.replication = replication;
        this.connection = connection;
        this.indexes = indexes;
        this.registry = registry;
        this.settings = settings;
        this.descriptor = descriptor;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>The visitor's snapshot of <paramref name="scope" />: each page's view, as this visitor, as one file.</summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    public async Task<VisitorSnapshot> BuildAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        VisitorView view = await BuildViewAsync(scope, cancellationToken).ConfigureAwait(false);

        return new VisitorSnapshot(view.Snapshot.ToJson(), FileName(descriptor.Key, scope.StoreKey, scope.DatabaseId, view.At));
    }

    /// <summary>
    /// The visitor's Markdown report of <paramref name="scope" /> (1.2-H-B): the same gated view <see cref="BuildAsync" /> writes
    /// as JSON, written as a readable report. Its only input is that snapshot, so it holds nothing the JSON does not.
    /// </summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    public async Task<VisitorMarkdown> BuildMarkdownAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        VisitorView view = await BuildViewAsync(scope, cancellationToken).ConfigureAwait(false);

        return new VisitorMarkdown(SnapshotMarkdown.Write(view.Snapshot), FileName(descriptor.Key, scope.StoreKey, scope.DatabaseId, view.At, "md"));
    }

    /// <summary>
    /// The visitor's gated view of <paramref name="scope" />: each page's view, as this visitor, composed into the snapshot. The
    /// JSON, the Markdown report and the compare are all written from it, so none holds more than a download does.
    /// </summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    public async Task<VisitorView> BuildViewAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        HealthReport report = await health.GetReportAsync(scope, HealthReportRequest.Regular, cancellationToken).ConfigureAwait(false);
        StorageView storageView = await storage.GetAsync(scope, cancellationToken).ConfigureAwait(false);
        StatementsView statementsView = await statements.GetLatestAsync(scope, cancellationToken).ConfigureAwait(false);
        ServerPageView serverView = await server.GetAsync(scope, cancellationToken).ConfigureAwait(false);
        SessionActivitySummary summary = await sessions.GetSummaryAsync(scope, cancellationToken).ConfigureAwait(false);

        // The details only for a visitor the summary says may have them, as Database > Sessions asks: a closed gate is the
        // summary's sentence, never a refused request - D27's "using a page whose gate is closed refuses nothing", so no
        // audit entry and no 9202/9203 for a click on the menu.
        SessionActivityDetails details = summary is { Refusal: DatabaseRefusal.None, Details.IsOpen: true }
            ? await sessions.GetDetailsAsync(scope, cancellationToken).ConfigureAwait(false)
            : NotAsked(summary);

        ReplicationView replicationView = await replication.GetNumbersAsync(scope, cancellationToken).ConfigureAwait(false);

        // 1.1-NP3: the Connection page's settings, as this visitor's page holds them; the application's sessions only through an open
        // gate, as the Sessions details are asked for - a closed gate is a withheld entry, never a refused (and audited) request.
        ConnectionPageView connectionView = await connection.GetAsync(scope, cancellationToken).ConfigureAwait(false);
        ConnectionApplicationsView? applications = connectionView is { Refusal: ConnectionRefusal.None, Activity.IsOpen: true }
            ? await connection.GetApplicationsAsync(scope, cancellationToken).ConfigureAwait(false)
            : null;

        // The Health page's gate for the whole database, the regular sweep's own read (cached: the report above has just asked for it),
        // and the Storage page's per-table gate on a name: no statement of its own.
        VisitorIndexesView indexesView = await indexes.GetAsync(scope, cancellationToken).ConfigureAwait(false);

        DateTimeOffset now = timeProvider.GetUtcNow();
        PostgresDiagnosticsSnapshot snapshot = Compose(
            new PostgresDatabaseRef(scope.StoreKey, scope.DatabaseId),
            report,
            storageView,
            statementsView,
            serverView,
            summary,
            details,
            replicationView,
            registry,
            DiagnosticsJson.Producer,
            now,
            connectionView,
            applications,
            indexesView);

        return new VisitorView(snapshot, report, now);
    }

    /// <summary>
    /// The details a visitor the summary already shuts out is not asked for: refused with the summary's own sentence - what it
    /// would take, naming the option or the policy - so the file says why without the service recording a refusal.
    /// </summary>
    internal static SessionActivityDetails NotAsked(SessionActivitySummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        DatabaseRefusal refusal = summary.Refusal != DatabaseRefusal.None
            ? summary.Refusal
            : summary.Details.Refusal != DatabaseRefusal.None ? summary.Details.Refusal : DatabaseRefusal.WritePolicy;

        return SessionActivityDetails.Refused(refusal, summary.Details.Denial ?? summary.Reason ?? "withheld");
    }

    /// <summary>
    /// <c>{studio}-snapshot-{source}-{database}-{yyyyMMdd'T'HHmmss'Z'}.json</c> (API design §4.3): each name kept to
    /// <c>[A-Za-z0-9._-]</c>, the rest replaced with <c>-</c>; an empty database id - a source's only database - is <c>default</c>.
    /// </summary>
    internal static string FileName(string studio, string source, string database, DateTimeOffset at, string extension = "json") =>
        Slug(studio) + "-snapshot-" + Slug(source) + "-" + Slug(database.Length == 0 ? "default" : database) + "-"
        + at.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture) + "." + extension;

    private static string Slug(string name)
    {
        StringBuilder slug = new(name.Length);

        foreach (char c in name)
        {
            slug.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-');
        }

        return slug.Length == 0 ? "-" : slug.ToString();
    }

    /// <summary>
    /// The snapshot from the pages' views, every one already this visitor's: pure, so each gate's effect on the file is a unit
    /// test's.
    /// </summary>
    internal static PostgresDiagnosticsSnapshot Compose(
        PostgresDatabaseRef database,
        HealthReport report,
        StorageView storageView,
        StatementsView statementsView,
        ServerPageView serverView,
        SessionActivitySummary summary,
        SessionActivityDetails details,
        ReplicationView replicationView,
        HealthCheckRegistry registry,
        string producer,
        DateTimeOffset now,
        ConnectionPageView? connectionView = null,
        ConnectionApplicationsView? applications = null,
        VisitorIndexesView? indexesView = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(storageView);
        ArgumentNullException.ThrowIfNull(statementsView);
        ArgumentNullException.ThrowIfNull(serverView);
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(replicationView);
        ArgumentNullException.ThrowIfNull(registry);

        SortedDictionary<string, string> withheld = new(StringComparer.Ordinal);

        PostgresDiagnosticsSnapshot snapshot = new()
        {
            SchemaVersion = DiagnosticsJson.SchemaVersion,
            Producer = producer,
            GeneratedAt = now,
            Database = database,
        };

        if (report.Refusal != HealthRefusal.None)
        {
            // Nothing about the database is shown to a visitor the store policy refuses, or about one that is not there.
            return snapshot with
            {
                Outcome = report.Refusal == HealthRefusal.StorePolicy ? PostgresReadOutcome.Withheld : PostgresReadOutcome.Unavailable,
                Reason = report.Reason,
            };
        }

        List<PostgresFinding> findings = [.. report.Findings.Select(DiagnosticsMapper.Finding)];
        findings.Sort(DiagnosticsMapper.Compare);

        List<PostgresCheck> checks = [.. report.Checks.Select(x => DiagnosticsMapper.Check(x, registry.Find(x.Code)?.Info))];
        checks.Sort(static (a, b) => string.CompareOrdinal(a.Code, b.Code));

        if (report.WithheldCount > 0 && report.WithheldReason is { } findingsWithheld)
        {
            withheld["findings"] = findingsWithheld;
        }

        (PostgresServerInfo? serverInfo, PostgresSettingsSection? settingsSection) = Server(serverView, withheld);

        PostgresComputeCapacity? compute = report.Server?.Compute;
        if (report.Server is null && report.CostWithheld is { } databaseWide)
        {
            // The Health page's server line is the database-wide gate's; so is a cost line, which says why when it is withheld.
            withheld["compute"] = databaseWide;
        }

        return snapshot with
        {
            Outcome = PostgresReadOutcome.Read,
            Server = serverInfo,
            Compute = compute,
            Findings = findings,
            Checks = checks,
            FindingsMeasuredAt = report.MeasuredAt,
            FindingsWithheld = report.WithheldCount,
            Storage = Storage(storageView, withheld),
            Indexes = Indexes(indexesView, withheld),
            Statements = Statements(statementsView, withheld),
            Settings = settingsSection,
            Connections = Connections(summary, details, withheld),
            Wal = Wal(replicationView, now, withheld),
            Connection = ConnectionSection(connectionView, applications, withheld),
            Withheld = withheld,
        };
    }

    /// <summary>
    /// The Connection page's settings, as this visitor's page shows them: the redacted rows, what the server saw, the page's hints
    /// and - past the activity gate - the application's sessions. A visitor the page refuses is a <c>withheld</c> entry carrying
    /// its sentence, and so is the part of it behind the activity gate. Nothing here can be a connection string: the page's model
    /// holds none (NP-DESIGN §2).
    /// </summary>
    private static ConnectionSnapshotSection? ConnectionSection(
        ConnectionPageView? view,
        ConnectionApplicationsView? applications,
        SortedDictionary<string, string> withheld)
    {
        if (view is null)
        {
            return null;
        }

        if (view.Refusal != ConnectionRefusal.None)
        {
            withheld["connection"] = view.Reason ?? "withheld";
            return null;
        }

        IReadOnlyList<ConnectionSnapshotApplication>? named = null;

        if (applications is { Refusal: DatabaseRefusal.None })
        {
            named = [.. applications.Rows.Select(static x => new ConnectionSnapshotApplication(x.Application, x.Sessions, x.OldestConnection, x.TlsKnown, x.TlsOn))];
        }
        else
        {
            withheld["connection.applications"] = applications?.Reason ?? view.Activity.Denial ?? "withheld";
        }

        return new ConnectionSnapshotSection
        {
            MeasuredAt = view.MeasuredAt,
            NpgsqlVersion = view.NpgsqlVersion,
            Platform = view.PlatformName,
            Pooler = view.Poolers.Count == 0 ? null : view.Poolers,
            Tls = view.Tls.State switch
            {
                ConnectionTlsState.Verified => "verified",
                ConnectionTlsState.EncryptedNotVerified => "encryptedNotVerified",
                ConnectionTlsState.EncryptedVerificationUnknown => "encryptedVerificationUnknown",
                ConnectionTlsState.NotEncrypted => "notEncrypted",
                ConnectionTlsState.NotEncryptedLocal => "notEncryptedLocal",
                ConnectionTlsState.EncryptedByProxy => "encryptedByProxy",
                ConnectionTlsState.EncryptedGss => "encryptedGss",
                ConnectionTlsState.NotVisible => "notVisible",
                _ => "notRead",
            },
            Settings =
            [
                .. view.Settings.Select(static x => new ConnectionSnapshotSetting(
                    x.Row.Keyword,
                    x.Row.Category,
                    x.Row.Value,
                    char.ToLowerInvariant(x.Row.Origin.ToString()[0]) + x.Row.Origin.ToString()[1..],
                    x.Row.EnvironmentVariable,
                    x.Row.DefaultValue,
                    x.Row.Obsolete)),
            ],
            Observed = [.. view.Observed.Lines.Select(static x => new ConnectionSnapshotValue(x.Label, x.Value))],
            Hints =
            [
                .. view.Cards.Concat(view.Notes)
                    .Where(static x => x.Kind is ConnectionCardKind.Hint or ConnectionCardKind.Note)
                    .Select(static x => new ConnectionSnapshotHint(
                        x.Code ?? x.Id,
                        x.Keywords.Count > 0 ? x.Keywords[0] : null,
                        x.Text,
                        x.Fixes.FirstOrDefault(static f => f.Label == "Connection string")?.Code,
                        x.Fixes.FirstOrDefault(static f => f.Label == "NpgsqlDataSourceBuilder")?.Code)),
            ],
            Applications = named,
            Notes = view.SettingsNotes,
        };
    }

    private static PostgresWalSection? Wal(ReplicationView view, DateTimeOffset now, SortedDictionary<string, string> withheld)
    {
        switch (view.Refusal)
        {
            case ReplicationRefusal.StorePolicy:
                // The Replication page's gate: the store policy over the whole database.
                withheld["wal"] = view.Reason ?? "withheld";
                return null;

            case ReplicationRefusal.Unavailable:
                return new PostgresWalSection { Outcome = PostgresReadOutcome.Unavailable, Reason = view.Reason, MeasuredAt = now };

            default:
                ReplicationSectionView<WalView> section = view.Wal;
                return DiagnosticsMapper.Wal(section.Value?.Totals, section.Outcome, section.Note, view.MeasuredAt);
        }
    }

    private static PostgresStorageSection? Storage(StorageView view, SortedDictionary<string, string> withheld)
    {
        if (view.Refusal != DatabaseRefusal.None)
        {
            withheld["storage"] = view.Reason ?? "withheld";
            return null;
        }

        List<string> reasons = [];
        AddSentence(reasons, view.DatabaseBytesNotRead);
        AddSentence(reasons, view.GrowthPending);
        AddSentence(reasons, view.WindowNotRead);
        AddSentence(reasons, view.TablesNotRead);

        if (view.Tables.Any(static x => x.Withheld) && view.WithheldReason is { } tables)
        {
            // A table in a schema the database browser withholds from this visitor is left out here, as the page leaves out
            // its name; the page's own sentence says why.
            withheld["storage.largestTables"] = tables;
        }

        return new PostgresStorageSection
        {
            Outcome = PostgresReadOutcome.Read,
            Reason = reasons.Count == 0 ? null : string.Join(" ", reasons),
            MeasuredAt = view.MeasuredAt ?? default,
            DatabaseBytes = view.DatabaseBytes ?? view.EstimatedDatabaseBytes,
            SizesAreEstimates = true,
            StatisticsSince = view.Window?.Since,
            GrowthBytesPerDay = Whole(view.GrowthBytesPerDay),
            LargestTables =
            [
                .. view.Tables.Where(static x => !x.Withheld).Select(static x => new PostgresTableStorage
                {
                    Schema = x.Schema ?? string.Empty,
                    Name = x.Name ?? string.Empty,
                    Ownership = x.Ownership is { } ownership ? DiagnosticsMapper.Ownership(ownership) : PostgresTableOwnership.Other,
                    Owner = x.Owner,
                    TotalBytes = x.TotalBytes,
                    TableBytes = x.HeapBytes,
                    IndexBytes = x.IndexBytes,
                    ToastBytes = x.ToastBytes,
                    EstimatedRows = x.EstimatedRows,
                    ShareOfDatabase = x.ShareOfDatabase ?? 0,
                    HotUpdateRatio = x.HotUpdateRatio,
                    GrowthBytesPerDay = Whole(x.GrowthBytesPerDay),
                    AllVisibleRatio = DiagnosticsMapper.Ratio(x.AllVisibleRatio),
                }),
            ],
        };
    }

    /// <summary>
    /// The indexes section as this visitor may be given it: a visitor short of the Health page's gate for the whole database gets a
    /// <c>withheld</c> entry carrying the page's sentence, and tables whose schema the database browser withholds are left out of the
    /// list and said in <c>indexes.gatedSchemas</c>.
    /// </summary>
    private static PostgresIndexesSection? Indexes(VisitorIndexesView? view, SortedDictionary<string, string> withheld)
    {
        if (view is null)
        {
            return null;
        }

        if (view.Withheld is { } sentence)
        {
            withheld["indexes"] = sentence;
            return null;
        }

        if (view.GatedSchemas is { } gated)
        {
            withheld["indexes.gatedSchemas"] = gated;
        }

        return view.Section;
    }

    private static PostgresStatementsSection? Statements(StatementsView view, SortedDictionary<string, string> withheld)
    {
        if (view.Refusal != DatabaseRefusal.None)
        {
            // The Statements page's activity gate: needs ViewDatabaseActivity, then the store and write policies.
            withheld["statements"] = view.Reason ?? "withheld";
            return null;
        }

        if (view.State != StatementsState.Read)
        {
            return new PostgresStatementsSection
            {
                Outcome = view.State == StatementsState.Failed ? PostgresReadOutcome.Failed : PostgresReadOutcome.Unavailable,
                Reason = view.Status,
                MeasuredAt = view.MeasuredAt ?? default,
                StatisticsSince = view.StatsReset,
            };
        }

        List<string> reasons = [];
        AddSentence(reasons, view.WindowText);
        AddSentence(reasons, view.TextsWithheld);

        return new PostgresStatementsSection
        {
            Outcome = PostgresReadOutcome.Read,
            Reason = reasons.Count == 0 ? null : string.Join(" ", reasons),
            MeasuredAt = view.MeasuredAt ?? default,

            // 1.2: as the API's own builder fills them, so a compare of two downloads knows how long each counted.
            StatisticsSince = view.StatsReset,
            Window = view.Span,
            TotalMilliseconds = view.TotalExecMs,
            Top =
            [
                .. view.Rows
                    .Where(static x => x.Window is not null)
                    .OrderByDescending(static x => x.Window!.ExecMs)
                    .ThenBy(static x => x.QueryId)
                    .Take(DiagnosticsMapper.MaxStatements)
                    .Select(static x => new PostgresStatement
                    {
                        QueryId = x.QueryId,

                        // The page's text, masked for this visitor and capped where it was read; where it shows none, its note.
                        Text = x.Text,
                        TextTruncated = x.Text is not null && x.TextNote is not null,
                        TextWithheld = x.Text is null ? x.TextNote ?? "withheld" : null,
                        Calls = (long) x.Window!.Calls,
                        TotalMilliseconds = x.Window.ExecMs,
                        MeanMilliseconds = x.Window.MeanMs ?? 0,
                        ShareOfTime = x.Share ?? 0,
                        Rows = (long) x.Window.Rows,
                        SharedBlocksHit = (long) x.Window.SharedBlocksHit,
                        SharedBlocksRead = (long) x.Window.SharedBlocksRead,
                        TempBlocksWritten = (long) x.Window.TempBlocksWritten,
                        StorageBlocksRead = x.Window.StorageBlocksRead is { } read ? (long) read : null,
                    }),
            ],
        };
    }

    private static (PostgresServerInfo? Server, PostgresSettingsSection? Settings) Server(ServerPageView view, SortedDictionary<string, string> withheld)
    {
        if (view.Refusal == ServerRefusal.StorePolicy)
        {
            withheld["server"] = view.Reason ?? "withheld";
            withheld["settings"] = view.Reason ?? "withheld";
            return (null, null);
        }

        if (view.Refusal == ServerRefusal.Unavailable)
        {
            return (null, new PostgresSettingsSection
            {
                Outcome = PostgresReadOutcome.Unavailable,
                Reason = view.Reason,
                MeasuredAt = view.MeasuredAt,
            });
        }

        List<string> reasons = [];
        AddSentence(reasons, view.SettingsNote);
        AddSentence(reasons, view.ExtensionsNote);

        return (view.Server?.ToServerInfo(), new PostgresSettingsSection
        {
            Outcome = PostgresReadOutcome.Read,
            Reason = reasons.Count == 0 ? null : string.Join(" ", reasons),
            MeasuredAt = view.MeasuredAt,
            Settings = [.. view.Settings.SelectMany(static x => x.Settings).Select(static x => DiagnosticsMapper.Setting(x.Row))],
            Extensions = [.. view.Extensions.Select(DiagnosticsMapper.Extension)],
            DataChecksums = ServerConnectionPosture.ChecksumsState(view.DataChecksums),
            ChecksumFailures = view.ChecksumFailures,
            LastChecksumFailure = view.LastChecksumFailure,
        });
    }

    private static PostgresConnectionsSection? Connections(
        SessionActivitySummary summary,
        SessionActivityDetails details,
        SortedDictionary<string, string> withheld)
    {
        if (summary.Refusal != DatabaseRefusal.None)
        {
            withheld["connections"] = summary.Reason ?? "withheld";
            return null;
        }

        if (summary.Connections is not { } total || summary.Budget is not { } budget)
        {
            return new PostgresConnectionsSection
            {
                Outcome = PostgresReadOutcome.Unavailable,
                Reason = "Database › Sessions did not read connections by application.",
                MeasuredAt = summary.MeasuredAt ?? default,
            };
        }

        // The totals are the database-wide gate's; the names are the activity gate's - Database › Sessions' details.
        bool named = details.Refusal == DatabaseRefusal.None;
        if (!named)
        {
            withheld["connections.byApplication"] = details.Reason ?? summary.Details.Denial ?? "withheld";
        }

        bool capped = named && details.ApplicationCount > details.Applications.Count;

        return new PostgresConnectionsSection
        {
            Outcome = PostgresReadOutcome.Read,
            Reason = capped
                ? "Only the " + details.Applications.Count.ToString(CultureInfo.InvariantCulture) + " applications with the most sessions, of "
                  + details.ApplicationCount.ToString(CultureInfo.InvariantCulture) + ", are listed; the database's total counts them all."
                : null,
            MeasuredAt = summary.MeasuredAt ?? default,
            MaxConnections = budget.MaxConnections,
            ReservedConnections = budget.Reserved,
            ServerConnections = DiagnosticsMapper.Count(budget.ServerConnections),
            Database = DiagnosticsMapper.Counts(total),
            ByApplication = named ? [.. details.Applications.Select(DiagnosticsMapper.Counts)] : [],
            AllSessionsVisible = budget.AllSessionsVisible,
        };
    }

    private static void AddSentence(List<string> sentences, string? sentence)
    {
        if (sentence is { Length: > 0 } text)
        {
            sentences.Add(text.EndsWith('.') ? text : text + ".");
        }
    }

    private static long? Whole(double? value) => value is { } number && double.IsFinite(number) ? (long) Math.Round(number) : null;
}
