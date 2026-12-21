using Fisher;

using JasperFx.Events;
using JasperFx.Events.Projections;
using JasperFx.MultiTenancy;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Services;
using DataStudio.StoreKit.Services.Events;

using StreamState = DataStudio.StoreKit.Services.Events.StreamState;

namespace DataStudio.Fisher.Tests.Services.Events;

/// <summary>
/// The archive and the compaction of a stream on real Fisher files, through the service the kit's pages call (P402-8): GUID-keyed, string-keyed and conjoined stores, a tenant's own file, the version
/// the dialog described, the tags that fold with the events, what Fisher refuses, and the capability and both policies. Every outcome is audited once, and every refusal leaves the file as it was.
/// </summary>
public class FisherEventWriteServiceTests
{
    private static readonly StudioScope Plain = new("default", "store.db", null);

    private static StudioScope Tenant(string tenant) => new("default", "store.db", tenant);

    private static ServiceProvider Host(
        FisherEventWriteFile file,
        Action<FisherOptions>? options = null,
        Action<IServiceCollection>? register = null)
    {
        return FisherHost.Build(
            o =>
            {
                o.Capabilities = new FisherCapabilities { ArchiveStreams = true, CompactStreams = true };
                options?.Invoke(o);
            },
            services =>
            {
                services.AddFisher(o => FisherEventWriteFile.Configure(o, file.FilePath, file.Kind));
                register?.Invoke(services);
            });
    }

    private static IEventDataService Events(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<IEventDataService>();

    private static StudioActionLogEntry[] Entries(IServiceScope scope, string? action = null) =>
        [.. scope.ServiceProvider.GetRequiredService<StudioActionLog>().GetLatest().Where(x => action is null || x.Action == action).OrderBy(static x => x.Sequence)];

    private static Task<StreamState> StreamAsync(IServiceScope scope, StudioScope studioScope, string id) =>
        Events(scope).GetStreamAsync(studioScope, id, TestContext.Current.CancellationToken);

    // ---- archive ----

    [Fact]
    public async Task A_guid_keyed_stream_is_archived_and_the_audit_says_what_was_read_back()
    {
        await using FisherEventWriteFile file = await FisherEventWriteFile.CreateAsync(FisherEventWriteFile.Mode.Guid);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = file.TallyId.ToString();

        (await StreamAsync(scope, Plain, id)).IsArchived.Should().BeFalse();

        await Events(scope).ArchiveStreamAsync(Plain, id, ct);

        (await StreamAsync(scope, Plain, id)).IsArchived.Should().BeTrue();
        (await file.ScalarAsync<long>("select count(*) from fi_events where stream_id = $id and is_archived = 1", ("$id", id))).Should().Be(4, "every event of the stream is archived with it");
        (await file.ScalarAsync<long>("select is_archived from fi_streams where id = $id", ("$id", file.SingleTallyId.ToString()))).Should().Be(0, "another stream is not touched");
        StudioActionLogEntry entry = Entries(scope).Should().ContainSingle().Subject;
        entry.Action.Should().Be("Archive stream");
        entry.Capability.Should().Be("ArchiveStreams");
        entry.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        entry.Message.Should().Be(FisherWords.ArchiveOutcome);
    }

    [Fact]
    public async Task A_string_keyed_stream_is_archived()
    {
        await using FisherEventWriteFile file = await FisherEventWriteFile.CreateAsync(FisherEventWriteFile.Mode.String);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();

        await Events(scope).ArchiveStreamAsync(Plain, "acct-2", TestContext.Current.CancellationToken);

        (await StreamAsync(scope, Plain, "acct-2")).IsArchived.Should().BeTrue();
        (await StreamAsync(scope, Plain, "acct-1")).IsArchived.Should().BeFalse();
        Entries(scope).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Succeeded);
    }

    [Fact]
    public async Task A_stream_that_is_not_there_and_an_id_that_is_not_one_are_refused_and_one_already_archived_fails_each_audited_once_and_write_nothing()
    {
        await using FisherEventWriteFile file = await FisherEventWriteFile.CreateAsync(FisherEventWriteFile.Mode.Guid);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        FisherFileProof before = FisherFileProof.Of(file.Folder);
        string missing = Guid.NewGuid().ToString();

        (await FluentActions.Awaiting(() => Events(scope).ArchiveStreamAsync(Plain, missing, ct)).Should().ThrowAsync<InvalidOperationException>())
            .WithMessage(StreamCompactionRules.StreamNotInScopeMessage);
        (await FluentActions.Awaiting(() => Events(scope).ArchiveStreamAsync(Plain, "not-a-guid", ct)).Should().ThrowAsync<InvalidOperationException>())
            .WithMessage(FisherWords.NotAStreamId);
        (await FluentActions.Awaiting(() => Events(scope).ArchiveStreamAsync(Plain, file.ArchivedTallyId.ToString(), ct)).Should().ThrowAsync<InvalidOperationException>())
            .WithMessage(FisherWords.ArchiveAlreadyArchived(file.ArchivedTallyId.ToString()));

        StudioActionLogEntry[] entries = Entries(scope, "Archive stream");
        entries.Select(static x => x.Outcome).Should().BeEquivalentTo(
            [StudioActionOutcome.Refused, StudioActionOutcome.Refused, StudioActionOutcome.Failed],
            "the studio's rules refused the missing stream and the id that is not one; a stream already archived is a conflict with the file's state, which is a failure - and none is audited as an archive");
        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    [Fact]
    public async Task A_conjoined_store_archives_one_tenants_stream_and_never_without_a_tenant()
    {
        await using FisherEventWriteFile file = await FisherEventWriteFile.CreateAsync(FisherEventWriteFile.Mode.Tenanted);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;

        // "All tenants" would archive the default tenant's stream of this id, or nothing: refused with the sentence the page gives, before anything is read.
        (await FluentActions.Awaiting(() => Events(scope).ArchiveStreamAsync(Plain, "acct-1", ct)).Should().ThrowAsync<InvalidOperationException>())
            .WithMessage(StreamCompactionRules.WriteNeedsTenant("an archive", null));
        (await file.ScalarAsync<long>("select count(*) from fi_streams where is_archived = 1")).Should().Be(2, "only the two acct-old streams were archived by the setup");

        await Events(scope).ArchiveStreamAsync(Tenant(FisherEventWriteFile.Acme), "acct-1", ct);

        (await file.ScalarAsync<long>("select is_archived from fi_streams where id = 'acct-1' and tenant_id = $t", ("$t", FisherEventWriteFile.Acme))).Should().Be(1);
        (await file.ScalarAsync<long>("select is_archived from fi_streams where id = 'acct-1' and tenant_id = $t", ("$t", FisherEventWriteFile.Globex))).Should().Be(0, "the other tenant's stream of the same id is untouched");
        (await file.ScalarAsync<long>("select count(*) from fi_events where stream_id = 'acct-1' and is_archived = 1")).Should().Be(4, "only Acme's four events");
        Entries(scope).Select(static x => x.Outcome).Should().Equal(StudioActionOutcome.Refused, StudioActionOutcome.Succeeded);
    }

    [Fact]
    public async Task A_tenants_own_file_is_archived_in_only_with_that_tenant_selected_and_in_that_file_only()
    {
        using TempFiles files = new();
        Action<StoreOptions> configure = o =>
        {
            o.Events.TenancyStyle = TenancyStyle.Conjoined;
            o.Events.StreamIdentity = StreamIdentity.AsString;
            o.MultiTenantedDatabases(tenants => tenants
                .AddTenant("a", files.ConnectionStringFor("a.db"))
                .AddTenant("b", files.ConnectionStringFor("b.db")));
            o.Schema.For<WriteAccount>().MultiTenanted();
            o.Projections.Snapshot<WriteAccount>(SnapshotLifecycle.Async);
        };

        await using (DocumentStore setup = DocumentStore.For(configure))
        {
            await setup.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);

            foreach (string tenant in new[] { "a", "b" })
            {
                await using IDocumentSession session = setup.LightweightSession(tenant);
                session.Events.StartStream<WriteAccount>("acct-1", new AccountOpened(tenant), new AccountAdded(1), new AccountAdded(2));
                await session.SaveChangesAsync(TestContext.Current.CancellationToken);
            }
        }

        using ServiceProvider host = FisherHost.Build(
            o => o.Capabilities = new FisherCapabilities { ArchiveStreams = true, CompactStreams = true },
            services => services.AddFisher(configure));
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        StudioScope fileB = new("default", "b", null);
        StudioScope tenantB = new("default", "b", "b");
        FisherFileProof before = FisherFileProof.Of(files.Path);

        // Rule W-T: the file is the tenant b's own, so a write with no tenant selected would have Fisher write another file. Refused, and nothing is written.
        (await FluentActions.Awaiting(() => Events(scope).ArchiveStreamAsync(fileB, "acct-1", ct)).Should().ThrowAsync<InvalidOperationException>())
            .WithMessage(FisherWords.WriteNeedsTheTenantOfThisFile("b", "b.db", "default"));
        (await FluentActions.Awaiting(() => Events(scope).CompactStreamAsync(fileB, "acct-1", "acct-1", 3, ct)).Should().ThrowAsync<InvalidOperationException>())
            .WithMessage(FisherWords.WriteNeedsTheTenantOfThisFile("b", "b.db", "default"));
        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(files.Path));
        Entries(scope).Should().HaveCount(2).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Refused);

        await Events(scope).ArchiveStreamAsync(tenantB, "acct-1", ct);

        (await ArchivedIn(files.FileNamed("b.db"))).Should().Be(1, "the tenant's own file is the one written");
        (await ArchivedIn(files.FileNamed("a.db"))).Should().Be(0, "the other tenant's file is untouched");
    }

    private static async Task<long> ArchivedIn(string path)
    {
        await using Microsoft.Data.Sqlite.SqliteConnection connection = new("Data Source=" + path + ";Pooling=False;Mode=ReadOnly");
        await connection.OpenAsync();
        await using Microsoft.Data.Sqlite.SqliteCommand command = connection.CreateCommand();
        command.CommandText = "select count(*) from fi_streams where is_archived = 1";

        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    // ---- compaction ----

    [Fact]
    public async Task Compaction_honours_the_version_the_dialog_described_and_an_event_appended_since_stays_after_the_snapshot()
    {
        await using FisherEventWriteFile file = await FisherEventWriteFile.CreateAsync(FisherEventWriteFile.Mode.String);
        CancellationToken ct = TestContext.Current.CancellationToken;

        // The dialog opens on a stream at version 4 ...
        StreamState dialog;
        using (ServiceProvider reading = Host(file))
        using (IServiceScope readScope = reading.CreateScope())
        {
            dialog = await StreamAsync(readScope, Plain, "acct-1");
            (await Events(readScope).DescribeCompactionAsync(Plain, dialog, ct)).Version.Should().Be(4);
        }

        // ... and two events are appended before the visitor confirms.
        await file.AppendAsync("acct-1", null, 10, 20);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();

        string outcome = await Events(scope).CompactStreamAsync(Plain, "acct-1", "acct-1", 4, ct);

        outcome.Should().Contain("compacted through version 4");
        List<(long Version, string Type)> events = await file.EventsAsync("acct-1");
        events.Select(static x => x.Version).Should().Equal(new long[] { 4, 5, 6 }, "the first three events are folded into the snapshot at version 4, and the two appended since stay after it");
        events[0].Type.Should().Contain("compacted", "the snapshot is the Compacted<T> event");
        events.Skip(1).Select(static x => x.Type).Should().OnlyContain(static x => x.Contains("account_added", StringComparison.Ordinal));
        (await file.ScalarAsync<long>("select compacted_version from fi_streams where id = 'acct-1'")).Should().Be(4);
        StudioActionLogEntry entry = Entries(scope).Should().ContainSingle().Subject;
        entry.Action.Should().Be("Compact stream");
        entry.Capability.Should().Be("CompactStreams");
        entry.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        entry.Message.Should().Contain("compacted through version 4");
    }

    [Fact]
    public async Task A_guid_keyed_stream_compacts_into_its_aggregate()
    {
        await using FisherEventWriteFile file = await FisherEventWriteFile.CreateAsync(FisherEventWriteFile.Mode.Guid);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        string id = file.TallyId.ToString();

        string outcome = await Events(scope).CompactStreamAsync(Plain, id, id, 4, TestContext.Current.CancellationToken);

        outcome.Should().Contain("compacted through version 4").And.Contain("Compacted<WriteTally>");
        (await file.EventsAsync(file.TallyId)).Select(static x => x.Version).Should().Equal(4);
        (await StreamAsync(scope, Plain, id)).CompactedVersion.Should().Be(4);
    }

    [Fact]
    public async Task The_tags_of_the_folded_events_go_with_them()
    {
        await using FisherEventWriteFile file = await FisherEventWriteFile.CreateAsync(FisherEventWriteFile.Mode.String);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();

        (await file.ScalarAsync<long>("select count(*) from fi_event_tag_write")).Should().Be(4, "each of acct-1's four events was tagged");

        await Events(scope).CompactStreamAsync(Plain, "acct-1", "acct-1", 4, TestContext.Current.CancellationToken);

        (await file.ScalarAsync<long>("select count(*) from fi_event_tag_write")).Should().Be(0, "Fisher deletes the tag rows of the folded events before the events, so a tagged stream is never refused by a tag table's foreign key");
        (await file.EventsAsync("acct-1")).Should().ContainSingle();
    }

    [Fact]
    public async Task A_conjoined_store_compacts_one_tenants_stream_and_never_without_a_tenant()
    {
        await using FisherEventWriteFile file = await FisherEventWriteFile.CreateAsync(FisherEventWriteFile.Mode.Tenanted);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;

        (await FluentActions.Awaiting(() => Events(scope).CompactStreamAsync(Plain, "acct-1", "acct-1", 4, ct)).Should().ThrowAsync<InvalidOperationException>())
            .WithMessage(FisherWords.StreamNeedsATenant);
        (await file.EventsAsync("acct-1", FisherEventWriteFile.Acme)).Should().HaveCount(4);

        // A stream only one tenant has is found without a tenant selected, and still compacted only as that tenant: the page's plan says so and so does the service.
        (await FluentActions.Awaiting(() => Events(scope).CompactStreamAsync(Plain, "acct-solo", "acct-solo", 2, ct)).Should().ThrowAsync<InvalidOperationException>())
            .WithMessage(StreamCompactionRules.TenantRequired(FisherEventWriteFile.Acme));
        (await file.EventsAsync("acct-solo", FisherEventWriteFile.Acme)).Should().HaveCount(2);

        string outcome = await Events(scope).CompactStreamAsync(Tenant(FisherEventWriteFile.Globex), "acct-1", "acct-1", 4, ct);

        outcome.Should().Contain("in tenant " + FisherEventWriteFile.Globex);
        (await file.EventsAsync("acct-1", FisherEventWriteFile.Globex)).Select(static x => x.Version).Should().Equal(4);
        (await file.EventsAsync("acct-1", FisherEventWriteFile.Acme)).Select(static x => x.Version).Should().Equal(new long[] { 1, 2, 3, 4 }, "the other tenant's stream of the same id is untouched");
        Entries(scope).Select(static x => x.Outcome).Should().Equal(StudioActionOutcome.Refused, StudioActionOutcome.Refused, StudioActionOutcome.Succeeded);
    }

    [Fact]
    public async Task What_the_kits_rules_refuse_is_refused_but_a_version_the_stream_is_not_at_and_an_archived_stream_fail_in_the_service_audited_once_each_and_change_nothing()
    {
        await using FisherEventWriteFile file = await FisherEventWriteFile.CreateAsync(FisherEventWriteFile.Mode.String);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        Func<Task>[] calls =
        [
            // The typed confirmation is the stream's id.
            () => Events(scope).CompactStreamAsync(Plain, "acct-1", "acct", 4, ct),
            () => Events(scope).CompactStreamAsync(Plain, "acct-1", string.Empty, 4, ct),
            // A version the stream has not reached, and one before the first.
            () => Events(scope).CompactStreamAsync(Plain, "acct-1", "acct-1", 5, ct),
            () => Events(scope).CompactStreamAsync(Plain, "acct-1", "acct-1", 0, ct),
            // A stream that is not there, one archived (the kit's rule, although Fisher would compact it) and one with nothing to fold.
            () => Events(scope).CompactStreamAsync(Plain, "acct-none", "acct-none", 4, ct),
            () => Events(scope).CompactStreamAsync(Plain, "acct-old", "acct-old", 2, ct),
            () => Events(scope).CompactStreamAsync(Plain, "acct-one", "acct-one", 1, ct),
        ];

        foreach (Func<Task> call in calls)
        {
            await FluentActions.Awaiting(call).Should().ThrowAsync<InvalidOperationException>();
        }

        StudioActionLogEntry[] entries = Entries(scope, "Compact stream");
        entries.Should().HaveCount(calls.Length);

        // In the order of the calls: the studio's rules refuse the two confirmations, a version below 1 (input no dialog sends), the stream that is not there and the one with nothing to fold.
        // A version the stream has not reached, and the stream that is archived, are the stream's state - the action does not apply to it as it now stands - and failures.
        entries.Select(static x => x.Outcome).Should().Equal(
            StudioActionOutcome.Refused,
            StudioActionOutcome.Refused,
            StudioActionOutcome.Failed,
            StudioActionOutcome.Refused,
            StudioActionOutcome.Refused,
            StudioActionOutcome.Failed,
            StudioActionOutcome.Refused);
        entries[0].Message.Should().Be(StreamCompactionRules.ConfirmationMismatch);
        entries[5].Message.Should().Be(FisherStoreText.Instance.CompactionArchivedReason);
        (await file.EventsAsync("acct-1")).Should().HaveCount(4);
        (await file.ScalarAsync<long>("select compacted_version from fi_streams where id = 'acct-1'")).Should().Be(0);
        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    [Fact]
    public async Task Compaction_beneath_an_async_view_that_has_not_run_fails_in_fisher_and_nothing_is_compacted()
    {
        await using FisherEventWriteFile file = await FisherEventWriteFile.CreateAsync(FisherEventWriteFile.Mode.Behind);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();

        InvalidOperationException refused = (await FluentActions.Awaiting(() => Events(scope).CompactStreamAsync(Plain, "acct-1", "acct-1", 4, TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>()).Which;

        refused.Message.Should().StartWith(FisherWords.CompactionRefusedByFisher(string.Empty));
        (await file.EventsAsync("acct-1")).Should().HaveCount(4);
        StudioActionLogEntry entry = Entries(scope).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Failed, "Fisher's own guard answered after Fisher's compaction was called: the store was called, so it is never a refusal");
        entry.Message.Should().Be(FisherWords.CompactionRefusedByFisherAudit(nameof(InvalidOperationException)), "the log says the type of Fisher's refusal, never its words");
    }

    // ---- the gates ----

    [Fact]
    public async Task Both_writes_are_refused_when_their_capability_is_off_audited_once_each_and_change_nothing()
    {
        await using FisherEventWriteFile file = await FisherEventWriteFile.CreateAsync(FisherEventWriteFile.Mode.String);
        using ServiceProvider host = Host(file, static o => o.Capabilities = new FisherCapabilities());
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        await FluentActions.Awaiting(() => Events(scope).ArchiveStreamAsync(Plain, "acct-1", ct)).Should().ThrowAsync<StudioCapabilityDeniedException>();
        await FluentActions.Awaiting(() => Events(scope).CompactStreamAsync(Plain, "acct-1", "acct-1", 4, ct)).Should().ThrowAsync<StudioCapabilityDeniedException>();

        StudioActionLogEntry[] entries = Entries(scope);
        entries.Should().HaveCount(2).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Refused);
        entries.Select(static x => x.Capability).Should().BeEquivalentTo("ArchiveStreams", "CompactStreams");
        FisherFileProof.Of(file.Folder).Hashes.Should().Equal(before.Hashes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_policy_that_says_no_refuses_both_writes_and_each_is_audited_once(bool storePolicy)
    {
        await using FisherEventWriteFile file = await FisherEventWriteFile.CreateAsync(FisherEventWriteFile.Mode.String);
        using ServiceProvider host = Host(
            file,
            o =>
            {
                if (storePolicy)
                {
                    o.StoreAuthorizationPolicy = "no";
                }
                else
                {
                    o.WriteAuthorizationPolicy = "no";
                }
            },
            services => services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false)));
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;

        await FluentActions.Awaiting(() => Events(scope).ArchiveStreamAsync(Plain, "acct-2", ct)).Should().ThrowAsync<StudioNotAuthorizedException>();
        await FluentActions.Awaiting(() => Events(scope).CompactStreamAsync(Plain, "acct-1", "acct-1", 4, ct)).Should().ThrowAsync<StudioNotAuthorizedException>();

        Entries(scope).Should().HaveCount(2).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Refused);
        (await file.ScalarAsync<long>("select is_archived from fi_streams where id = 'acct-2'")).Should().Be(0);
        (await file.EventsAsync("acct-1")).Should().HaveCount(4);
    }

    [Fact]
    public async Task A_file_that_does_not_exist_is_never_created_by_either_write_and_the_failure_is_audited()
    {
        using TempFiles files = new();
        string missing = files.FileNamed("gone.db");
        using ServiceProvider host = FisherHost.Build(
            o => o.Capabilities = new FisherCapabilities { ArchiveStreams = true, CompactStreams = true },
            services => services.AddFisher(o => FisherEventWriteFile.Configure(o, missing, FisherEventWriteFile.Mode.String)));
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        StudioScope gone = new("default", "gone.db", null);

        await FluentActions.Awaiting(() => Events(scope).ArchiveStreamAsync(gone, "acct-1", ct)).Should().ThrowAsync<KeyNotFoundException>();
        await FluentActions.Awaiting(() => Events(scope).CompactStreamAsync(gone, "acct-1", "acct-1", 4, ct)).Should().ThrowAsync<KeyNotFoundException>();

        File.Exists(missing).Should().BeFalse("a file that does not exist is never opened, so never created");
        Entries(scope).Should().HaveCount(2).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Failed);
    }
}
