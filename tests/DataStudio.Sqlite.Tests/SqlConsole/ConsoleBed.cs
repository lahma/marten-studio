using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Query;
using DataStudio.Services;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.SqlConsole;

/// <summary>
/// A host with the SQLite module and a database of real tables, signed in, with the console's capability on: the kit's real console service over the module's real engine, its audit ring
/// and its log captured, so a test reads what a visitor would read and what the application would be told.
/// </summary>
internal sealed class ConsoleBed : IAsyncDisposable
{
    private readonly BrowserDatabase database;
    private readonly IServiceScope scope;

    private ConsoleBed(SqliteComponentContext context, CapturingLoggerProvider logs, BrowserDatabase database)
    {
        Context = context;
        Logs = logs;
        this.database = database;
        scope = context.Services.CreateScope();
    }

    public SqliteComponentContext Context { get; }

    public CapturingLoggerProvider Logs { get; }

    /// <summary>The host's database file.</summary>
    public string Path => database.Path;

    /// <summary>The folder the database is in.</summary>
    public string Folder => System.IO.Path.GetDirectoryName(database.Path)!;

    public StudioScope StudioScope => Context.State.ActiveScope!;

    public IDatabaseConsoleService Service => scope.ServiceProvider.GetRequiredService<IDatabaseConsoleService>();

    /// <summary>What the audit ring holds, newest first.</summary>
    public IReadOnlyList<StudioActionLogEntry> Audit => Context.Services.GetRequiredService<StudioActionLogService>().GetLatest();

    /// <summary>Builds the bed.</summary>
    /// <param name="configure">The module's options, after the console's capability is on.</param>
    /// <param name="register">The host's own registrations, before the studio's.</param>
    /// <param name="runSql">Whether the console's capability is on.</param>
    public static async Task<ConsoleBed> CreateAsync(Action<SqliteOptions>? configure = null, Action<IServiceCollection>? register = null, bool runSql = true)
    {
        BrowserDatabase database = new(analyze: true);
        CapturingLoggerProvider logs = new();

        SqliteComponentContext context = new(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { RunSql = runSql };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(database.Path)));
                configure?.Invoke(options);
            },
            services =>
            {
                services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
                register?.Invoke(services);
            });

        await context.ReadyAsync();

        return new ConsoleBed(context, logs, database);
    }

    /// <summary>Runs <paramref name="statement" /> through the kit's service, as the page does.</summary>
    public Task<SqlConsoleResult> RunAsync(string statement, SqlExplain explain = SqlExplain.None, CancellationToken cancellationToken = default) =>
        Service.RunSqlAsync(StudioScope, new SqlConsoleRequest(statement) { Explain = explain }, cancellationToken);

    /// <summary>The bytes of the database and its sidecar files, and the names of every file beside it.</summary>
    public (IReadOnlyDictionary<string, string> Fingerprint, string[] Files) Snapshot() =>
        (TestDatabase.Fingerprint(Path), [.. Directory.GetFiles(Folder).Select(static x => System.IO.Path.GetFileName(x)).Order(StringComparer.Ordinal)]);

    /// <summary>Asserts that the database and every file beside it are as <see cref="Snapshot" /> found them.</summary>
    public void ShouldBeUnchanged(IReadOnlyDictionary<string, string> fingerprint, string[] files, string because = "")
    {
        (IReadOnlyDictionary<string, string> now, string[] filesNow) = Snapshot();

        filesNow.Should().Equal(files, because);
        now.Should().BeEquivalentTo(fingerprint, because);
    }

    public async ValueTask DisposeAsync()
    {
        scope.Dispose();
        await Context.DisposeAsync();
        database.Dispose();
    }
}
