using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Components.Shared;
using DataStudio.Database.Services;
using DataStudio.Services;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Modules;

/// <summary>What the Connection and Storage pages read of a real database: its files from the file system, its settings and pages through the guarded connection, behind the scope policy alone.</summary>
public class SqlitePageReadersTests
{
    private static ServiceProvider Host(
        string connectionString,
        Action<SqliteOptions>? configure = null,
        Action<IServiceCollection>? register = null,
        SqliteTestDataSource? source = null,
        Func<SqliteTestDataSource>? factory = null) =>
        SqliteHost.Build(
            options =>
            {
                options.AddDataSource("db", _ => factory?.Invoke() ?? source ?? new SqliteTestDataSource(connectionString));
                configure?.Invoke(options);
            },
            register);

    private static StudioScope Db(string key = "db") => new(key, key, null);

    private static readonly Action<SqliteOptions> Browse = static options => options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };

    private static async Task<T> With<T>(ServiceProvider host, Func<IServiceProvider, Task<T>> read)
    {
        using IServiceScope scope = host.CreateScope();
        return await read(scope.ServiceProvider);
    }

    private static Task<SqliteConnectionRead> Connection(ServiceProvider host, string key = "db") =>
        With(host, services => services.GetRequiredService<ISqliteConnectionReader>().ReadAsync(Db(key), TestContext.Current.CancellationToken));

    private static Task<SqliteStorageRead> Storage(ServiceProvider host, string key = "db") =>
        With(host, services => services.GetRequiredService<ISqliteStorageReader>().ReadAsync(Db(key), TestContext.Current.CancellationToken));

    private static Task<SqliteTableSizesRead> Measure(ServiceProvider host, string key = "db") =>
        With(host, services => services.GetRequiredService<ISqliteStorageReader>().MeasureTablesAsync(Db(key), TestContext.Current.CancellationToken));

    // ---------------------------------------------------------------------------------------------------------------
    // Connection.

    [Fact]
    public async Task The_connection_page_reads_the_files_own_settings_and_the_library()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder, wal: true);

        using (SqliteConnection host = new(TestDatabase.HostString(path)))
        {
            host.Open();
            TestDatabase.Execute(host, "PRAGMA user_version = 42");
            TestDatabase.Execute(host, "PRAGMA application_id = 1234");
        }

        using ServiceProvider services = Host(TestDatabase.HostString(path));

        SqliteConnectionRead read = await Connection(services);

        read.Refusal.Should().BeNull();
        read.Failure.Should().BeNull();
        read.Name.Should().Be("db");

        SqliteConnectionFacts facts = read.Facts!;
        facts.PageSize.Should().BeGreaterThan(0);
        facts.AutoVacuum.Should().Be("none");
        facts.Encoding.Should().Be("UTF-8");
        facts.UserVersion.Should().Be(42);
        facts.ApplicationId.Should().Be(1234);
        facts.JournalMode.Should().Be("wal", "WAL is a property of the file");
        facts.SqliteVersion.Should().MatchRegex(@"^\d+\.\d+\.\d+");
        facts.SourceId.Should().NotBeNullOrWhiteSpace();
        facts.CompileOptions.Should().NotBeEmpty();

        read.Description!.Path.Should().Be(path);
        read.Description.Keywords.Single(static x => x.Keyword == "Data Source").Value.Should().Be(path);
        read.Description.Keywords.Single(static x => x.Keyword == "Pooling").Value.Should().Be("False");
        read.Notices.Select(static x => x.Id).Should().Equal(
            SqliteLibrary.IsBelowCve20256965Fix(facts.SqliteVersion) ? [SqliteConnectionNotices.OldLibraryId] : Array.Empty<string>(),
            "the bundled library decides whether the old-library notice is there");
    }

    [Fact]
    public async Task A_rollback_journal_is_reported_as_the_mode_the_studios_own_connection_found()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder, wal: false);
        using ServiceProvider services = Host(TestDatabase.HostString(path));

        (await Connection(services)).Facts!.JournalMode.Should().Be("delete");
    }

    [Fact]
    public async Task The_connection_string_is_described_and_never_handed_to_the_page()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        using ServiceProvider services = Host(TestDatabase.HostString(path) + ";Foreign Keys=True;Default Timeout=9");

        SqliteConnectionRead read = await Connection(services);

        read.Description!.Keywords.Single(static x => x.Keyword == "Foreign Keys").Should().Be(new ConnectionKeywordRow("Foreign Keys", "True", true, "not set"));
        read.Description.Keywords.Single(static x => x.Keyword == "Default Timeout").Value.Should().Be("9");
        read.ToString().Should().NotContain("Pooling=False;", "no connection string is on the read, only settings");
    }

    [Fact]
    public async Task A_file_that_is_not_there_is_a_sentence_on_the_page_with_the_settings_still_described_and_nothing_is_created()
    {
        using TempFolder folder = new();
        string path = folder.File("missing.db");
        using ServiceProvider services = Host(TestDatabase.HostString(path));

        SqliteConnectionRead read = await Connection(services);

        read.Facts.Should().BeNull();
        read.Failure.Should().Be("The database could not be read: The database file does not exist yet, and looking creates nothing.");
        read.Failure.Should().NotContain(folder.Path, "a visitor may not be allowed to see the path (D33)");
        read.Description!.Path.Should().Be(path);
        File.Exists(path).Should().BeFalse("the studio's connection is read-only and never creates a file");
    }

    [Fact]
    public async Task A_shared_memory_database_carries_the_locking_notice_and_is_read_through_the_shared_cache()
    {
        string name = "conn-" + Guid.NewGuid().ToString("N");
        string connectionString = "Data Source=" + name + ";Mode=Memory;Cache=Shared;Pooling=False";

        using SqliteConnection keeper = new(connectionString);
        keeper.Open();
        TestDatabase.Execute(keeper, "CREATE TABLE m (id INTEGER PRIMARY KEY)");

        using ServiceProvider services = Host(connectionString, options => options.QueryTimeout = TimeSpan.FromSeconds(12));

        SqliteConnectionRead read = await Connection(services);

        read.Facts.Should().NotBeNull();
        read.Description!.SharedMemory.Should().BeTrue();
        read.Description.Path.Should().Be(name);
        read.Notices.Should().Contain(static x => x.Id == SqliteConnectionNotices.SharedMemoryId)
            .Which.Text.Should().Contain("SQLITE_LOCKED").And.Contain("QueryTimeout (12 s)");
    }

    [Fact]
    public async Task The_connection_page_is_read_through_the_studios_own_connection_never_one_of_the_hosts()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        SqliteTestDataSource source = new(TestDatabase.HostString(path));
        using ServiceProvider services = Host(string.Empty, source: source);

        (await Connection(services)).Facts.Should().NotBeNull();
        source.Created.Should().Be(1, "the registry asks the host's data source once, for its kind; the read is the studio's own");
    }

    [Fact]
    public async Task A_scope_the_policy_refuses_is_a_refusal_sentence_and_reads_nothing()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        int factoryCalls = 0;

        using ServiceProvider services = SqliteHost.Build(
            options =>
            {
                Browse(options);
                options.SourceAuthorizationPolicy = "no";
                options.AddDataSource("db", _ =>
                {
                    Interlocked.Increment(ref factoryCalls);
                    return new SqliteTestDataSource(TestDatabase.HostString(path));
                });
            },
            register => register.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false)));

        SqliteConnectionRead connection = await Connection(services);
        SqliteStorageRead storage = await Storage(services);
        SqliteTableSizesRead sizes = await Measure(services);

        connection.Refusal.Should().Be(SqliteWords.ConnectionNotAuthorized);
        storage.Refusal.Should().Be(SqliteWords.StorageNotAuthorized);
        sizes.Refusal.Should().Be(SqliteWords.StorageNotAuthorized);
        (connection.Facts, storage.Facts, sizes.Tables).Should().Be((null, null, null));
        factoryCalls.Should().Be(0, "the policy is asked before anything of the source is looked up");
    }

    [Fact]
    public async Task A_source_that_is_not_registered_is_a_sentence_and_not_an_exception()
    {
        using TempFolder folder = new();
        using ServiceProvider services = Host(TestDatabase.HostString(TestDatabase.Create(folder)), Browse);

        (await Connection(services, "elsewhere")).Refusal.Should().NotBeNullOrWhiteSpace();
        (await Storage(services, "elsewhere")).Refusal.Should().NotBeNullOrWhiteSpace();
        (await Measure(services, "elsewhere")).Refusal.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task A_write_policy_that_refuses_everything_changes_nothing_because_neither_read_asks_it()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        using ServiceProvider services = Host(
            TestDatabase.HostString(path),
            options =>
            {
                options.SourceAuthorizationPolicy = "yes";
                options.WriteAuthorizationPolicy = "no";
            },
            register => register.AddAuthorizationBuilder()
                .AddPolicy("yes", static policy => policy.RequireAssertion(static _ => true))
                .AddPolicy("no", static policy => policy.RequireAssertion(static _ => false)));

        (await Connection(services)).Facts.Should().NotBeNull();
        (await Storage(services)).Facts.Should().NotBeNull();
    }

    [Fact]
    public async Task Neither_page_read_writes_an_audit_entry()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        using ServiceProvider services = Host(TestDatabase.HostString(path), options => options.Capabilities = SqliteCapabilities.All());

        using IServiceScope scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ISqliteConnectionReader>().ReadAsync(Db(), TestContext.Current.CancellationToken);
        await scope.ServiceProvider.GetRequiredService<ISqliteStorageReader>().ReadAsync(Db(), TestContext.Current.CancellationToken);

        scope.ServiceProvider.GetRequiredService<StudioActivity>().GetLatest().Should().BeEmpty("neither page's own read is a read authorized like a write (hard rule 5)");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Measuring the tables: a read authorized like a write (hard rule 5).

    private static IReadOnlyList<StudioActionLogEntry> Audit(ServiceProvider host) => host.GetRequiredService<StudioActionLogService>().GetLatest();

    [Fact]
    public async Task Measuring_without_the_capability_is_refused_in_the_service_names_the_option_and_is_audited_before_the_source_is_touched()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        int factoryCalls = 0;

        using ServiceProvider services = Host(
            string.Empty,
            source: null,
            configure: null,
            register: null,
            factory: () =>
            {
                Interlocked.Increment(ref factoryCalls);
                return new SqliteTestDataSource(TestDatabase.HostString(path));
            });

        SqliteTableSizesRead sizes = await Measure(services);

        sizes.Tables.Should().BeNull();
        sizes.Refusal.Should().Be(SqliteWords.MeasureCapabilityOff("SqliteOptions.Capabilities.BrowseDatabase")).And.Contain("SqliteOptions.Capabilities.BrowseDatabase");
        factoryCalls.Should().Be(0, "the capability is asked before anything of the source is looked up");

        StudioActionLogEntry entry = Audit(services).Should().ContainSingle().Subject;
        (entry.Action, entry.Outcome, entry.Capability).Should().Be((SqliteWords.MeasureAction, StudioActionOutcome.Refused, "BrowseDatabase"));
    }

    [Fact]
    public async Task Measuring_while_a_read_only_switch_is_on_is_refused_and_audited_even_with_the_capability()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        using ServiceProvider services = Host(TestDatabase.HostString(path), options =>
        {
            options.Capabilities = SqliteCapabilities.All();
            options.ReadOnly = true;
        });

        SqliteTableSizesRead sizes = await Measure(services);

        sizes.Tables.Should().BeNull();
        sizes.Refusal.Should().Contain("SqliteOptions.ReadOnly");
        Audit(services).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task A_measurement_is_audited_as_a_BrowseDatabase_read_and_the_entry_names_the_database_and_never_the_connection_string()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        using ServiceProvider services = Host(TestDatabase.HostString(path) + ";Password=hunter2", Browse);

        SqliteTableSizesRead sizes = await Measure(services);

        if (sizes.Tables is null)
        {
            sizes.Failure.Should().NotBeNull("a library without dbstat says so");
        }

        StudioActionLogEntry entry = Audit(services).Should().ContainSingle().Subject;
        entry.Action.Should().Be(SqliteWords.MeasureAction);
        entry.Capability.Should().Be("BrowseDatabase");
        entry.Target.Should().Be("db");
        entry.Outcome.Should().Be(sizes.Tables is not null ? StudioActionOutcome.Succeeded : StudioActionOutcome.Failed, "a library without dbstat is a read that was attempted and could not be made");

        string everything = entry.Action + entry.Target + entry.Message + entry.Scope.Title + string.Join(' ', entry.Scope.Label);
        everything.Should().NotContain("hunter2").And.NotContain(path).And.NotContain("Password");
    }

    [Fact]
    public async Task A_measurement_the_source_policy_refuses_is_audited_and_the_write_policy_is_never_asked()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        int writePolicyAsked = 0;

        using ServiceProvider services = SqliteHost.Build(
            options =>
            {
                Browse(options);
                options.SourceAuthorizationPolicy = "no";
                options.WriteAuthorizationPolicy = "write";
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)));
            },
            register => register.AddAuthorizationBuilder()
                .AddPolicy("no", static policy => policy.RequireAssertion(static _ => false))
                .AddPolicy("write", policy => policy.RequireAssertion(_ =>
                {
                    Interlocked.Increment(ref writePolicyAsked);
                    return true;
                })));

        SqliteTableSizesRead sizes = await Measure(services);

        sizes.Refusal.Should().Be(SqliteWords.StorageNotAuthorized).And.Contain("SqliteOptions.SourceAuthorizationPolicy");
        writePolicyAsked.Should().Be(0);
        Audit(services).Should().ContainSingle().Which.Should().Match<StudioActionLogEntry>(x => x.Outcome == StudioActionOutcome.Refused && x.Capability == "BrowseDatabase" && x.Action == SqliteWords.MeasureAction);
    }

    [Fact]
    public async Task A_measurement_the_write_policy_refuses_is_audited_while_the_pages_own_reads_still_pass()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        using ServiceProvider services = Host(
            TestDatabase.HostString(path),
            options =>
            {
                Browse(options);
                options.SourceAuthorizationPolicy = "yes";
                options.WriteAuthorizationPolicy = "no";
            },
            register => register.AddAuthorizationBuilder()
                .AddPolicy("yes", static policy => policy.RequireAssertion(static _ => true))
                .AddPolicy("no", static policy => policy.RequireAssertion(static _ => false)));

        (await Storage(services)).Facts.Should().NotBeNull("the page's own reads are behind the source policy alone");

        SqliteTableSizesRead sizes = await Measure(services);

        sizes.Tables.Should().BeNull();
        sizes.Refusal.Should().Be(SqliteWords.MeasureNotAuthorized).And.Contain("SqliteOptions.WriteAuthorizationPolicy");
        Audit(services).Should().ContainSingle().Which.Should().Match<StudioActionLogEntry>(x => x.Outcome == StudioActionOutcome.Refused && x.Capability == "BrowseDatabase");
    }

    /// <summary>Task 5f37: a link may spell the source in another case. The entry and its target name the registered one, once the scope resolved and where the policy refused only that name.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_measurement_is_audited_under_the_registered_name_whatever_the_link_spelled(bool refused)
    {
        using TempFolder folder = new();
        using ServiceProvider services = Host(
            TestDatabase.HostString(TestDatabase.Create(folder)),
            options =>
            {
                Browse(options);
                options.SourceAuthorizationPolicy = refused ? "not-db" : null;
            },
            register => register.AddAuthorizationBuilder()
                .AddPolicy("not-db", static policy => policy.RequireAssertion(static context => context.Resource is SqliteResource { Database: not "db" })));

        SqliteTableSizesRead sizes = await Measure(services, "DB");

        (sizes.Refusal is not null).Should().Be(refused);
        StudioActionLogEntry entry = Audit(services).Should().ContainSingle().Subject;
        entry.Scope.Value.Should().Be(new DatabaseAuditScope("db", "db", null));
        entry.Target.Should().Be("db");
    }

    [Fact]
    public async Task A_cancelled_measurement_is_audited_once_as_not_succeeded_and_rethrows()
    {
        using TempFolder folder = new();
        using ServiceProvider services = Host(TestDatabase.HostString(TestDatabase.Create(folder)), Browse);
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        Func<Task> measure = () => With(services, scope => scope.GetRequiredService<ISqliteStorageReader>().MeasureTablesAsync(Db(), cancelled.Token));

        await measure.Should().ThrowAsync<OperationCanceledException>("the page ignores a cancellation of its own");

        StudioActionLogEntry entry = Audit(services).Should().ContainSingle("the visitor had already begun to read the file").Subject;
        (entry.Action, entry.Outcome, entry.Message, entry.Capability).Should().Be((SqliteWords.MeasureAction, StudioActionOutcome.Failed, "cancelled", "BrowseDatabase"));
        entry.Target.Should().Be("db");
    }

    [Fact]
    public async Task A_measurement_of_a_source_that_is_not_there_is_an_audited_failure()
    {
        using TempFolder folder = new();
        using ServiceProvider services = Host(TestDatabase.HostString(TestDatabase.Create(folder)), Browse);

        (await Measure(services, "elsewhere")).Refusal.Should().NotBeNullOrWhiteSpace();

        Audit(services).Should().ContainSingle().Which.Should().Match<StudioActionLogEntry>(x => x.Outcome == StudioActionOutcome.Failed && x.Capability == "BrowseDatabase");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Storage.

    [Fact]
    public async Task The_storage_page_measures_the_files_from_the_file_system_and_the_pages_from_the_header()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder, wal: true);

        // A host's connection that stays open keeps the -wal and -shm files.
        using SqliteConnection host = new(TestDatabase.HostString(path));
        host.Open();
        TestDatabase.Execute(host, "INSERT INTO o (name) VALUES ('two')");

        using ServiceProvider services = Host(TestDatabase.HostString(path));

        SqliteStorageRead read = await Storage(services);

        read.Failure.Should().BeNull();
        read.InMemory.Should().BeFalse();
        read.DataSource.Should().Be(path);
        read.FileBytes.Should().Be(new FileInfo(path).Length).And.BeGreaterThan(0);
        read.WalBytes.Should().Be(new FileInfo(path + "-wal").Length).And.BeGreaterThan(0);
        read.ShmBytes.Should().Be(new FileInfo(path + "-shm").Length).And.BeGreaterThan(0);

        SqliteStorageFacts facts = read.Facts!;
        facts.PageSize.Should().BeGreaterThan(0);
        facts.PageCount.Should().BeGreaterThan(0);
        facts.FreelistCount.Should().Be(0);
        facts.PageBytes.Should().Be(facts.PageSize * facts.PageCount);
        facts.FreeBytes.Should().Be(0);
        facts.AutoVacuum.Should().Be("none");
    }

    [Fact]
    public async Task The_files_are_measured_where_sqlite_says_main_is_never_where_the_hosts_data_source_resolves_to()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder, name: "my db.db", wal: true);

        // A URI with an escape in it: the host's Data Source, read as a path, names a file that is not there; SQLite decodes it and reports the real one, absolute.
        string uri = "Data Source=file:///" + folder.Slashed.TrimStart('/') + "/my%20db.db;Pooling=False";

        using SqliteConnection host = new(TestDatabase.HostString(path));
        host.Open();
        TestDatabase.Execute(host, "INSERT INTO o (name) VALUES ('two')");

        using ServiceProvider services = Host(uri);

        SqliteStorageRead read = await Storage(services);

        read.Failure.Should().BeNull();
        read.Facts!.FilePath.Should().Be(path, "what PRAGMA database_list says: absolute, and decoded");
        read.FileBytes.Should().Be(new FileInfo(path).Length).And.BeGreaterThan(0);
        read.WalBytes.Should().Be(new FileInfo(path + "-wal").Length);
    }

    [Fact]
    public async Task A_relative_data_source_is_measured_at_the_absolute_path_sqlite_resolved()
    {
        string name = "relative-" + Guid.NewGuid().ToString("N") + ".db";
        string absolute = Path.GetFullPath(name);

        try
        {
            using (SqliteConnection host = new("Data Source=" + name + ";Pooling=False"))
            {
                host.Open();
                TestDatabase.Execute(host, "CREATE TABLE r (id INTEGER PRIMARY KEY)");
            }

            using ServiceProvider services = Host("Data Source=" + name + ";Pooling=False");

            SqliteStorageRead read = await Storage(services);

            read.Facts!.FilePath.Should().Be(absolute);
            read.FileBytes.Should().Be(new FileInfo(absolute).Length).And.BeGreaterThan(0);
        }
        finally
        {
            File.Delete(absolute);
        }
    }

    [Fact]
    public async Task Free_pages_are_counted_in_pages_and_in_bytes()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        using (SqliteConnection host = new(TestDatabase.HostString(path)))
        {
            host.Open();
            TestDatabase.Execute(host, "CREATE TABLE big (id INTEGER PRIMARY KEY, body BLOB)");

            for (int i = 0; i < 20; i++)
            {
                TestDatabase.Execute(host, "INSERT INTO big (body) VALUES (randomblob(8000))");
            }

            TestDatabase.Execute(host, "DELETE FROM big");
        }

        using ServiceProvider services = Host(TestDatabase.HostString(path));

        SqliteStorageFacts facts = (await Storage(services)).Facts!;

        facts.FreelistCount.Should().BeGreaterThan(10, "twenty 8 kB values freed and not vacuumed");
        facts.FreeBytes.Should().Be(facts.FreelistCount * facts.PageSize);
        facts.FreeBytes.Should().BeLessThan(facts.PageBytes);
    }

    [Fact]
    public async Task A_memory_database_has_no_file_and_its_size_is_its_page_count_times_its_page_size()
    {
        string name = "stor-" + Guid.NewGuid().ToString("N");
        string connectionString = "Data Source=" + name + ";Mode=Memory;Cache=Shared;Pooling=False";

        using SqliteConnection keeper = new(connectionString);
        keeper.Open();
        TestDatabase.Execute(keeper, "CREATE TABLE m (id INTEGER PRIMARY KEY)");

        using ServiceProvider services = Host(connectionString);

        SqliteStorageRead read = await Storage(services);

        read.InMemory.Should().BeTrue();
        read.FileBytes.Should().BeNull();
        read.WalBytes.Should().BeNull();
        read.ShmBytes.Should().BeNull();
        read.Facts!.FilePath.Should().BeEmpty("a memory database reports no path");
        read.Facts!.PageBytes.Should().Be(read.Facts.PageSize * read.Facts.PageCount).And.BeGreaterThan(0);
    }

    [Fact]
    public async Task A_missing_file_is_a_sentence_on_the_page_and_nothing_is_created()
    {
        using TempFolder folder = new();
        string path = folder.File("missing.db");
        using ServiceProvider services = Host(TestDatabase.HostString(path));

        SqliteStorageRead read = await Storage(services);

        read.Facts.Should().BeNull();
        read.FileBytes.Should().BeNull();
        read.Failure.Should().Be("The database could not be read: The database file does not exist yet, and looking creates nothing.");
        File.Exists(path).Should().BeFalse();
    }

    [Fact]
    public async Task The_dbstat_probe_follows_the_libraries_compile_options_and_measuring_without_it_says_so()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        using ServiceProvider services = Host(TestDatabase.HostString(path), Browse);

        bool compiledIn;
        using (SqliteConnection connection = new(TestDatabase.HostString(path)))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "PRAGMA compile_options";
            using SqliteDataReader reader = command.ExecuteReader();
            List<string> options = [];
            while (reader.Read())
            {
                options.Add(reader.GetString(0));
            }

            compiledIn = options.Contains(SqlitePageQueries.DbstatCompileOption);
        }

        (await Storage(services)).Facts!.HasDbstat.Should().Be(compiledIn);

        SqliteTableSizesRead sizes = await Measure(services);

        if (compiledIn)
        {
            sizes.Failure.Should().BeNull();
            sizes.Tables!.Select(static x => x.Name).Should().Contain(["o", "t"]);
            sizes.Tables!.Single(static x => x.Name == "t").Indexes.Should().Be(1);
        }
        else
        {
            sizes.Tables.Should().BeNull();
            sizes.Failure.Should().Be(SqliteWords.NoDbstat).And.Contain("SQLITE_ENABLE_DBSTAT_VTAB");
        }
    }

    [Fact]
    public async Task The_schema_and_table_list_reads_of_the_table_sizing_pass_the_guard_on_any_library()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        SqliteStatementRunner runner = new(TimeSpan.FromSeconds(30));
        (IReadOnlyList<SqliteSchemaObject> objects, IReadOnlyDictionary<string, string> kinds, string version) = await runner.RunAsync(
            TestDatabase.HostString(path),
            static connection =>
            {
                string version = SqlitePageQueries.ReadStorageFacts(connection).SqliteVersion;
                return (SqlitePageQueries.ReadSchemaObjects(connection), SqlitePageQueries.ReadTableKinds(connection, version), version);
            },
            TestContext.Current.CancellationToken);

        objects.Select(static x => (x.Type, x.Name, x.TableName)).Should().Contain([("table", "o", "o"), ("table", "t", "t"), ("index", "ix_t_x", "t")]);

        if (SqliteLibrary.TryParseVersion(version, out Version? parsed) && parsed >= SqlitePageQueries.TableListSince)
        {
            kinds.Should().Contain(new KeyValuePair<string, string>("t", "table"));
        }
        else
        {
            kinds.Should().BeEmpty("a library before 3.37 has no pragma_table_list");
        }
    }
}
