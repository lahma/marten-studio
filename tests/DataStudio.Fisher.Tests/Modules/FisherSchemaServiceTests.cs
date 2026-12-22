using Fisher;

using JasperFx;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Schema;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// The Schema page's service on real Fisher files: the four outcomes of the check (an applied file, an outdated one, a 0-byte one and a missing one), and the preview.
/// Neither changes a file: both leave the folder as they found it.
/// </summary>
public class FisherSchemaServiceTests
{
    private static readonly StudioScope Scope = new("default", "store.db", null);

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

    private static IFisherSchemaService ServiceOf(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<IFisherSchemaService>();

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
    public async Task A_check_and_a_preview_of_a_runtime_tenants_file_register_no_tenant()
    {
        using TempFiles files = new();
        files.Touch("acme.db");
        using ServiceProvider host = Host(
            o =>
            {
                o.MultiTenantedDatabasesInDirectory(files.Path);
                o.Schema.For<Sighting>();
            });
        using IServiceScope scope = host.CreateScope();
        IDocumentStore store = host.GetRequiredService<IDocumentStore>();
        StudioScope acme = new("default", "acme", null);
        CancellationToken ct = TestContext.Current.CancellationToken;
        int registered = store.Tenancy.AllDatabases().Count;

        FisherSchemaCheck check = await ServiceOf(scope).CheckAsync(acme, ct);
        FisherSchemaPreview preview = await ServiceOf(scope).PreviewAsync(acme, ct);

        check.Status.Should().Be(FisherSchemaStatus.Differs);
        preview.HasSql.Should().BeTrue();
        store.Tenancy.AllDatabases().Should().HaveCount(registered, "a check and a preview register no tenant");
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

        // A store policy that says yes to "acme" and to nothing else: asked, as it must be, about the file and no tenant, it says no, so the visitor on tenant acme is refused both.
        using (ServiceProvider host = Outdated(file, static options => options.StoreAuthorizationPolicy = "acme-only", AcmeOnly))
        {
            using IServiceScope scope = host.CreateScope();

            (await ServiceOf(scope).CheckAsync(acme, ct)).Refusal.Should().Be(FisherWords.SchemaNotAuthorized);
            (await ServiceOf(scope).PreviewAsync(acme, ct)).Refusal.Should().Be(FisherWords.SchemaNotAuthorized);
        }

        // The control: a policy that admits only the tenant-less question lets a visitor on tenant acme through, which is what asking about the whole file means.
        using (ServiceProvider host = Outdated(file, static options => options.StoreAuthorizationPolicy = "whole-file", WithoutTenant))
        {
            using IServiceScope scope = host.CreateScope();

            (await ServiceOf(scope).CheckAsync(acme, ct)).Status.Should().Be(FisherSchemaStatus.Differs);
            (await ServiceOf(scope).PreviewAsync(acme, ct)).HasSql.Should().BeTrue();
        }

        FisherFileProof.Of(file.Folder).Hashes.Should().Equal(before.Hashes);
    }

    [Fact]
    public async Task A_store_that_creates_nothing_by_itself_is_shown_its_missing_tables()
    {
        using TempFiles files = new();
        files.Touch("store.db");
        using ServiceProvider host = Host(
            o =>
            {
                FisherStoreFile.Configure(o, files.FileNamed("store.db"), tenanted: false);
                o.AutoCreateSchemaObjects = AutoCreate.None;
            });
        using IServiceScope scope = host.CreateScope();
        CancellationToken ct = TestContext.Current.CancellationToken;

        FisherSchemaCheck check = await ServiceOf(scope).CheckAsync(Scope, ct);

        check.Status.Should().Be(FisherSchemaStatus.Differs);
        check.Host!.AutoCreate.Should().Be("None");
        (await ServiceOf(scope).PreviewAsync(Scope, ct)).HasSql.Should().BeTrue();
    }
}
