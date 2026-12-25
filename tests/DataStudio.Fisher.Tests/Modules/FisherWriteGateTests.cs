using Fisher;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Services;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// The Fisher module's write gate and its two front doors, on a real Fisher file: the capability, the two policies and the audit in the order the Schema page's apply has them, the typed scope and the
/// guarded read, and rule W-T (which file Fisher will pick) over every tenancy.
/// </summary>
public class FisherWriteGateTests
{
    private static readonly StudioScope Scope = new("default", "store.db", null);

    private const string Action = "Test write";

    private static ServiceProvider Host(FisherStoreFile file, Action<FisherOptions>? options = null, Action<IServiceCollection>? register = null) =>
        FisherHost.Build(options, services =>
        {
            services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: false));
            register?.Invoke(services);
        });

    private static StudioActionLogEntry[] Entries(IServiceScope scope) =>
        [.. scope.ServiceProvider.GetRequiredService<StudioActionLog>().GetLatest().Where(static x => x.Action == Action)];

    private static FisherFile FileOf(string identity, params string[] tenants) =>
        new(identity, "Data Source=" + identity + ".db", tenants, isShared: tenants.Length > 1, tenantListComplete: true);

    [Fact]
    public async Task A_capability_that_is_off_is_refused_before_anything_is_resolved_and_audited()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();

        await FluentActions.Awaiting(() => scope.ServiceProvider.GetRequiredService<FisherWriteGate>().AuthorizeAsync(StudioCapability.EditDocuments, Scope, Action, "target", cancellationToken: TestContext.Current.CancellationToken).AsTask())
            .Should().ThrowAsync<StudioCapabilityDeniedException>();

        StudioActionLogEntry entry = Entries(scope).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Refused);
        entry.Capability.Should().Be("EditDocuments");
    }

    [Fact]
    public async Task A_capability_that_is_on_resolves_the_scope_to_the_store_the_file_and_its_database()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file, options => options.Capabilities = new FisherCapabilities { EditDocuments = true });
        using IServiceScope scope = host.CreateScope();

        FisherResolvedScope resolved = await scope.ServiceProvider.GetRequiredService<FisherWriteGate>()
            .AuthorizeAsync(StudioCapability.EditDocuments, Scope, Action, "target", cancellationToken: TestContext.Current.CancellationToken);

        resolved.StoreKey.Should().Be("default");
        resolved.File.FileName.Should().Be("store.db");
        resolved.File.Exists.Should().BeTrue();
        resolved.Database.Identity.Should().Be(resolved.File.Identity);
        resolved.TenantId.Should().BeNull();
        Entries(scope).Should().BeEmpty("a write audits its own outcome; the gate audits only a refusal");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Each_policy_that_says_no_is_audited_and_the_one_that_refused_is_the_one_logged(bool storePolicy)
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        CapturingLoggerProvider log = new();
        using ServiceProvider host = Host(
            file,
            options =>
            {
                options.Capabilities = new FisherCapabilities { EditDocuments = true };

                // The store policy refuses, or the store policy passes and the write policy refuses: the name logged with event 9203 is the one that said no.
                options.StoreAuthorizationPolicy = storePolicy ? "stores-no" : "yes";
                options.WriteAuthorizationPolicy = storePolicy ? null : "writes-no";
            },
            services =>
            {
                services.AddLogging(builder => builder.AddProvider(log));
                services.AddAuthorizationBuilder()
                    .AddPolicy("yes", static policy => policy.RequireAssertion(static _ => true))
                    .AddPolicy("stores-no", static policy => policy.RequireAssertion(static _ => false))
                    .AddPolicy("writes-no", static policy => policy.RequireAssertion(static _ => false));
            });
        using IServiceScope scope = host.CreateScope();

        await FluentActions.Awaiting(() => scope.ServiceProvider.GetRequiredService<FisherWriteGate>().AuthorizeAsync(StudioCapability.EditDocuments, Scope, Action, "target", cancellationToken: TestContext.Current.CancellationToken).AsTask())
            .Should().ThrowAsync<StudioNotAuthorizedException>().Where(x => x.RefusedBy == (storePolicy ? StudioPolicyKind.Scope : StudioPolicyKind.Write));

        Entries(scope).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
        log.Messages.Where(static x => x.Id == 9203).Should().ContainSingle().Which.Text.Should().EndWith("by policy " + (storePolicy ? "stores-no" : "writes-no"));
    }

    /// <summary>
    /// A database is matched whatever the case of its name, so a store policy that refuses it by its own name is passed by another spelling, and refuses when it is asked again by the name that matched
    /// (<c>StudioSourceResolver</c>). That is the store policy's refusal too, and is logged as one.
    /// </summary>
    [Fact]
    public async Task A_store_policy_that_refuses_only_the_databases_own_name_is_the_one_logged()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        CapturingLoggerProvider log = new();
        using ServiceProvider host = Host(
            file,
            options =>
            {
                options.Capabilities = new FisherCapabilities { EditDocuments = true };
                options.StoreAuthorizationPolicy = "not-store.db";
                options.WriteAuthorizationPolicy = "yes";
            },
            services =>
            {
                services.AddLogging(builder => builder.AddProvider(log));
                services.AddAuthorizationBuilder()
                    .AddPolicy("yes", static policy => policy.RequireAssertion(static _ => true))
                    .AddPolicy("not-store.db", static policy => policy.RequireAssertion(static context => context.Resource is not FisherStoreResource { Database: "store.db" }));
            });
        using IServiceScope scope = host.CreateScope();

        await FluentActions.Awaiting(() => scope.ServiceProvider.GetRequiredService<FisherWriteGate>().AuthorizeAsync(StudioCapability.EditDocuments, Scope with { DatabaseId = "STORE.DB" }, Action, "target", cancellationToken: TestContext.Current.CancellationToken).AsTask())
            .Should().ThrowAsync<StudioNotAuthorizedException>().Where(static x => x.RefusedBy == StudioPolicyKind.Scope);

        Entries(scope).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
        log.Messages.Where(static x => x.Id == 9203).Should().ContainSingle().Which.Text.Should().Contain("database store.db,", "it passes STORE.DB").And.EndWith("by policy not-store.db");
    }

    [Fact]
    public async Task A_file_that_does_not_exist_is_never_opened_and_the_gate_audits_the_failure_itself()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        string missing = Path.Combine(file.Folder, "gone.db");
        using ServiceProvider host = FisherHost.Build(
            options => options.Capabilities = new FisherCapabilities { EditDocuments = true },
            services => services.AddFisher(o => FisherStoreFile.Configure(o, missing, tenanted: false)));
        using IServiceScope scope = host.CreateScope();
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        await FluentActions.Awaiting(() => scope.ServiceProvider.GetRequiredService<FisherWriteGate>().AuthorizeAsync(StudioCapability.EditDocuments, new StudioScope("default", "gone.db", null), Action, "target", cancellationToken: TestContext.Current.CancellationToken).AsTask())
            .Should().ThrowAsync<KeyNotFoundException>();

        File.Exists(missing).Should().BeFalse("a file that does not exist is never opened, so never created");

        // REVIEW-4F F2: the gate audits what it cannot resolve itself, once, in the studio's own sentence: a caller adds nothing.
        StudioActionLogEntry entry = Entries(scope).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Failed);
        entry.Capability.Should().Be("EditDocuments");
        entry.Message.Should().Be(FisherWords.DatabaseNotCreated("gone.db", "gone.db", "default"));
        FisherFileProof.Of(file.Folder).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task A_read_runs_on_the_guarded_connection_and_sees_the_declared_tables_against_the_files_columns()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        FisherFileProof before = FisherFileProof.Of(file.Folder);
        CancellationToken ct = TestContext.Current.CancellationToken;

        FisherResolvedScope resolved = await scope.ServiceProvider.GetRequiredService<FisherScope>().ResolveAsync(Scope, cancellationToken: ct);
        (bool Events, bool Ghost) tables = await scope.ServiceProvider.GetRequiredService<FisherReadSession>()
            .ReadAsync(resolved, static (_, schema) => (schema.Events.Created, schema.Document("ghost").Created), ct);

        tables.Events.Should().BeTrue();
        tables.Ghost.Should().BeFalse("the options declare no such table, and the file has none");

        // A statement that would write is refused by the connection itself (D52).
        await FluentActions.Awaiting(() => scope.ServiceProvider.GetRequiredService<FisherReadSession>().ReadAsync(
                resolved,
                static connection =>
                {
                    using Microsoft.Data.Sqlite.SqliteCommand command = connection.CreateCommand();
                    command.CommandText = "create table studio_must_not_exist (x integer)";
                    return command.ExecuteNonQuery();
                },
                ct))
            .Should().ThrowAsync<Microsoft.Data.Sqlite.SqliteException>().Where(static x => x.SqliteErrorCode == 23, "SQLITE_AUTH: the SQLite module's authorizer allows only reads, and refuses the write while it is prepared (D52)");

        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    [Fact]
    public void A_single_file_store_is_always_the_file_fisher_will_pick()
    {
        FisherWriteGate.WhichFile(FisherTenancyKind.Single, FileOf("store"), [FileOf("store")], null, "default").Should().BeNull();
        FisherWriteGate.WhichFile(FisherTenancyKind.Single, FileOf("store"), [FileOf("store")], "acme", "default").Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_tenants_own_file_is_picked_only_with_that_tenant_and_the_default_tenants_with_none(bool dynamicTenancy)
    {
        FisherTenancyKind kind = dynamicTenancy ? FisherTenancyKind.Dynamic : FisherTenancyKind.Separate;
        FisherFile defaults = FileOf("main", JasperFx.StorageConstants.DefaultTenantId);
        FisherFile acme = FileOf("acme", "acme");
        FisherFile shared = FileOf("pool", "red", "blue");
        FisherFile[] listing = [defaults, acme, shared];

        FisherWriteGate.WhichFile(kind, defaults, listing, null, "default").Should().BeNull("no tenant is the default tenant's file");
        FisherWriteGate.WhichFile(kind, acme, listing, "acme", "default").Should().BeNull();
        FisherWriteGate.WhichFile(kind, shared, listing, "blue", "default").Should().BeNull();

        FisherWriteGate.WhichFile(kind, acme, listing, null, "default").Should().Be(FisherWords.WriteNeedsTheTenantOfThisFile("acme", "acme.db", "default"), "a tenant's own file with no tenant selected is refused, never written elsewhere");
        FisherWriteGate.WhichFile(kind, acme, listing, "globex", "default").Should().Be(FisherWords.WriteTenantIsNotInThisFile("globex", "acme.db", "default"));
        FisherWriteGate.WhichFile(kind, defaults, listing, "acme", "default").Should().Be(FisherWords.WriteTenantIsNotInThisFile("acme", "main.db", "default"));
    }

    /// <summary>
    /// REVIEW-4F F5: Fisher resolves tenants without regard to case, so on a case-sensitive file system two files can hold tenants that are one tenant to it (<c>Acme.db</c> and <c>acme.db</c>), and it
    /// answers from whichever it resolved first. A write to either is refused; the same tenant in one file under two cases, and two tenants that merely look alike, are not.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_tenant_held_by_two_files_under_ids_that_differ_in_case_is_refused_as_ambiguous(bool dynamicTenancy)
    {
        FisherTenancyKind kind = dynamicTenancy ? FisherTenancyKind.Dynamic : FisherTenancyKind.Separate;
        FisherFile upper = FileOf("Acme", "Acme");
        FisherFile lower = FileOf("acme", "acme");
        FisherFile other = FileOf("globex", "globex");
        FisherFile[] listing = [upper, lower, other];

        string ambiguous = FisherWords.WriteTenantIsAmbiguous("Acme", "default");

        FisherWriteGate.WhichFile(kind, upper, listing, "Acme", "default").Should().Be(ambiguous);
        FisherWriteGate.WhichFile(kind, lower, listing, "acme", "default").Should().Be(FisherWords.WriteTenantIsAmbiguous("acme", "default"));
        FisherWriteGate.WhichFile(kind, other, listing, "globex", "default").Should().BeNull("a tenant that is held once is not ambiguous");

        // One file that lists a tenant under two cases is one file: Fisher can only write that one.
        FisherFile both = FileOf("both", "Acme", "acme");
        FisherWriteGate.WhichFile(kind, both, [both, other], "Acme", "default").Should().BeNull();
    }

    [Fact]
    public void A_tenancy_of_the_applications_own_is_refused_because_the_studio_cannot_tell_which_file_a_write_reaches()
    {
        FisherWriteGate.WhichFile(FisherTenancyKind.Other, FileOf("x"), [FileOf("x")], null, "default").Should().Be(FisherWords.WriteTenancyIsNotKnown("default"));
    }

    /// <summary>A logger provider that keeps what is logged, with the event's id.</summary>
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<(int Id, string Text)> messages = new();

        public IReadOnlyList<(int Id, string Text)> Messages => [.. messages];

        public ILogger CreateLogger(string categoryName) => new Capturing(messages);

        public void Dispose()
        {
        }

        private sealed class Capturing(System.Collections.Concurrent.ConcurrentQueue<(int Id, string Text)> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                sink.Enqueue((eventId.Id, formatter(state, exception)));
        }
    }
}
