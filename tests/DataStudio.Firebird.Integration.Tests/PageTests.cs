using System.Data.Common;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Marten.Tests.Support;
using DataStudio.Services;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>
/// What the overview, the connection page and the storage page read of a real server, as the database's owner and as a login that may only select, and the measure of the
/// tables.
/// </summary>
public abstract class PageTests(FirebirdServer server)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [FirebirdFact]
    public async Task The_overview_says_what_the_database_holds_to_the_owner_and_to_a_login_that_may_only_select()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "page_overview");

        foreach (string login in new[] { probe.Database.Owner, probe.Database.Reader })
        {
            await using PageHost host = await PageHost.CreateAsync(login);

            FirebirdPageRead<FirebirdOverviewFacts> read = await host.Get<IFirebirdOverviewReader>().ReadAsync(host.Scope, Token);

            read.Refusal.Should().BeNull();
            read.Failure.Should().BeNull();
            FirebirdOverviewFacts facts = read.Facts!;
            facts.ServerVersion.Major.Should().Be(probe.Major);
            facts.Database.Should().Be(probe.Database.Path);
            facts.PageSize.Should().Be(8192);
            facts.Bytes.Should().BeGreaterThan(0);
            facts.SqlDialect.Should().Be(3);
            facts.Owner.Should().Be(FirebirdServer.Owner);
            facts.Created.Should().NotBeNull();
            facts.CharacterSet.Should().NotBeNullOrEmpty();
            facts.Gap.NextTransaction.Should().BeGreaterThanOrEqualTo(facts.Gap.OldestTransaction);
            facts.Counts.Single(x => x.Kind == "tables").Count.Should().BeGreaterThan(3);
            facts.Counts.Single(x => x.Kind == "sequences").Count.Should().Be(1);
            facts.Counts.Single(x => x.Kind == "packages").Count.Should().Be(1);
        }
    }

    [FirebirdFact]
    public async Task The_connection_page_says_who_the_server_logged_in_and_whether_triggers_run()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateWithAsync(
            server,
            "page_session",
            "create trigger trg_connect active on connect as begin end",
            "create trigger trg_start active on transaction start as begin end",
            "create trigger trg_commit active on transaction commit as begin end",
            "create trigger trg_off inactive on connect as begin end",
            "grant select on t to user studio_ro");

        await using PageHost owner = await PageHost.CreateAsync(probe.Database.Owner);
        FirebirdConnectionFacts asOwner = (await owner.Get<IFirebirdConnectionReader>().ReadAsync(owner.Scope, Token)).Facts!;

        asOwner.Unanswered.Should().BeNull();
        asOwner.Server!.User.Should().Be(FirebirdServer.Owner);
        asOwner.Server.Role.Should().BeNull();
        asOwner.Server.Protocol.Should().StartWith("TCP");
        asOwner.Server.AuthMethod.Should().NotBeNullOrEmpty();
        asOwner.Server.ServerVersion.Major.Should().Be(probe.Major);
        asOwner.Server.WireEncrypted.HasValue.Should().Be(probe.Major >= 4);
        asOwner.Server.WireCompressed.HasValue.Should().Be(probe.Major >= 4);
        asOwner.Server.DatabaseTriggers.Should().Be(2, "the commit trigger does not run for a read, and the inactive one does not run at all");
        asOwner.Triggers.Should().Be(FirebirdTriggerState.Off);
        asOwner.Keywords!.Single(x => x.Keyword == "Password").Value.Should().Be("set");
        asOwner.Keywords!.Select(static x => x.Value).Should().NotContain(x => x.Contains("ownerpw", StringComparison.Ordinal));

        await using PageHost reader = await PageHost.CreateAsync(probe.Database.Reader);
        FirebirdConnectionFacts asReader = (await reader.Get<IFirebirdConnectionReader>().ReadAsync(reader.Scope, Token)).Facts!;

        asReader.Server!.User.Should().Be(FirebirdServer.Reader);
        asReader.Triggers.Should().Be(FirebirdTriggerState.Fire, "a login that only selects may not switch database triggers off");
        asReader.Server.DatabaseTriggers.Should().Be(2);
    }

    [FirebirdFact]
    public async Task The_storage_page_reads_settings_indexes_and_formats_as_the_owner_and_as_a_login_that_may_only_select()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateWithAsync(
            server,
            "page_storage",
            "create table w (id int not null, kind int, v int)",
            "create index ix_w_kind on w (kind)",
            "create index ix_w_id on w (id)",
            "create index ix_w_v on w (v)",
            "create index ix_w_never on w (kind, id)",
            "alter index ix_w_v inactive",
            "insert into w values (1, 1, 1)",
            "insert into w values (2, 1, 2)",
            "insert into w values (3, 1, 3)",
            "create index ix_w_late on w (v, kind)",
            "alter table w add extra int",
            "set statistics index ix_w_kind",
            "set statistics index ix_w_id",
            "grant select on w to user studio_ro");

        foreach (string login in new[] { probe.Database.Owner, probe.Database.Reader })
        {
            await using PageHost host = await PageHost.CreateAsync(login);

            FirebirdStorageFacts facts = (await host.Get<IFirebirdStorageReader>().ReadAsync(host.Scope, Token)).Facts!;

            FirebirdStorageSettingsRow settings = facts.Settings!;
            settings.Database.Should().Be(probe.Database.Path);
            settings.PageSize.Should().Be(8192);
            settings.Pages.Should().BeGreaterThan(0);
            settings.SweepInterval.Should().Be(20000);
            settings.ForcedWrites.Should().BeFalse("the test database is made without them");
            settings.BackupState.Should().Be(0);
            settings.CryptState.Should().Be(probe.Major >= 4 ? 0 : null);

            string[] indexes = [.. facts.Indexes!.Rows.Where(x => x.Table == "W").Select(static x => x.Index)];
            indexes[0].Should().Be("IX_W_KIND", "one value of three rows narrows the least");
            facts.Indexes.Rows.Single(x => x.Index == "IX_W_NEVER").Selectivity.Should().BeNull("an index made on an empty table has no statistic until one is set");
            facts.Indexes.Rows.Single(x => x.Index == "IX_W_LATE").Selectivity.Should().BeGreaterThan(0, "one made over rows has it from then on");
            facts.Indexes.Rows.Single(x => x.Index == "IX_W_V").Inactive.Should().BeTrue();
            facts.Indexes.Rows.Single(x => x.Index == "IX_W_ID").Inactive.Should().BeFalse();

            facts.Formats!.Rows.Single(x => x.Table == "W").Format.Should().Be(2);
            facts.PointerPages!.Rows.Single(x => x.Table == "W").PointerPages.Should().BeGreaterThan(0);
        }
    }

    [FirebirdFact]
    public async Task The_catalogs_bound_holds_against_the_servers_own_count_and_the_measure_is_the_owners_alone()
    {
        TestDatabase database = await server.CreateDatabaseAsync("page_bound");
        string path = database.Path[..(database.Path.LastIndexOf('/') + 1)] + "bound_" + Guid.NewGuid().ToString("N")[..8] + ".fdb";
        TestDatabase small = server.DatabaseAt(path);

        // The smallest page, so that a table of a few megabytes has more than one pointer page.
        await FbConnection.CreateDatabaseAsync(small.Owner, 4096, false, true, Token);

        foreach (string sql in new[]
                 {
                     "create table big (id int not null primary key, s varchar(1000))",
                     "create table small (id int)",
                     "create table empty (id int)",
                     "insert into small values (1)",
                     "execute block as declare i int = 0; declare s varchar(1000); declare k int; begin while (i < 6000) do begin s = ''; k = 0; "
                         + "while (k < 20) do begin s = s || uuid_to_char(gen_uuid()); k = k + 1; end insert into big values (:i, :s); i = i + 1; end end",
                     "grant select on big to user studio_ro",
                 })
        {
            await FirebirdServer.ExecuteAsync(small.Owner, sql);
        }

        await using PageHost host = await PageHost.CreateAsync(small.Owner);
        FirebirdStorageFacts facts = (await host.Get<IFirebirdStorageReader>().ReadAsync(host.Scope, Token)).Facts!;
        FirebirdMeasureResult measured = await host.Get<IFirebirdMeasureService>().MeasureAsync(host.Scope, Token);

        measured.Message.Should().BeNull();
        measured.Tables.Should().NotBeEmpty();

        foreach (FirebirdTableSize table in measured.Tables!)
        {
            long pointerPages = facts.PointerPages!.Rows.Single(x => x.Table == table.Table).PointerPages;

            table.DataPages.Should().BeLessThanOrEqualTo(FirebirdPointerPages.Slots(4096) * pointerPages, "the bound of {0} holds", table.Table);
        }

        FirebirdTableSize big = measured.Tables.Single(x => x.Table == "BIG");
        big.DataPages.Should().BeGreaterThan(FirebirdPointerPages.Slots(4096), "the table is large enough for a second pointer page");
        big.Records.Should().Be(6000);
        big.Indexes.Should().ContainSingle().Which.Depth.Should().BeGreaterThan(0);
        host.Audit[0].Outcome.Should().Be(StudioActionOutcome.Succeeded);
        host.Audit[0].Target.Should().Be(host.Scope.DatabaseId);

        await using PageHost reader = await PageHost.CreateAsync(small.Reader);
        FirebirdMeasureResult refused = await reader.Get<IFirebirdMeasureService>().MeasureAsync(reader.Scope, Token);

        refused.Tables.Should().BeNull();
        refused.Message.Should().StartWith("The server refused:");
        reader.Audit[0].Outcome.Should().Be(StudioActionOutcome.Failed);
    }

    /// <summary>A host with the module over one database: what the pages call.</summary>
    private sealed class PageHost : IAsyncDisposable
    {
        private readonly WebApplication app;
        private readonly AsyncServiceScope services;

        private PageHost(WebApplication app, AsyncServiceScope services, StudioScope scope)
        {
            this.app = app;
            this.services = services;
            Scope = scope;
        }

        public StudioScope Scope { get; }

        public IReadOnlyList<StudioActionLogEntry> Audit => services.ServiceProvider.GetRequiredService<StudioActionLogService>().GetLatest();

        public T Get<T>()
            where T : notnull => services.ServiceProvider.GetRequiredService<T>();

        public static async Task<PageHost> CreateAsync(string connectionString)
        {
            DbDataSource dataSource = FirebirdClientFactory.Instance.CreateDataSource(connectionString);
            WebApplicationBuilder web = WebApplication.CreateBuilder();
            web.Logging.ClearProviders();
            web.Services.AddSingleton(dataSource);
            web.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
            web.Services.AddDataStudio().AddFirebird(static options => options.Capabilities.BrowseDatabase = true);

            WebApplication app = web.Build();
            AsyncServiceScope services = app.Services.CreateAsyncScope();

            IStudioSourceProvider sources = services.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
            StudioSourceRegistration registration = sources.Registrations().Single();
            sources.TryResolve(registration, out IStudioSource? source);
            IStudioDatabase database = (await source!.DatabasesAsync(CancellationToken.None)).Single();

            return new PageHost(app, services, new StudioScope(registration.Key, database.Identity, null));
        }

        public async ValueTask DisposeAsync()
        {
            await services.DisposeAsync();
            await app.DisposeAsync();
        }
    }
}

/// <summary>The pages' reads on the default server.</summary>
[Collection(FirebirdCollections.Default)]
public sealed class DefaultPageTests(DefaultFirebird server) : PageTests(server);

/// <summary>The pages' reads on Firebird 4.</summary>
[Collection(FirebirdCollections.V4)]
public sealed class Firebird4PageTests(Firebird4 server) : PageTests(server);

/// <summary>The pages' reads on Firebird 3.</summary>
[Collection(FirebirdCollections.V3)]
public sealed class Firebird3PageTests(Firebird3 server) : PageTests(server);
