using Fisher;
using Fisher.Storage;

using JasperFx;
using JasperFx.MultiTenancy;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Schema;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Services;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// The Schema page's service on real Fisher files: the four outcomes of the check (an applied file, an outdated one, a 0-byte one and a missing one), the preview, and the apply - gated,
/// audited and the one thing that changes a file. A check and a preview leave the folder as they found it.
/// </summary>
public class FisherSchemaServiceTests
{
    private static readonly StudioScope Scope = new("default", "store.db", null);

    /// <summary>What the visitor types to apply <c>store.db</c>: the file, and the store and database it belongs to.</summary>
    private const string Phrase = "store.db in default/store.db";

    private static ServiceProvider Host(
        Action<StoreOptions> store,
        Action<FisherOptions>? options = null,
        Action<IServiceCollection>? register = null) =>
        FisherHost.Build(options, services =>
        {
            services.AddFisher(store);
            register?.Invoke(services);
        });

    /// <summary>A host whose store declares one more table and one more duplicated column than the file Fisher made.</summary>
    private static ServiceProvider Outdated(FisherStoreFile file, Action<FisherOptions>? options = null, Action<IServiceCollection>? register = null) =>
        Host(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: false, withExtraDuplicate: true, withGhost: true), options, register);

    private static void ApplyAllowed(FisherOptions options) => options.Capabilities = new FisherCapabilities { ApplySchemaChanges = true };

    private static IFisherSchemaService ServiceOf(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<IFisherSchemaService>();

    private static StudioActionLogEntry[] Entries(IServiceScope scope) =>
        [.. scope.ServiceProvider.GetRequiredService<StudioActionLog>().GetLatest().Where(static x => x.Action == FisherWords.ApplySchemaAction)];

    [Fact]
    public async Task An_applied_file_matches_the_options_and_the_check_reads_the_file_and_the_host()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: false));
        using IServiceScope scope = host.CreateScope();
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        FisherSchemaCheck check = await ServiceOf(scope).CheckAsync(Scope, TestContext.Current.CancellationToken);

        check.Refusal.Should().BeNull();
        check.Status.Should().Be(FisherSchemaStatus.Matches);
        check.Differences.Should().BeEmpty();
        check.Examined.Should().BeGreaterThan(5);
        check.File!.FileName.Should().Be("store.db");
        check.File.SizeBytes.Should().BeGreaterThan(0);
        check.File.Connection!.JournalMode.Should().NotBeNullOrEmpty();
        check.File.RuntimeTenant.Should().BeNull();
        check.Host!.StoreName.Should().NotBeNullOrEmpty();
        check.Host.FisherVersion.Should().StartWith("2.");
        check.Host.DatabaseSchemaName.Should().NotBeNull();

        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    [Fact]
    public async Task A_file_made_by_an_older_configuration_differs_and_the_preview_renders_what_would_run_without_running_it()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Outdated(file);
        using IServiceScope scope = host.CreateScope();
        FisherFileProof before = FisherFileProof.Of(file.Folder);
        CancellationToken ct = TestContext.Current.CancellationToken;

        FisherSchemaCheck check = await ServiceOf(scope).CheckAsync(Scope, ct);
        FisherSchemaPreview preview = await ServiceOf(scope).PreviewAsync(Scope, ct);

        check.Status.Should().Be(FisherSchemaStatus.Differs);
        check.Differences.Should().Contain(static x => x.Name.Contains("ghost", StringComparison.OrdinalIgnoreCase) && x.Difference == FisherWords.SchemaObjectMissing && x.Kind == "Table");
        check.Differences.Should().Contain(static x => x.Name.Contains("customer", StringComparison.OrdinalIgnoreCase) && x.Difference == FisherWords.SchemaObjectDiffers);
        FisherWords.SchemaDiffers(check.Differences.Count).Should().StartWith(check.Differences.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));

        preview.Refusal.Should().BeNull();
        preview.HasSql.Should().BeTrue();
        preview.ObjectCount.Should().Be(check.Differences.Count);
        preview.Sql.Should().ContainEquivalentOf("ghost");
        preview.Differences.Should().Equal(check.Differences);

        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    [Fact]
    public async Task A_check_and_a_preview_commit_nothing_data_version_is_the_witness()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Outdated(file);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;

        // A connection of the test's own that stays open: PRAGMA data_version changes when ANY other connection commits to the file.
        await using SqliteConnectionScope witness = new(file.ConnectionString);
        long before = witness.Scalar("PRAGMA data_version");
        FisherFileProof proof = FisherFileProof.Of(file.Folder);

        _ = await ServiceOf(scope).CheckAsync(Scope, ct);
        _ = await ServiceOf(scope).PreviewAsync(Scope, ct);

        witness.Scalar("PRAGMA data_version").Should().Be(before, "no other connection committed a write");
        FisherFileProof.AssertOnlyReadSidecarsAdded(proof, FisherFileProof.Of(file.Folder));
    }

    [Fact]
    public async Task A_zero_byte_file_shows_every_declared_object_as_missing_and_stays_zero_bytes()
    {
        using TempFiles files = new();
        files.Touch("store.db");
        using ServiceProvider host = Host(o => FisherStoreFile.Configure(o, files.FileNamed("store.db"), tenanted: false));
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;

        FisherSchemaCheck check = await ServiceOf(scope).CheckAsync(Scope, ct);
        FisherSchemaPreview preview = await ServiceOf(scope).PreviewAsync(Scope, ct);

        check.Status.Should().Be(FisherSchemaStatus.Differs);
        check.File!.SizeBytes.Should().Be(0);
        check.Differences.Should().HaveCount(check.Examined).And.OnlyContain(static x => x.Difference == FisherWords.SchemaObjectMissing);
        preview.HasSql.Should().BeTrue();
        new FileInfo(files.FileNamed("store.db")).Length.Should().Be(0);
        files.Entries().Should().Equal("store.db");
    }

    [Fact]
    public async Task A_missing_file_is_not_created_and_is_never_opened_by_the_check_or_the_preview()
    {
        using TempFiles files = new();
        using ServiceProvider host = Host(o => FisherStoreFile.Configure(o, files.FileNamed("store.db"), tenanted: false));
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;

        FisherSchemaCheck check = await ServiceOf(scope).CheckAsync(Scope, ct);
        FisherSchemaPreview preview = await ServiceOf(scope).PreviewAsync(Scope, ct);

        check.Refusal.Should().BeNull();
        check.Status.Should().Be(FisherSchemaStatus.NotCreated);
        check.Notice.Should().Be(FisherWords.SchemaNotCreated("store.db"));
        check.File!.FileName.Should().Be("store.db");
        check.File.SizeBytes.Should().BeNull();
        check.Host.Should().NotBeNull();
        preview.HasSql.Should().BeFalse();
        preview.Notice.Should().Be(FisherWords.SchemaPreviewNotCreated);
        files.Entries().Should().BeEmpty("nothing was opened, so nothing was created: no file, no -wal, no -shm");
    }

    [Fact]
    public async Task The_store_policy_refuses_a_check_and_a_preview_in_the_modules_words()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(
            o => FisherStoreFile.Configure(o, file.FilePath, tenanted: false),
            options => options.StoreAuthorizationPolicy = "no",
            services => services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false)));
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;

        (await ServiceOf(scope).CheckAsync(Scope, ct)).Refusal.Should().Be(FisherWords.SchemaNotAuthorized).And.Contain("FisherOptions.StoreAuthorizationPolicy");
        (await ServiceOf(scope).PreviewAsync(Scope, ct)).Refusal.Should().Be(FisherWords.SchemaNotAuthorized);
    }

    [Fact]
    public async Task An_unknown_store_or_database_is_a_sentence_and_not_an_exception()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: false));
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;

        (await ServiceOf(scope).CheckAsync(new StudioScope("nope", "store.db", null), ct)).Refusal.Should().NotBeNullOrEmpty();
        (await ServiceOf(scope).CheckAsync(new StudioScope("default", "other.db", null), ct)).Refusal.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Apply_changes_the_file_through_Fisher_and_audits_it_and_the_next_check_matches()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Outdated(file, ApplyAllowed);
        using IServiceScope scope = host.CreateScope();
        FisherFileProof before = FisherFileProof.Of(file.Folder);
        CancellationToken ct = TestContext.Current.CancellationToken;

        FisherSchemaApplyResult result = await ServiceOf(scope).ApplyAsync(Scope with { TenantId = "acme" }, Phrase, ct);

        result.Succeeded.Should().BeTrue(result.Message);
        result.ObjectCount.Should().BeGreaterThan(0);
        result.Message.Should().Be(FisherWords.SchemaApplied("store.db", result.Difference));

        // The file was changed: its pages, or - in WAL mode, where a commit waits in the -wal until a checkpoint - its log.
        FisherFileProof changed = FisherFileProof.Of(file.Folder);
        (changed.Hashes["store.db"] != before.Hashes["store.db"] || changed.WalSizes.GetValueOrDefault("store.db-wal") != before.WalSizes.GetValueOrDefault("store.db-wal"))
            .Should().BeTrue("the apply wrote the file");

        StudioActionLogEntry entry = Entries(scope).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        entry.Capability.Should().Be(nameof(StudioCapability.ApplySchemaChanges));
        entry.Target.Should().Be("store.db");
        entry.Scope.Value.Should().BeOfType<DatabaseAuditScope>().Which.TenantId.Should().BeNull("the apply is for the file as a whole, whatever tenant was selected");
        entry.Message.Should().Contain("AutoCreate.CreateOrUpdate").And.Contain("SQL:").And.ContainEquivalentOf("ghost");

        FisherSchemaCheck after = await ServiceOf(scope).CheckAsync(Scope, ct);
        after.Status.Should().Be(FisherSchemaStatus.Matches);

        // Nothing to apply the second time: Fisher is not asked, and the entry says so.
        FisherSchemaApplyResult again = await ServiceOf(scope).ApplyAsync(Scope, Phrase, ct);
        again.Succeeded.Should().BeTrue();
        again.ObjectCount.Should().Be(0);
        again.Message.Should().Be(FisherWords.SchemaNothingToApply("store.db"));
    }

    [Fact]
    public async Task Apply_is_refused_without_the_capability_and_the_refusal_is_audited_and_the_file_is_unchanged()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Outdated(file);
        using IServiceScope scope = host.CreateScope();
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        Func<Task> apply = () => ServiceOf(scope).ApplyAsync(Scope, Phrase, TestContext.Current.CancellationToken);

        (await apply.Should().ThrowAsync<StudioCapabilityDeniedException>()).Which.Message.Should().Contain("FisherOptions.Capabilities.ApplySchemaChanges");
        StudioActionLogEntry entry = Entries(scope).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Refused);
        entry.Capability.Should().Be(nameof(StudioCapability.ApplySchemaChanges));
        FisherFileProof.Of(file.Folder).Hashes.Should().Equal(before.Hashes);
        FisherFileProof.Of(file.Folder).Files.Should().Equal(before.Files);
    }

    [Fact]
    public async Task Apply_is_refused_under_ReadOnly_even_with_the_capability_on()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Outdated(file, options =>
        {
            options.Capabilities = FisherCapabilities.All();
            options.ReadOnly = true;
        });
        using IServiceScope scope = host.CreateScope();
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        Func<Task> apply = () => ServiceOf(scope).ApplyAsync(Scope, Phrase, TestContext.Current.CancellationToken);

        (await apply.Should().ThrowAsync<StudioCapabilityDeniedException>()).Which.Message.Should().Contain("ReadOnly");
        Entries(scope).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
        FisherFileProof.Of(file.Folder).Hashes.Should().Equal(before.Hashes);
    }

    [Fact]
    public async Task Apply_is_refused_by_the_write_policy_and_by_the_store_policy_each_audited_with_the_tenantless_scope()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        FisherFileProof before = FisherFileProof.Of(file.Folder);
        CancellationToken ct = TestContext.Current.CancellationToken;

        using (ServiceProvider host = Outdated(
            file,
            options =>
            {
                ApplyAllowed(options);
                options.WriteAuthorizationPolicy = "no";
            },
            services => services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false))))
        {
            using IServiceScope scope = host.CreateScope();

            Func<Task> apply = () => ServiceOf(scope).ApplyAsync(Scope with { TenantId = "acme" }, Phrase, ct);

            await apply.Should().ThrowAsync<StudioNotAuthorizedException>();
            StudioActionLogEntry entry = Entries(scope).Should().ContainSingle().Subject;
            entry.Outcome.Should().Be(StudioActionOutcome.Refused);
            entry.Scope.Value.Should().BeOfType<DatabaseAuditScope>().Which.TenantId.Should().BeNull();
        }

        using (ServiceProvider host = Outdated(
            file,
            options =>
            {
                ApplyAllowed(options);
                options.StoreAuthorizationPolicy = "no";
            },
            services => services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false))))
        {
            using IServiceScope scope = host.CreateScope();

            Func<Task> apply = () => ServiceOf(scope).ApplyAsync(Scope, Phrase, ct);

            await apply.Should().ThrowAsync<StudioNotAuthorizedException>();
            Entries(scope).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
        }

        FisherFileProof.Of(file.Folder).Hashes.Should().Equal(before.Hashes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("store.db")]
    [InlineData("STORE.DB IN DEFAULT/STORE.DB")]
    [InlineData("store.db in default/other")]
    [InlineData("store.db in other/store.db")]
    [InlineData("STORE.DB")]
    [InlineData("other.db")]
    [InlineData(" ")]
    public async Task Apply_with_a_wrong_confirmation_is_refused_audited_and_changes_nothing(string typed)
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Outdated(file, ApplyAllowed);
        using IServiceScope scope = host.CreateScope();
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        Func<Task> apply = () => ServiceOf(scope).ApplyAsync(Scope, typed, TestContext.Current.CancellationToken);

        (await apply.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(FisherWords.SchemaConfirmationMismatch);
        StudioActionLogEntry entry = Entries(scope).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Refused);
        entry.Message.Should().Be(FisherWords.SchemaConfirmationMismatch);
        FisherFileProof.Of(file.Folder).Hashes.Should().Equal(before.Hashes);
    }

    [Fact]
    public async Task Apply_never_creates_a_file_that_is_not_there()
    {
        using TempFiles files = new();
        using ServiceProvider host = Host(o => FisherStoreFile.Configure(o, files.FileNamed("store.db"), tenanted: false), ApplyAllowed);
        using IServiceScope scope = host.CreateScope();

        FisherSchemaApplyResult result = await ServiceOf(scope).ApplyAsync(Scope, Phrase, TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeFalse();
        result.Message.Should().Contain("has not been created");
        Entries(scope).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Failed);
        files.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task A_zero_byte_file_is_applied_like_any_other()
    {
        using TempFiles files = new();
        files.Touch("store.db");
        using ServiceProvider host = Host(o => FisherStoreFile.Configure(o, files.FileNamed("store.db"), tenanted: false), ApplyAllowed);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;

        FisherSchemaApplyResult result = await ServiceOf(scope).ApplyAsync(Scope, Phrase, ct);

        result.Succeeded.Should().BeTrue(result.Message);
        new FileInfo(files.FileNamed("store.db")).Length.Should().BeGreaterThan(0);
        (await ServiceOf(scope).CheckAsync(Scope, ct)).Status.Should().Be(FisherSchemaStatus.Matches);
    }

    [Fact]
    public async Task A_runtime_tenants_file_is_applied_only_when_it_is_there_and_the_tenant_is_registered_only_by_the_apply()
    {
        using TempFiles files = new();
        files.Touch("acme.db");
        using ServiceProvider host = Host(
            o =>
            {
                o.MultiTenantedDatabasesInDirectory(files.Path);
                o.Schema.For<Sighting>();
            },
            ApplyAllowed);
        using IServiceScope scope = host.CreateScope();
        IDocumentStore store = host.GetRequiredService<IDocumentStore>();
        StudioScope acme = new("default", "acme", null);
        CancellationToken ct = TestContext.Current.CancellationToken;
        int registered = store.Tenancy.AllDatabases().Count;

        FisherSchemaCheck check = await ServiceOf(scope).CheckAsync(acme, ct);
        _ = await ServiceOf(scope).PreviewAsync(acme, ct);

        check.Status.Should().Be(FisherSchemaStatus.Differs);
        check.File!.RuntimeTenant.Should().Be("acme", "the page says before the apply that Fisher keeps the tenant registered");
        store.Tenancy.AllDatabases().Should().HaveCount(registered, "a check and a preview register no tenant");

        FisherSchemaApplyResult result = await ServiceOf(scope).ApplyAsync(acme, "acme.db in default/acme", ct);

        result.Succeeded.Should().BeTrue(result.Message);
        store.Tenancy.AllDatabases().Should().HaveCount(registered + 1, "Fisher keeps the tenant registered after the apply (D-5)");
        (await ServiceOf(scope).CheckAsync(acme, ct)).Status.Should().Be(FisherSchemaStatus.Matches);
    }

    [Fact]
    public async Task A_runtime_tenant_the_source_does_not_report_is_never_asked_for()
    {
        using TempFiles files = new();
        await using DocumentStore store = DocumentStore.For(o => o.MultiTenantedDatabasesInDirectory(files.Path));
        FisherFile ghost = new("ghost", files.ConnectionStringFor("ghost.db"), ["ghost"], isShared: false, isDisabled: false, tenantListComplete: true);
        int registered = store.Tenancy.AllDatabases().Count;

        (global::Fisher.Storage.FisherDatabase? database, string? refusal) = FisherSchemaApplier.Find(store, ghost);

        database.Should().BeNull();
        refusal.Should().Be(FisherWords.SchemaTenantNotExisting("ghost"));
        store.Tenancy.AllDatabases().Should().HaveCount(registered);
        files.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task The_log_event_says_the_user_and_the_scope_escaped_and_bounded()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        List<(int Id, string Text)> logged = [];
        using ServiceProvider host = Outdated(
            file,
            ApplyAllowed,
            services => services.AddLogging(builder => builder.AddProvider(new RecordingProvider(logged))));
        using IServiceScope scope = host.CreateScope();

        FisherSchemaApplyResult result = await ServiceOf(scope).ApplyAsync(Scope, Phrase, TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeTrue(result.Message);
        (int _, string text) = logged.Should().ContainSingle(static x => x.Id == 9802).Subject;
        text.Should().Contain("applied schema changes to Fisher store default, database store.db").And.Contain("Fisher reported");
        text.Should().NotContain(file.Folder, "a path is never logged");
    }

    private static void AcmeOnly(IServiceCollection services) =>
        services.AddAuthorizationBuilder().AddPolicy("acme-only", static policy => policy.RequireAssertion(static context => context.Resource is FisherStoreResource { TenantId: "acme" }));

    private static void WithoutTenant(IServiceCollection services) =>
        services.AddAuthorizationBuilder().AddPolicy("whole-file", static policy => policy.RequireAssertion(static context => context.Resource is FisherStoreResource { TenantId: null }));

    [Fact]
    public async Task The_whole_file_rule_holds_with_a_policy_that_admits_one_tenant_only_whichever_tenant_is_selected()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        FisherFileProof before = FisherFileProof.Of(file.Folder);
        CancellationToken ct = TestContext.Current.CancellationToken;
        StudioScope acme = Scope with { TenantId = "acme" };

        // A store policy that says yes to "acme" and to nothing else: asked, as it must be, about the file and no tenant, it says no, so the visitor on tenant acme is refused all three.
        using (ServiceProvider host = Outdated(file, options =>
        {
            ApplyAllowed(options);
            options.StoreAuthorizationPolicy = "acme-only";
        }, AcmeOnly))
        {
            using IServiceScope scope = host.CreateScope();

            (await ServiceOf(scope).CheckAsync(acme, ct)).Refusal.Should().Be(FisherWords.SchemaNotAuthorized);
            (await ServiceOf(scope).PreviewAsync(acme, ct)).Refusal.Should().Be(FisherWords.SchemaNotAuthorized);
            Func<Task> apply = () => ServiceOf(scope).ApplyAsync(acme, Phrase, ct);
            await apply.Should().ThrowAsync<StudioNotAuthorizedException>();
            Entries(scope).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
        }

        // The write policy likewise: only the apply asks it.
        using (ServiceProvider host = Outdated(file, options =>
        {
            ApplyAllowed(options);
            options.WriteAuthorizationPolicy = "acme-only";
        }, AcmeOnly))
        {
            using IServiceScope scope = host.CreateScope();

            Func<Task> apply = () => ServiceOf(scope).ApplyAsync(acme, Phrase, ct);
            await apply.Should().ThrowAsync<StudioNotAuthorizedException>();
        }

        // The control: a policy that admits only the tenant-less question lets a visitor on tenant acme through, which is what asking about the whole file means.
        using (ServiceProvider host = Outdated(file, options =>
        {
            ApplyAllowed(options);
            options.StoreAuthorizationPolicy = "whole-file";
            options.WriteAuthorizationPolicy = "whole-file";
        }, WithoutTenant))
        {
            using IServiceScope scope = host.CreateScope();

            (await ServiceOf(scope).CheckAsync(acme, ct)).Status.Should().Be(FisherSchemaStatus.Differs);
            (await ServiceOf(scope).PreviewAsync(acme, ct)).HasSql.Should().BeTrue();
        }

        FisherFileProof.Of(file.Folder).Hashes.Should().Equal(before.Hashes);
    }

    [Fact]
    public async Task A_store_that_creates_nothing_by_itself_is_offered_and_applied_its_missing_tables_under_CreateOrUpdate()
    {
        using TempFiles files = new();
        files.Touch("store.db");
        using ServiceProvider host = Host(
            o =>
            {
                FisherStoreFile.Configure(o, files.FileNamed("store.db"), tenanted: false);
                o.AutoCreateSchemaObjects = AutoCreate.None;
            },
            ApplyAllowed);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;

        FisherSchemaCheck check = await ServiceOf(scope).CheckAsync(Scope, ct);

        check.Status.Should().Be(FisherSchemaStatus.Differs);
        check.Host!.AutoCreate.Should().Be("None");
        (await ServiceOf(scope).PreviewAsync(Scope, ct)).HasSql.Should().BeTrue();

        FisherSchemaApplyResult result = await ServiceOf(scope).ApplyAsync(Scope, Phrase, ct);

        result.Succeeded.Should().BeTrue(result.Message);
        (await ServiceOf(scope).CheckAsync(Scope, ct)).Status.Should().Be(FisherSchemaStatus.Matches);
    }

    [Theory]
    [InlineData("Data Source=:memory:")]
    [InlineData("Data Source=memdb;Mode=Memory;Cache=Shared")]
    [InlineData("Data Source=file:memdb?mode=memory&cache=shared")]
    [InlineData("Data Source=file::memory:?cache=shared")]
    public async Task Apply_refuses_every_memory_database_audited_and_the_panel_offers_nothing(string connectionString)
    {
        using ServiceProvider host = Host(o => o.Connection(connectionString), ApplyAllowed);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        IDocumentStore store = host.GetRequiredService<IDocumentStore>();
        FisherTenancyListing listing = await scope.ServiceProvider.GetRequiredService<FisherTenancyReader>().ListAsync("default", store, ct);
        StudioScope memory = new("default", listing.Files.Single().Identity, null);

        FisherSchemaApplyResult result = await ServiceOf(scope).ApplyAsync(memory, "anything", ct);

        result.Succeeded.Should().BeFalse();
        result.Message.Should().Be(FisherWords.SchemaNoFileToApply);
        StudioActionLogEntry entry = Entries(scope).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Refused);
        entry.Message.Should().Be(FisherWords.SchemaNoFileToApply);

        // The check never offers the phrase that an apply would want.
        (await ServiceOf(scope).CheckAsync(memory, ct)).File?.ConfirmationPhrase.Should().BeNullOrEmpty();
    }

    [Fact]
    public async Task A_suspended_tenants_apply_is_refused_before_Fisher_is_asked_audited_and_registers_nothing()
    {
        using TempFiles files = new();
        files.Touch("acme.db");
        DirectoryTenantSource source = new(files.Path);
        using ServiceProvider host = Host(
            o =>
            {
                o.MultiTenantedDatabasesFrom(source);
                o.Schema.For<Sighting>();
            },
            ApplyAllowed);
        using IServiceScope scope = host.CreateScope();
        IDocumentStore store = host.GetRequiredService<IDocumentStore>();
        StudioScope acme = new("default", "acme", null);
        CancellationToken ct = TestContext.Current.CancellationToken;
        source.Suspend("acme");
        int registered = store.Tenancy.AllDatabases().Count;

        FisherSchemaApplyResult result = await ServiceOf(scope).ApplyAsync(acme, "acme.db in default/acme", ct);

        result.Succeeded.Should().BeFalse();
        result.Message.Should().Be(FisherWords.SchemaTenantSuspended("acme"));
        Entries(scope).Should().ContainSingle().Which.Message.Should().Be(FisherWords.SchemaTenantSuspended("acme"));
        store.Tenancy.AllDatabases().Should().HaveCount(registered);
        new FileInfo(files.FileNamed("acme.db")).Length.Should().Be(0);
    }

    [Fact]
    public void Fisher_throwing_for_a_suspended_tenant_the_listing_did_not_mark_is_a_sentence_and_not_an_exception()
    {
        using TempFiles files = new();
        files.Touch("acme.db");
        DirectoryTenantSource source = new(files.Path);
        using DocumentStore store = DocumentStore.For(o => o.MultiTenantedDatabasesFrom(source));
        source.Suspend("acme");
        FisherFile acme = new("acme", files.ConnectionStringFor("acme.db"), ["acme"], isShared: false, isDisabled: false, tenantListComplete: true);

        (FisherDatabase? database, string? refusal) = FisherSchemaApplier.Find(store, acme);

        database.Should().BeNull();
        refusal.Should().Be(FisherWords.SchemaTenantSuspended("acme"));
    }

    [Fact]
    public void A_database_Fisher_holds_for_another_file_than_the_confirmed_one_is_refused()
    {
        using TempFiles files = new();
        files.Touch("old.db");
        files.Touch("new.db");
        InMemoryTenantSource source = new InMemoryTenantSource()
            .Add(StorageConstants.DefaultTenantId, files.ConnectionStringFor("default.db"))
            .Add("acme", files.ConnectionStringFor("old.db"));
        using DocumentStore store = DocumentStore.For(o => o.MultiTenantedDatabasesFrom(source));

        // Fisher resolves the tenant against the old file and keeps it; the registration then moves.
        _ = store.Tenancy.DatabaseFor("acme");
        source.Add("acme", files.ConnectionStringFor("new.db"));

        FisherFile read = new("acme", files.ConnectionStringFor("new.db"), ["acme"], isShared: false, isDisabled: false, tenantListComplete: true);
        FisherFile same = new("acme", files.ConnectionStringFor("old.db"), ["acme"], isShared: false, isDisabled: false, tenantListComplete: true);

        FisherSchemaApplier.Find(store, read).Should().Be(((FisherDatabase?) null, (string?) FisherWords.SchemaFisherOtherFile("new.db")));
        FisherSchemaApplier.Find(store, same).Database.Should().NotBeNull("the control: the file Fisher holds is the one that was read");

        // The file's key is the one rule: the same file spelled another way (a relative segment, a URI, a respelled case where the system ignores it) is the file Fisher holds.
        FisherFile respelled = new("acme", "Data Source=" + System.IO.Path.Combine(files.Path, ".", "old.db"), ["acme"], isShared: false, isDisabled: false, tenantListComplete: true);

        FisherSchemaApplier.Find(store, respelled).Database.Should().NotBeNull("two spellings of one path are one file");
    }

    [Fact]
    public async Task Two_files_with_one_name_are_told_apart_by_the_confirmation_and_one_read_for_the_first_cannot_apply_the_second()
    {
        using TempFiles files = new();
        Directory.CreateDirectory(files.FileNamed("a"));
        Directory.CreateDirectory(files.FileNamed("b"));
        files.Touch("a/store.db");
        files.Touch("b/store.db");
        using ServiceProvider host = Host(
            o =>
            {
                o.Events.TenancyStyle = TenancyStyle.Conjoined;
                o.MultiTenantedDatabases(tenants => tenants
                    .AddTenant("a", files.ConnectionStringFor("a/store.db"))
                    .AddTenant("b", files.ConnectionStringFor("b/store.db")));
                o.Schema.For<Sighting>();
            },
            ApplyAllowed);
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        StudioScope a = new("default", "a", null);
        StudioScope b = new("default", "b", null);

        string phraseA = (await ServiceOf(scope).CheckAsync(a, ct)).File!.ConfirmationPhrase;
        string phraseB = (await ServiceOf(scope).CheckAsync(b, ct)).File!.ConfirmationPhrase;

        phraseA.Should().Be("store.db in default/a");
        phraseB.Should().Be("store.db in default/b");

        Func<Task> apply = () => ServiceOf(scope).ApplyAsync(b, phraseA, ct);

        (await apply.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(FisherWords.SchemaConfirmationMismatch);
        new FileInfo(files.FileNamed("b/store.db")).Length.Should().Be(0);
        new FileInfo(files.FileNamed("a/store.db")).Length.Should().Be(0);
        Entries(scope).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task The_audited_user_is_escaped_and_bounded_in_the_log_and_the_sql_in_the_ring_is_escaped_once()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        string user = "evil\nuser" + new string('x', 400);
        List<(int Id, string Text)> logged = [];
        using ServiceProvider host = Outdated(
            file,
            ApplyAllowed,
            services =>
            {
                services.AddLogging(builder => builder.AddProvider(new RecordingProvider(logged)));
                services.AddScoped<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>(_ =>
                {
                    DataStudio.Marten.Tests.Support.TestAuthenticationStateProvider provider = new();
                    provider.SignIn(user);
                    return provider;
                });
            });
        using IServiceScope scope = host.CreateScope();

        FisherSchemaApplyResult result = await ServiceOf(scope).ApplyAsync(Scope, Phrase, TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeTrue(result.Message);
        (int _, string text) = logged.Should().ContainSingle(static x => x.Id == 9802).Subject;
        string userPart = text["Data Studio user ".Length..text.IndexOf(" applied schema changes", StringComparison.Ordinal)];
        userPart.Should().StartWith(@"evil\nuser", "a line break is written as an escape, never kept").And.NotContain("\n").And.Contain("… (", "a name is cut at 256 characters and says how long it was");
        userPart.Length.Should().BeLessThan(user.Length).And.BeLessThanOrEqualTo(300);
        text.Should().NotContain(new string('x', 300));

        StudioActionLogEntry entry = Entries(scope).Should().ContainSingle().Subject;
        entry.Message.Should().NotContain("\n", "no raw line break is kept in the ring").And.Contain(@"\n", "the SQL's line breaks are escaped").And.NotContain(@"\\n", "and escaped once, never twice");
    }

    private sealed class RecordingProvider(List<(int, string)> logged) : Microsoft.Extensions.Logging.ILoggerProvider
    {
        public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => new Recorder(logged);

        public void Dispose()
        {
        }

        private sealed class Recorder(List<(int, string)> logged) : Microsoft.Extensions.Logging.ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

            public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (logged)
                {
                    logged.Add((eventId.Id, formatter(state, exception)));
                }
            }
        }
    }
}
