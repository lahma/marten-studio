using System.Globalization;

using Npgsql;

namespace DataStudio.Marten.Integration.Tests.Browser;

/// <summary>
/// The Marten sample, <c>samples/DataStudio.Sample.Marten</c>, running as a child process (<see cref="SampleProcess" />) and pointed at the assembly's Postgres.
/// </summary>
/// <remarks>
/// <b>The connection string is passed in.</b> Without one the sample starts a throwaway Postgres of its own (D18); a suite that let it do that would start one container per host and
/// never stop paying for it. <c>ConnectionStrings__Marten</c> is how a host configuration reaches it, which is also the shape a real deployment uses.
/// </remarks>
internal sealed class SampleHost : SampleSiteBase, IAsyncDisposable
{
    /// <summary>How long the host gets to bind a socket and answer its landing page, and the seeder to finish.</summary>
    /// <remarks>
    /// Generous because the first start against an empty database is Marten building every table,
    /// function and index the sample domain declares and then running the seeder, on a container that
    /// may itself have started seconds ago.
    /// </remarks>
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(3);

    private SampleHost(SampleProcess process, string studioPath)
        : base(process) => StudioPath = studioPath;

    /// <inheritdoc />
    public override string StudioPath { get; }

    /// <summary>
    /// Starts the sample and waits until it answers.
    /// </summary>
    /// <param name="connectionString">The Postgres the sample store is pointed at.</param>
    /// <param name="studioPath"><c>--path</c>, or <see langword="null" /> for the sample's default, <c>/studio</c>.</param>
    /// <param name="allowDataGeneration">Whether to map the demo-data endpoints outside Development.</param>
    /// <param name="noDaemon">
    /// <c>--no-daemon</c>: host no async daemon, the shape of a production host whose projections run
    /// elsewhere - the configuration whose log a UI validation run reads for warnings.
    /// </param>
    /// <param name="environment">
    /// The host's environment: Development unless a test is about what a host outside it maps. Outside Development a
    /// build output has no static web assets, so only HTTP endpoints can be tested there, not the studio.
    /// </param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static async Task<SampleHost> StartAsync(
        string connectionString,
        string? studioPath = null,
        bool allowDataGeneration = false,
        bool noDaemon = false,
        string environment = "Development",
        CancellationToken cancellationToken = default)
    {
        // --path is the one switch that really is a --key value pair; the boolean ones are bare switches and consume nothing (see the sample's SampleOptions).
        List<string> arguments = studioPath is { Length: > 0 } ? ["--path", studioPath] : [];

        if (allowDataGeneration)
        {
            arguments.Add("--allow-data-generation");
        }

        if (noDaemon)
        {
            arguments.Add("--no-daemon");
        }

        SampleProcess process = await SampleProcess.StartAsync(
            Start(connectionString) with { Arguments = arguments },
            new Dictionary<string, string?> { ["ASPNETCORE_ENVIRONMENT"] = environment, ["DOTNET_ENVIRONMENT"] = environment },
            cancellationToken).ConfigureAwait(false);

        return new SampleHost(process, studioPath is { Length: > 0 } path ? "/" + path.Trim('/') : "/studio");
    }

    /// <summary>Runs the sample until it exits by itself, for a start it is expected to refuse: the exit code, and everything it wrote.</summary>
    /// <param name="connectionString">The database it is pointed at.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static Task<(int ExitCode, string Output)> RunToExitAsync(string connectionString, CancellationToken cancellationToken = default) =>
        SampleProcess.RunToExitAsync(Start(connectionString), cancellationToken: cancellationToken);

    /// <summary>
    /// Waits until the sample's seeder has written its documents.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Marten's <c>InitializeWith</c> runs from a hosted service, and so does Kestrel, so the landing
    /// page can answer before the store has any rows in it. A scenario that asserted "the grid has rows"
    /// against a store that was still being seeded would fail about one run in ten, which is the worst
    /// kind of test. Wait on the condition, never on a bare <c>Task.Delay</c>.
    /// </para>
    /// <para>
    /// <b>Both halves, documents and events.</b> The seeder writes its documents before it appends its
    /// streams, and the Overview's tiles read "unknown" rather than a number for a database whose event
    /// tables do not exist yet — which is correct behaviour and was a real intermittent failure here
    /// until this waited for the second half too. It matters more than it looks: the studio caches a
    /// table's physical columns per database for the life of the process, so a page opened before the
    /// event store existed can keep answering "no event storage" long after it does.
    /// </para>
    /// <para>
    /// <b>And the relational demo.</b> The seeder applies the <c>quartz</c> and <c>legacy</c> schemas
    /// last, in one transaction, after the documents; <c>quartz.qrtz_triggers</c> having rows is the
    /// sign that transaction committed, so a scenario that browses those schemas never meets them half
    /// made - or, before the commit, not there at all.
    /// </para>
    /// </remarks>
    /// <param name="connectionString">The Postgres the sample store is pointed at.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static async Task WaitForSeedAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(StartTimeout);

        string[] tables = ["studio_sample.mt_doc_customer", "studio_sample_events.mt_events", "quartz.qrtz_triggers"];

        foreach (string table in tables)
        {
            while (true)
            {
                timeout.Token.ThrowIfCancellationRequested();

                try
                {
                    await using var connection = new NpgsqlConnection(connectionString);
                    await connection.OpenAsync(timeout.Token).ConfigureAwait(false);

                    await using var command = new NpgsqlCommand("select count(*) from " + table, connection);

                    object? count = await command.ExecuteScalarAsync(timeout.Token).ConfigureAwait(false);

                    if (Convert.ToInt64(count, CultureInfo.InvariantCulture) > 0)
                    {
                        break;
                    }
                }
                catch (PostgresException exception) when (
                    exception.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.InvalidSchemaName)
                {
                    // Marten has not created the schema or the table yet.
                }

                await Task.Delay(TimeSpan.FromMilliseconds(250), timeout.Token).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => Process.DisposeAsync();

    private static SampleStart Start(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        return new SampleStart("DataStudio.Sample.Marten")
        {
            StartTimeout = StartTimeout,
            Environment = new Dictionary<string, string?> { ["ConnectionStrings__Marten"] = connectionString },
        };
    }
}
