using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Modules;

/// <summary>
/// What the overview reads of a database: its file as the host named it, its size and its write-ahead log's from the file system, and its storage and objects through the
/// guarded connection - behind the scope policy alone, and never anything of a row.
/// </summary>
public class SqliteOverviewReaderTests
{
    private static ServiceProvider Host(string path, Action<SqliteOptions>? configure = null, Action<IServiceCollection>? register = null) =>
        SqliteHost.Build(
            options =>
            {
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)));
                configure?.Invoke(options);
            },
            register);

    private static async Task<SqliteOverviewRead> ReadAsync(ServiceProvider host, string source = "db")
    {
        using IServiceScope scope = host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISqliteOverviewReader>().ReadAsync(new StudioScope(source, source, null), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task It_reads_the_files_storage_and_objects()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        using ServiceProvider host = Host(path);

        SqliteOverviewRead read = await ReadAsync(host);

        read.Failure.Should().BeNull();
        read.DataSource.Should().Be(path, "the file as the host named it");
        read.InMemory.Should().BeFalse();
        read.FileBytes.Should().Be(new FileInfo(path).Length).And.BeGreaterThan(0);
        read.WalBytes.Should().BeNull("a database in the delete journal mode has no -wal file");

        SqliteOverviewFacts facts = read.Facts!;
        facts.PageSize.Should().BeGreaterThan(0);
        facts.PageCount.Should().Be(new FileInfo(path).Length / facts.PageSize);
        facts.FreelistCount.Should().Be(0);
        facts.JournalMode.Should().Be("delete");
        facts.AutoVacuum.Should().Be("none");
        facts.UserVersion.Should().Be(0);
        facts.SqliteVersion.Should().MatchRegex(@"^\d+\.\d+\.\d+");
        (facts.Tables, facts.Views, facts.Indexes, facts.Triggers).Should().Be((2, 0, 1, 0), "o and t, ix_t_x, and no automatic index or sqlite_ object is counted");
    }

    [Fact]
    public async Task It_counts_views_and_triggers_and_reads_the_user_version_and_the_auto_vacuum_mode()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        using (SqliteConnection connection = new(TestDatabase.HostString(path)))
        {
            connection.Open();
            TestDatabase.Execute(connection, "CREATE VIEW v AS SELECT id FROM t");
            TestDatabase.Execute(connection, "CREATE TRIGGER trg AFTER INSERT ON o BEGIN SELECT 1; END");
            TestDatabase.Execute(connection, "CREATE TABLE u (id INTEGER PRIMARY KEY, code TEXT UNIQUE)");
            TestDatabase.Execute(connection, "PRAGMA user_version = 42");
        }

        using ServiceProvider host = Host(path);

        SqliteOverviewFacts facts = (await ReadAsync(host)).Facts!;

        facts.UserVersion.Should().Be(42);
        (facts.Tables, facts.Views, facts.Indexes, facts.Triggers).Should().Be((3, 1, 1, 1), "the unique constraint's automatic index is SQLite's, not the host's");
    }

    [Fact]
    public async Task It_measures_the_write_ahead_log_beside_the_file()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder, wal: true);

        // A host's connection that stays open keeps the -wal file with its frames; the studio's own connection is a second one, which does not disturb it.
        using SqliteConnection host = new(TestDatabase.HostString(path));
        host.Open();
        TestDatabase.Execute(host, "INSERT INTO o (name) VALUES ('two')");

        using ServiceProvider services = Host(path);

        SqliteOverviewRead read = await ReadAsync(services);

        read.Facts!.JournalMode.Should().Be("wal");
        File.Exists(path + "-wal").Should().BeTrue();
        read.WalBytes.Should().Be(new FileInfo(path + "-wal").Length).And.BeGreaterThan(0);
    }

    /// <summary>
    /// REVIEW-2A, finding 8: the size is the file SQLite opened, at the path it reports, not the host's <c>Data Source</c> resolved against this process's directory - a
    /// <c>file:</c> URI (percent-encoded, with a space in the folder's name) names the file the library resolves, not a path <c>FileInfo</c> can read.
    /// </summary>
    [Fact]
    public async Task The_size_is_that_of_the_file_sqlite_opened_whatever_the_host_wrote_for_its_data_source()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder, name: "a host file.db");
        string uri = new Uri(path).AbsoluteUri;
        uri.Should().Contain("%20", "the premise: the host's text is not a path");
        using ServiceProvider host = SqliteHost.Build(options => options.AddDataSource("db", _ => new SqliteTestDataSource("Data Source=" + uri + ";Pooling=False")));

        SqliteOverviewRead read = await ReadAsync(host);

        read.Failure.Should().BeNull();
        read.Facts!.MainFile.Should().Be(path, "SQLite reports the absolute path it opened");
        read.FileBytes.Should().Be(new FileInfo(path).Length).And.BeGreaterThan(0);
    }

    [Fact]
    public async Task A_file_the_host_named_that_is_not_there_is_a_failure_on_the_page_and_nothing_is_created()
    {
        using TempFolder folder = new();
        string path = folder.File("missing.db");
        using ServiceProvider host = Host(path);

        SqliteOverviewRead read = await ReadAsync(host);

        read.Facts.Should().BeNull();
        read.FileBytes.Should().BeNull();
        read.Failure.Should().Be("The database could not be read: The database file does not exist yet, and looking creates nothing.");
        read.Failure.Should().NotContain(folder.Path, "a visitor may not be allowed to see the path (D33)");
        File.Exists(path).Should().BeFalse("the studio's connection is read-only and never creates a file");
    }

    [Fact]
    public async Task It_reads_through_the_studios_own_connection_never_one_of_the_hosts()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        SqliteTestDataSource source = new(TestDatabase.HostString(path));
        using ServiceProvider host = SqliteHost.Build(o => o.AddDataSource("db", _ => source));

        (await ReadAsync(host)).Facts.Should().NotBeNull();

        source.Created.Should().Be(1, "the registry asks the host's data source once, for its kind: a connection made and disposed without opening; the read is the studio's own");
    }

    [Fact]
    public async Task A_policy_that_refuses_the_scope_reads_nothing()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        int factoryCalls = 0;

        using ServiceProvider host = SqliteHost.Build(
            options =>
            {
                options.SourceAuthorizationPolicy = "no";
                options.AddDataSource("db", _ =>
                {
                    Interlocked.Increment(ref factoryCalls);
                    return new SqliteTestDataSource(TestDatabase.HostString(path));
                });
            },
            services => services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false)));

        await FluentActions.Awaiting(() => ReadAsync(host)).Should().ThrowAsync<StudioNotAuthorizedException>();

        factoryCalls.Should().Be(0, "the policy is asked before anything of the source is looked up");
    }

    private static bool BrokenHandler() => throw new InvalidOperationException("SENTINEL-sqlite-handler-secret");

    /// <summary>Packet 960-H: a source policy whose handler throws has allowed nothing - the same refusal, and nothing of the source looked up.</summary>
    [Fact]
    public async Task A_policy_whose_handler_throws_is_a_refusal_and_reads_nothing()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        int factoryCalls = 0;

        using ServiceProvider host = SqliteHost.Build(
            options =>
            {
                options.SourceAuthorizationPolicy = "broken";
                options.AddDataSource("db", _ =>
                {
                    Interlocked.Increment(ref factoryCalls);
                    return new SqliteTestDataSource(TestDatabase.HostString(path));
                });
            },
            services => services.AddAuthorizationBuilder().AddPolicy(
                "broken",
                static policy => policy.RequireAssertion(static _ => BrokenHandler())));

        StudioNotAuthorizedException refused = (await FluentActions.Awaiting(() => ReadAsync(host)).Should().ThrowAsync<StudioNotAuthorizedException>()).Which;

        refused.Message.Should().NotContain("SENTINEL");
        factoryCalls.Should().Be(0, "the policy is asked before anything of the source is looked up");
    }

    [Fact]
    public async Task The_scope_policy_alone_decides_and_no_capability_is_asked()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        // A write policy that refuses everything: the overview is not a read authorized like a write (hard rule 5), so it never asks it.
        using ServiceProvider host = Host(
            path,
            options =>
            {
                options.SourceAuthorizationPolicy = "yes";
                options.WriteAuthorizationPolicy = "no";
            },
            services => services.AddAuthorizationBuilder()
                .AddPolicy("yes", static policy => policy.RequireAssertion(static _ => true))
                .AddPolicy("no", static policy => policy.RequireAssertion(static _ => false)));

        (await ReadAsync(host)).Facts.Should().NotBeNull();
    }

    [Fact]
    public async Task A_scope_that_names_a_tenant_is_refused_as_an_unknown_one()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        using ServiceProvider host = Host(path);
        using IServiceScope scope = host.CreateScope();

        // The reader drops a tenant (a database has none); the resolver of the scope the page asks with refuses one, as it does for every database module.
        await FluentActions.Awaiting(() => scope.ServiceProvider.GetRequiredService<StudioSourceResolver>().ResolveAsync(new StudioScope("db", "db", "tenant"), null, TestContext.Current.CancellationToken).AsTask())
            .Should().ThrowAsync<KeyNotFoundException>().WithMessage("*the SQLite module's sources have no tenants*");
    }

    [Fact]
    public async Task An_unknown_source_is_refused_without_a_read()
    {
        using TempFolder folder = new();
        using ServiceProvider host = Host(TestDatabase.Create(folder));

        await FluentActions.Awaiting(() => ReadAsync(host, "elsewhere")).Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task A_shared_cache_memory_database_has_no_file_to_measure()
    {
        string name = "overview-" + Guid.NewGuid().ToString("N");
        string connectionString = "Data Source=" + name + ";Mode=Memory;Cache=Shared;Pooling=False";

        // The host's own connection keeps the memory database alive for as long as the test reads it.
        using SqliteConnection keeper = new(connectionString);
        keeper.Open();
        TestDatabase.Execute(keeper, "CREATE TABLE m (id INTEGER PRIMARY KEY)");

        using ServiceProvider host = SqliteHost.Build(o => o.AddDataSource("db", _ => new SqliteTestDataSource(connectionString)));

        SqliteOverviewRead read = await ReadAsync(host);

        read.InMemory.Should().BeTrue();
        read.Facts!.MainFile.Should().BeEmpty("a memory database reports an empty path");
        read.FileBytes.Should().BeNull();
        read.WalBytes.Should().BeNull();
        read.Facts!.Tables.Should().Be(1);
    }
}
