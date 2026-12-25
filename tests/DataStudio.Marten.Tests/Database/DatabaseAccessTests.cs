using DataStudio.Database.Services.Database;
using DataStudio.Services;
using Marten;
using Marten.Schema;

using DataStudio.Marten.Services;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using DataStudio.Database.Components.Pages.Database;

namespace DataStudio.Marten.Tests.Database;

/// <summary>
/// Acceptance 2: <c>BrowseDatabase</c> against the capability, <c>ReadOnly</c> and the write policy - and
/// the resource the policy is shown, which never carries a tenant.
/// </summary>
/// <remarks>
/// A real studio container over a store that never connects, as <c>CapabilityGatingMatrixTests</c> uses:
/// every refusal asserted here happens before a connection could be opened, so a gate that ran too late
/// would fail on the unreachable host rather than quietly pass.
/// </remarks>
public class DatabaseAccessTests
{
    private const string DummyConnectionString =
        "Host=marten-studio-database-access.invalid;Database=none;Username=none;Password=none";

    private const string StorePolicy = "store-policy";
    private const string WritePolicy = "write-policy";

    /// <summary>The visitor has a tenant selected; nothing the browser reads is that tenant's.</summary>
    private static readonly StudioScope TenantScope = new("default", string.Empty, "acme");

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    /// <summary>
    /// The whole truth table: only capability on, <c>ReadOnly</c> off and the policy's yes let a visitor
    /// through, and each refusal is the one the first closed gate owns.
    /// </summary>
    /// <remarks>
    /// The expected refusal is passed by name: xunit needs a public test method, and
    /// <see cref="DatabaseRefusal" /> is internal.
    /// </remarks>
    [Theory]
    [InlineData(false, false, true, nameof(DatabaseRefusal.CapabilityOff))]
    [InlineData(false, false, false, nameof(DatabaseRefusal.CapabilityOff))]
    [InlineData(false, true, true, nameof(DatabaseRefusal.ReadOnly))]
    [InlineData(false, true, false, nameof(DatabaseRefusal.ReadOnly))]
    [InlineData(true, true, true, nameof(DatabaseRefusal.ReadOnly))]
    [InlineData(true, true, false, nameof(DatabaseRefusal.ReadOnly))]
    [InlineData(true, false, false, nameof(DatabaseRefusal.WritePolicy))]
    [InlineData(true, false, true, nameof(DatabaseRefusal.None))]
    public async Task Capability_ReadOnly_and_the_write_policy_decide_in_that_order(
        bool capability,
        bool readOnly,
        bool policyAllows,
        string expectedRefusal)
    {
        DatabaseRefusal expected = Enum.Parse<DatabaseRefusal>(expectedRefusal);

        await using Harness harness = Harness.Create(options =>
        {
            options.Capabilities.BrowseDatabase = capability;
            options.ReadOnly = readOnly;
        });

        harness.Policies.Allow(resource => resource.Capability is null || policyAllows);

        DatabaseBrowseGrant grant = await harness.Access.RequireBrowseAsync(TenantScope, "Test", "quartz.qrtz_triggers", Token);

        grant.Refusal.Should().Be(expected);
        grant.Allowed.Should().Be(expected == DatabaseRefusal.None);

        if (expected == DatabaseRefusal.None)
        {
            grant.Resolved!.Scope.TenantId.Should().BeNull("the scope is resolved as the database as a whole");
            harness.Ring.GetLatest().Should().BeEmpty("a grant is recorded by whoever then reads");
            return;
        }

        StudioActionLogEntry entry = harness.Ring.GetLatest().Should().ContainSingle().Which;
        entry.Outcome.Should().Be(StudioActionOutcome.Refused);
        entry.Action.Should().Be("Test");
        entry.Target.Should().Be("quartz.qrtz_triggers");

        grant.Reason.Should().Contain(expected switch
        {
            DatabaseRefusal.CapabilityOff => "MartenOptions.Capabilities.BrowseDatabase",
            DatabaseRefusal.ReadOnly => "MartenOptions.ReadOnly",
            _ => "WriteAuthorizationPolicy",
        });

        if (expected is DatabaseRefusal.CapabilityOff or DatabaseRefusal.ReadOnly)
        {
            harness.Policies.Calls.Should().BeEmpty(
                "a capability that is off is answered before anybody is asked who is asking");
        }
    }

    /// <summary>
    /// The resource the policy sees has no tenant, although the visitor's scope has one - and the write
    /// policy is asked with the capability named.
    /// </summary>
    [Fact]
    public async Task The_policy_is_asked_about_the_database_as_a_whole_with_no_tenant()
    {
        await using Harness harness = Harness.Create(static options => options.Capabilities.BrowseDatabase = true);

        await harness.Access.RequireBrowseAsync(TenantScope, "Test", "x.y", Token);

        harness.Policies.Calls.Should().NotBeEmpty();
        harness.Policies.Calls.Should().OnlyContain(static x => x.Resource.TenantId == null,
            "non-Marten data is not tenant-scoped, so a read of it is a read for every tenant");

        harness.Policies.Calls.Should().Contain(static x =>
            x.Policy == WritePolicy && x.Resource.Capability == nameof(StudioCapability.BrowseDatabase));
        harness.Policies.Calls.Should().Contain(static x => x.Policy == StorePolicy && x.Resource.Capability == null);
    }

    /// <summary>
    /// The page's question asks exactly what the enforcement asks, so a control drawn enabled is one whose
    /// service call passes - and a tenant-restricted handler says no to both, naming the same policy: the
    /// store policy, which is asked first and refuses a resource with no tenant.
    /// </summary>
    [Fact]
    public async Task The_pages_question_and_the_enforcement_agree_for_a_tenant_restricted_visitor()
    {
        await using Harness harness = Harness.Create(static options => options.Capabilities.BrowseDatabase = true);

        // A handler that only ever lets this visitor see their own tenant - the README's shape.
        harness.Policies.Allow(static resource => resource.TenantId == "acme");

        (bool enabled, bool? authorized) = await harness.Access.EvaluateAsync(TenantScope, Token);

        enabled.Should().BeTrue();
        authorized.Should().BeFalse();

        DatabasePolicyAnswer answer = await harness.Access.EvaluatePoliciesAsync(TenantScope, Token);
        answer.Refusal.Should().Be(DatabaseRefusal.StorePolicy);

        DatabaseBrowseGrant grant = await harness.Access.RequireBrowseAsync(TenantScope, "Test", "x.y", Token);

        grant.Refusal.Should().Be(DatabaseRefusal.StorePolicy);
        grant.Reason.Should().Be(DataStudio.Marten.Services.MartenText.Instance.BrowseStorePolicyDenial);
    }

    /// <summary>
    /// F10: the resolver says which of the two policies refused, and the refusal - its value, its sentence, and
    /// the policy event 9203 names - is that one. Naming the write policy for both would send whoever reads the
    /// log to the wrong setting.
    /// </summary>
    [Theory]
    [InlineData(false, nameof(DatabaseRefusal.StorePolicy), StorePolicy, "StoreAuthorizationPolicy")]
    [InlineData(true, nameof(DatabaseRefusal.WritePolicy), WritePolicy, "WriteAuthorizationPolicy")]
    public async Task A_refusal_names_the_policy_that_said_no(
        bool storePolicyAllows,
        string expectedRefusal,
        string expectedPolicy,
        string expectedSetting)
    {
        var logs = new CapturingLoggerProvider();

        await using Harness harness = Harness.Create(
            static options => options.Capabilities.BrowseDatabase = true,
            services => services.AddSingleton<ILoggerProvider>(logs));

        harness.Policies.Allow(resource => resource.Capability is null ? storePolicyAllows : false);

        DatabaseBrowseGrant grant = await harness.Access.RequireBrowseAsync(TenantScope, "Test", "quartz.qrtz_triggers", Token);

        grant.Refusal.Should().Be(Enum.Parse<DatabaseRefusal>(expectedRefusal));
        grant.Reason.Should().Contain(expectedSetting);

        CapturedLogEntry refused = logs.Entries.Should().ContainSingle(static x => x.EventId.Id == 9203).Which;
        refused.Message.Should().EndWith("by policy " + expectedPolicy);

        harness.Ring.GetLatest().Should().ContainSingle().Which.DatabaseScope()!.TenantId.Should().BeNull();

        DatabasePolicyAnswer page = await harness.Access.EvaluatePoliciesAsync(TenantScope, Token);
        page.Refusal.Should().Be(grant.Refusal, "the page names the same policy the enforcement named");
    }

    /// <summary>
    /// Task hvtb: the same, for a policy that passes the visitor's spelling and refuses the registered names - <c>DEFAULT</c> passes, <c>default</c> does not. The sentence and event 9203 named the
    /// write policy for a refusal of the store policy, in both gates of the browser: the rows' and the definitions', whichever of its capabilities is on.
    /// </summary>
    [Theory]
    [InlineData(true, nameof(DatabaseRefusal.StorePolicy), StorePolicy, "StoreAuthorizationPolicy")]
    [InlineData(false, nameof(DatabaseRefusal.WritePolicy), WritePolicy, "WriteAuthorizationPolicy")]
    public async Task A_refusal_of_the_registered_names_names_the_policy_that_said_no(
        bool storePolicyRefuses,
        string expectedRefusal,
        string expectedPolicy,
        string expectedSetting)
    {
        foreach ((bool browse, bool definitions) in new[] { (true, false), (true, true), (false, true) })
        {
            var logs = new CapturingLoggerProvider();

            await using Harness harness = Harness.Create(
                options =>
                {
                    options.Capabilities.BrowseDatabase = browse;
                    options.Capabilities.ViewDefinitions = definitions;
                },
                services => services.AddSingleton<ILoggerProvider>(logs));

            harness.Policies.Allow(resource => resource.StoreName != "default" || storePolicyRefuses != (resource.Capability is null));

            StudioScope spelled = TenantScope with { StoreKey = "DEFAULT" };

            DatabaseBrowseGrant[] grants = browse
                ?
                [
                    await harness.Access.RequireBrowseAsync(spelled, "Test", "quartz.qrtz_triggers", Token),
                    await harness.Access.RequireDefinitionAsync(spelled, "Test", "quartz.qrtz_triggers", Token),
                ]
                : [await harness.Access.RequireDefinitionAsync(spelled, "Test", "quartz.qrtz_triggers", Token)];

            grants.Should().OnlyContain(x => x.Refusal == Enum.Parse<DatabaseRefusal>(expectedRefusal) && x.Reason!.Contains(expectedSetting));

            logs.Entries.Where(static x => x.EventId.Id == 9203).Should().HaveCount(grants.Length, "each refusal is recorded once")
                .And.OnlyContain(x => x.Message.Contains("source default,") && x.Message.EndsWith("by policy " + expectedPolicy), "the policy passes DEFAULT, so the entry may not say that it refused it");
            harness.Ring.GetLatest().Should().HaveCount(grants.Length).And.OnlyContain(static x => x.DatabaseScope()!.StoreKey == "default" && x.DatabaseScope()!.TenantId == null);
        }
    }

    /// <summary>
    /// Task hvtb: the store's own structure needs no capability, and a store policy's refusal of it is audited all the same - of the visitor's spelling, which the lookup asks, and of the registered
    /// name, which only the resolver asks. The second was answered on the page and written nowhere.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_refusal_of_the_stores_own_structure_is_audited_and_names_the_store_policy(bool byTheRegisteredNameOnly)
    {
        var logs = new CapturingLoggerProvider();

        await using Harness harness = Harness.Create(static _ => { }, services => services.AddSingleton<ILoggerProvider>(logs));

        harness.Policies.Allow(resource => byTheRegisteredNameOnly && resource.StoreName != "default");

        IDatabaseObjectService objects = harness.Resolve<IDatabaseObjectService>();
        StudioScope spelled = new("DEFAULT", string.Empty, null);

        (await objects.GetObjectAsync(spelled, "public", "orders", Token)).Refusal.Should().Be(DatabaseRefusal.ScopeRefused);
        (await objects.ListAsync(spelled, new DatabaseObjectQuery(DatabaseObjectCategory.Tables, "public"), Token)).Refusal.Should().Be(DatabaseRefusal.ScopeRefused);

        logs.Entries.Where(static x => x.EventId.Id == 9203).Should().HaveCount(2, "each refusal is recorded once")
            .And.OnlyContain(static x => x.Message.EndsWith("by policy " + StorePolicy));

        harness.Ring.GetLatest().Should().HaveCount(2).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Refused && x.Capability == nameof(StudioCapability.BrowseDatabase))
            .And.OnlyContain(x => x.DatabaseScope()!.StoreKey == (byTheRegisteredNameOnly ? "default" : "DEFAULT"), "the entry names what the policy refused");
    }

    /// <summary>
    /// F10: a read the capability refuses is refused before the visitor's tenant-bearing scope is ever
    /// resolved - so tenant discovery, which can query the database, never runs for it. The visitor here has
    /// a tenant the store cannot answer for: had the tenant been resolved first, every call would have come
    /// back "not a tenant" instead of naming the capability.
    /// </summary>
    [Fact]
    public async Task A_read_the_capability_refuses_never_resolves_the_visitors_tenant()
    {
        await using Harness harness = Harness.Create(static _ => { });

        IDatabaseObjectService objects = harness.Resolve<IDatabaseObjectService>();

        (await objects.ListAsync(TenantScope, new DatabaseObjectQuery(DatabaseObjectCategory.Tables, "quartz"), Token))
            .Refusal.Should().Be(DatabaseRefusal.CapabilityOff);
        (await objects.GetObjectAsync(TenantScope, "quartz", "qrtz_triggers", Token))
            .Refusal.Should().Be(DatabaseRefusal.CapabilityOff);
        (await objects.GetDefinitionAsync(TenantScope, new DatabaseObjectRef(DatabaseObjectKind.View, "quartz", "v"), Token))
            .Refusal.Should().Be(DatabaseRefusal.CapabilityOff);
        (await objects.GetSequenceValueAsync(TenantScope, "quartz", "qrtz_seq", Token))
            .Refusal.Should().Be(DatabaseRefusal.CapabilityOff);

        harness.Policies.Calls.Should().OnlyContain(static x => x.Resource.Capability == null,
            "only the store policy for the visitor's own scope is asked before the capability refuses");

        // The store's own structure needs no capability, so there the tenant is resolved - and refused, as a tenant the
        // store does not have: labelled as such (H1), not as a fault.
        DatabaseObjectDetail own = await objects.GetObjectAsync(TenantScope, "public", "orders", Token);
        own.Refusal.Should().Be(DatabaseRefusal.NotFound);
        own.Reason.Should().Contain("'acme' is not a tenant");
    }

    /// <summary>
    /// F7: a hidden type Marten learns after the circuit read the declarations is hidden on the very next
    /// call - the remembered classification is checked against every store's count of known document
    /// types, and read again when one has grown.
    /// </summary>
    /// <remarks>
    /// <c>FindOrResolveDocumentType</c> is what a session's first touch of an unregistered type runs
    /// (<c>StorageFeatures.FindMapping</c>); calling it directly teaches Marten the type without opening a
    /// connection to this unreachable host.
    /// </remarks>
    [Fact]
    public async Task A_hidden_type_Marten_learns_after_the_circuit_opened_is_hidden_on_the_next_call()
    {
        await using Harness harness = Harness.Create(
            static options => options.IsDocumentTypeVisible = static type => type != typeof(LateSecret));

        StudioScopeResolver resolver = harness.Resolve<StudioScopeResolver>();
        ResolvedScope resolved = await resolver.ResolveAsync(new StudioScope("default", string.Empty, null), null, Token);

        DatabaseDeclarations before = harness.Access.ReadDeclarations(resolved);
        before.Succeeded.Should().BeTrue(before.Failure);
        before.Classifier!.HiddenTables.Should().BeEmpty("nothing has touched LateSecret yet");
        before.Classifier.MayHideDocumentTypes.Should().BeTrue("the host set IsDocumentTypeVisible");

        harness.Access.ReadDeclarations(resolved).Should().BeSameAs(before, "nothing changed, so the circuit's read stands");

        // A session's first touch of the type.
        IDocumentType learned = resolved.Store.Options.FindOrResolveDocumentType(typeof(LateSecret));
        string schema = learned.TableName.Schema;
        string table = learned.TableName.Name;

        before.Classifier.ClassifyRelation(schema, table)!.Owner.Should().Be(DatabaseObjectOwner.StoreInfrastructure,
            "this is the stale answer: the table named by its mt_ prefix, not known to be hidden");

        DatabaseDeclarations after = harness.Access.ReadDeclarations(resolved);

        after.Should().NotBeSameAs(before);
        after.Classifier!.IsHiddenTable(schema, table).Should().BeTrue();
        after.Classifier.ClassifyRelation(schema, table).Should().BeNull("a hidden type's table is absent from every list");
    }

    /// <summary>
    /// PS-1b-fix: the routing reads the declarations of the source before any database of it is resolved, the gate those
    /// of the resolved scope - and the two must agree, or a schema the gate treats as a BrowseDatabase read could be routed
    /// as the store's own structure and skip RequireBrowseAsync's audited refusal (<see cref="IDatabaseDeclarationsSource" />).
    /// </summary>
    [Fact]
    public async Task The_routing_and_the_gate_read_the_same_own_schemas_and_the_same_classification()
    {
        await using Harness harness = Harness.Create(
            static options => options.IsDocumentTypeVisible = static type => type != typeof(DbSecret),
            static services => services.AddMartenStore<IElsewhereStore>(options =>
            {
                options.Connection(DummyConnectionString);
                options.DatabaseSchemaName = "elsewhere";
                options.Schema.For<DbSecret>();
            }));

        ResolvedScope resolved = await harness.Resolve<StudioScopeResolver>()
            .ResolveAsync(new StudioScope("default", string.Empty, null), null, Token);

        // Each from a circuit of its own, so that neither answer is the other's remembered read.
        DatabaseDeclarations routed;
        using (IServiceScope routing = harness.NewScope())
        {
            IStudioSourceProvider sources = routing.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
            StudioSourceRegistration registration = sources.Find("default")!;
            sources.TryResolve(registration, out IStudioSource? source).IsAvailable.Should().BeTrue();

            routed = routing.ServiceProvider.GetRequiredService<IDatabaseDeclarationsSource>().Read(source!);
        }

        DatabaseDeclarations gated;
        using (IServiceScope gate = harness.NewScope())
        {
            gated = gate.ServiceProvider.GetRequiredService<IDatabaseDeclarationsSource>().Read(resolved);
        }

        routed.Succeeded.Should().BeTrue(routed.Failure);
        gated.Succeeded.Should().BeTrue(gated.Failure);

        routed.StoreSchemas.Should().NotBeEmpty().And.Equal(gated.StoreSchemas, "own schemas come from configuration alone");
        routed.Classifier!.Stores.Select(static x => x.StoreKey).Should().Equal(gated.Classifier!.Stores.Select(static x => x.StoreKey));
        routed.Classifier.HiddenTables.Should().BeEquivalentTo(gated.Classifier.HiddenTables);
        routed.Classifier.HiddenTables.Should().NotBeEmpty("the premise: a hidden type is declared");
        routed.Classifier.MayHideDocumentTypes.Should().Be(gated.Classifier.MayHideDocumentTypes);
    }

    [Fact]
    public async Task With_the_capability_off_the_page_asks_no_policy_at_all()
    {
        await using Harness harness = Harness.Create(static _ => { });

        (bool enabled, bool? authorized) = await harness.Access.EvaluateAsync(TenantScope, Token);

        enabled.Should().BeFalse();
        authorized.Should().BeNull();
        harness.Policies.Calls.Should().BeEmpty();
    }

    /// <summary>
    /// The row gate refuses a schema <c>BrowsableSchemas</c> cannot admit from the options alone - before
    /// the database is asked, which on this unreachable host is the only way it can answer at all.
    /// </summary>
    [Fact]
    public async Task The_row_gate_refuses_a_schema_the_list_cannot_admit_before_touching_the_database()
    {
        await using Harness harness = Harness.Create(static options =>
        {
            options.Capabilities.BrowseDatabase = true;
            options.BrowsableSchemas.Add("quartz");
        });

        DatabaseRowAccessResult result = await harness.Access.RequireRowAccessAsync(TenantScope, "legacy", "orders", cancellationToken: Token);

        result.Allowed.Should().BeFalse();
        result.Refusal.Should().Be(DatabaseRefusal.SchemaNotBrowsable);
        result.Reason.Should().Contain("MartenOptions.BrowsableSchemas");

        StudioActionLogEntry entry = harness.Ring.GetLatest().Should().ContainSingle().Which;
        entry.Outcome.Should().Be(StudioActionOutcome.Refused);
        entry.Action.Should().Be(DatabaseAccess.RowsAction);
        entry.DatabaseScope()!.TenantId.Should().BeNull();
        entry.Capability.Should().Be(nameof(StudioCapability.BrowseDatabase));
    }

    /// <summary>
    /// Acceptance 4, fail closed across stores: a registered store that will not build is a store whose
    /// tables would all read as "Other", so the whole classification is refused - and the store is named, with
    /// the reason it gave, only to a visitor that store's store policy passes (SEC-fix F3, AGENTS.md D27).
    /// </summary>
    [Fact]
    public async Task A_registered_store_that_will_not_build_fails_the_classification_closed()
    {
        await using Harness harness = Harness.Create(
            static _ => { },
            static services => services.AddSingleton<IBrokenStore>(
                static _ => throw new InvalidOperationException("its connection string is wrong")));

        StudioScopeResolver resolver = harness.Resolve<StudioScopeResolver>();
        ResolvedScope resolved = await resolver.ResolveAsync(new StudioScope("default", string.Empty, null), null, Token);

        DatabaseDeclarations declarations = harness.Access.ReadDeclarations(resolved);

        declarations.Succeeded.Should().BeFalse();
        declarations.Classifier.Should().BeNull();
        declarations.Failure.Should().StartWith(MartenDatabaseDeclarationsSource.UnnamedStore + " could not be built")
            .And.NotContain(nameof(IBrokenStore), "the sentence any visitor may read names no other store");
        declarations.FailedStoreKey.Should().Be(nameof(IBrokenStore));
        declarations.NamedFailure.Should().Contain(nameof(IBrokenStore)).And.Contain(StudioSourceWords.BuildThrew(nameof(InvalidOperationException)))
            .And.NotContain("its connection string is wrong", "the host's words are the log's");

        // A visitor the broken store's own policy refuses reads "a registered Marten store", on every page the
        // sentence reaches: the browser's overview, an object page, the relationships screen's table notice.
        harness.Policies.Allow(static resource => resource.StoreName != nameof(IBrokenStore));

        IDatabaseObjectService objects = harness.Resolve<IDatabaseObjectService>();
        var scope = new StudioScope("default", string.Empty, null);

        DatabaseBrowserOverview refused = await objects.GetOverviewAsync(scope, Token);

        refused.Refusal.Should().Be(DatabaseRefusal.Unavailable);
        refused.Schemas.Should().BeEmpty("nothing is classified 'Other' when the classification cannot be completed");
        refused.Reason.Should().Be(declarations.Failure);

        DatabaseObjectDetail detail = await objects.GetObjectAsync(scope, "quartz", "qrtz_triggers", Token);
        detail.Refusal.Should().Be(DatabaseRefusal.Unavailable);
        detail.Reason.Should().NotContain(nameof(IBrokenStore)).And.NotContain("connection string");

        harness.Policies.Calls.Should().Contain(static x =>
            x.Resource.StoreName == nameof(IBrokenStore) && x.Resource.TenantId == null && x.Resource.Capability == null,
            "the broken store's own store policy is what was asked");

        // H1, D29: asked about this database by its own identity on every page, the object page included - which finds the
        // store before it resolves a database, and asked with the visitor's spelling of it (here, none at all).
        harness.Policies.Calls.Where(static x => x.Resource.StoreName == nameof(IBrokenStore)).Should()
            .OnlyContain(x => x.Resource.DatabaseIdentifier == resolved.Database.Id.Identity, "never the visitor's empty ?db=");

        // Its store policy passes: named, with its reason.
        harness.Policies.Allow(static _ => true);

        DatabaseBrowserOverview named = await objects.GetOverviewAsync(scope, Token);

        named.Refusal.Should().Be(DatabaseRefusal.Unavailable);
        named.Reason.Should().Be(declarations.NamedFailure);

        (await objects.GetObjectAsync(scope, "quartz", "qrtz_triggers", Token)).Reason.Should().Contain(nameof(IBrokenStore));
    }

    /// <summary>
    /// SEC-fix F4: another store's databases are enumerated only to name the resource a policy is shown - so with
    /// no store policy, and no write policy while the capability is on, nothing is enumerated at all. On a
    /// master-table or sharded tenancy an enumeration is a query, and the first one in the process is that
    /// store's own <c>CreateOrUpdate</c>; every document open reads this gate.
    /// </summary>
    [Theory]
    [InlineData(null, null, true, false)]
    [InlineData(null, null, false, false)]
    [InlineData(null, WritePolicy, false, false)]
    [InlineData(null, WritePolicy, true, true)]
    [InlineData(StorePolicy, null, false, true)]
    [InlineData(StorePolicy, WritePolicy, true, true)]
    public async Task Another_stores_databases_are_enumerated_only_when_a_policy_will_be_asked(
        string? storePolicy,
        string? writePolicy,
        bool capability,
        bool enumerated)
    {
        int builds = 0;

        await using Harness harness = Harness.Create(
            options =>
            {
                options.StoreAuthorizationPolicy = storePolicy;
                options.WriteAuthorizationPolicy = writePolicy;
                options.Capabilities.BrowseDatabase = capability;
            },
            services => services.AddMartenStore<IElsewhereStore>(options =>
            {
                // A tenancy with databases of its own - the shape whose enumeration can be a query - seen through a
                // proxy that counts every BuildDatabases(), which is what AllDatabases() is.
                options.MultiTenantedDatabases(tenancy =>
                    tenancy.AddMultipleTenantDatabase(DummyConnectionString, "elsewhere-db").ForTenants("acme"));
                options.DatabaseSchemaName = "elsewhere";

                DataStudio.Marten.Tests.Projections.ObservedTenancy observed =
                    DataStudio.Marten.Tests.Projections.ObservedTenancy.Over(options.Tenancy, masterTableShape: false);
                observed.OnBuildDatabases = () => Interlocked.Increment(ref builds);
                options.Tenancy = (global::Marten.Storage.ITenancy) (object) observed;
            }));

        ResolvedScope resolved = await harness.Resolve<StudioScopeResolver>()
            .ResolveAsync(new StudioScope("default", string.Empty, null), null, Token);

        // Built first, so whatever building it costs is not counted against the gate.
        harness.Resolve<IElsewhereStore>().Should().NotBeNull();
        int before = Volatile.Read(ref builds);

        try
        {
            await harness.Access.GateAsync(TenantScope, resolved, Token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The schema list needs a database, which this test has none of; the other stores came first.
        }

        int during = Volatile.Read(ref builds) - before;

        if (enumerated)
        {
            during.Should().BePositive("a policy is asked about that store, by its own identity for this database");
        }
        else
        {
            during.Should().Be(0, "nobody is asked, so nothing is enumerated");
        }
    }

    /// <summary>
    /// F8-D3 C1: another store whose tenancy is <c>DynamicMultiple</c> is never enumerated to name this
    /// database, even when a policy will be asked. The walk can only change the case of the identity it is
    /// given, and on such a tenancy <c>AllDatabases()</c> is a master or pool table read - and, the first time
    /// in the process, that table's apply (AGENTS.md D27). The theory above is the other half: the same store
    /// with a static cardinality is walked, so the counter is seen to count.
    /// </summary>
    [Fact]
    public async Task A_dynamic_stores_databases_are_never_enumerated_to_name_this_one()
    {
        int builds = 0;

        await using Harness harness = Harness.Create(
            static options => options.Capabilities.BrowseDatabase = true,
            services => services.AddMartenStore<IElsewhereStore>(options =>
            {
                options.MultiTenantedDatabases(tenancy =>
                    tenancy.AddMultipleTenantDatabase(DummyConnectionString, "elsewhere-db").ForTenants("acme"));
                options.DatabaseSchemaName = "elsewhere";

                // The theory's static tenancy, wearing a master table's cardinality: what is under test is
                // that the cardinality alone keeps the walk from starting.
                DataStudio.Marten.Tests.Projections.ObservedTenancy observed =
                    DataStudio.Marten.Tests.Projections.ObservedTenancy.Over(options.Tenancy, masterTableShape: true);
                observed.OnBuildDatabases = () => Interlocked.Increment(ref builds);
                options.Tenancy = (global::Marten.Storage.ITenancy) (object) observed;
            }));

        ResolvedScope resolved = await harness.Resolve<StudioScopeResolver>()
            .ResolveAsync(new StudioScope("default", string.Empty, null), null, Token);

        harness.Resolve<IElsewhereStore>().Options.Tenancy.Cardinality
            .Should().Be(global::JasperFx.Descriptors.DatabaseCardinality.DynamicMultiple, "the premise");

        int before = Volatile.Read(ref builds);

        try
        {
            await harness.Access.GateAsync(TenantScope, resolved, Token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The schema list needs a database, which this test has none of; the other stores came first.
        }

        (Volatile.Read(ref builds) - before).Should().Be(0, "a dynamic store's enumeration is a query, and its answer would be the identity it was given");

        MartenStoreResource asked = harness.Policies.Calls
            .Select(static x => x.Resource)
            .Last(static x => x.StoreName == nameof(IElsewhereStore));

        asked.DatabaseIdentifier.Should().Be(resolved.Database.Id.Identity, "this database's own identity, as given");
        asked.TenantId.Should().BeNull();
    }

    [Fact]
    public async Task Every_registered_stores_declarations_are_read_and_the_resolved_stores_schemas_are_its_own()
    {
        await using Harness harness = Harness.Create(static _ => { });

        StudioScopeResolver resolver = harness.Resolve<StudioScopeResolver>();
        ResolvedScope resolved = await resolver.ResolveAsync(new StudioScope("default", string.Empty, null), null, Token);

        DatabaseDeclarations declarations = harness.Access.ReadDeclarations(resolved);

        declarations.Succeeded.Should().BeTrue(declarations.Failure);
        declarations.StoreSchemas.Should().Contain("public");
        declarations.Classifier!.Stores.Should().ContainSingle(static x => x.StoreKey == "default");
    }

    /// <summary>
    /// Every failure is a value: a scope the visitor may not have comes back as a result the page draws,
    /// never as an exception. The store policy's refusal of a list, an object or a definition is audited - its
    /// sentence is the one a missing store gets, and the trail is where the difference is kept - and, POLISH
    /// P2, under <c>BrowseDatabase</c>: its target is the name somebody asked the browser for, and Activity
    /// shows such a name only to a visitor who may browse (<see cref="DatabaseAuditGate" />).
    /// Recorded with no capability, the refused <c>schema.relation</c> was shown to every store-policy reader.
    /// </summary>
    [Fact]
    public async Task A_scope_the_visitor_may_not_have_is_a_value_and_not_an_exception()
    {
        await using Harness harness = Harness.Create(static options => options.Capabilities.BrowseDatabase = true);
        harness.Policies.DenyEverything();

        IDatabaseObjectService objects = harness.Resolve<IDatabaseObjectService>();

        // H1: labelled as what it is - the store policy refusing this scope - where it read as a fault ("unavailable").
        DatabaseBrowserOverview overview = await objects.GetOverviewAsync(TenantScope, Token);
        overview.Refusal.Should().Be(DatabaseRefusal.ScopeRefused);
        overview.Reason.Should().Be("Not authorized for the requested store, database or tenant.");

        DatabaseObjectList list = await objects.ListAsync(TenantScope, new DatabaseObjectQuery(DatabaseObjectCategory.Tables), Token);
        list.Refusal.Should().Be(DatabaseRefusal.ScopeRefused);

        DatabaseObjectDetail detail = await objects.GetObjectAsync(TenantScope, "public", "orders", Token);
        detail.Refusal.Should().Be(DatabaseRefusal.ScopeRefused);

        DatabaseObjectDefinition definition = await objects.GetDefinitionAsync(
            TenantScope, new DatabaseObjectRef(DatabaseObjectKind.View, "public", "v"), Token);
        definition.Refusal.Should().Be(DatabaseRefusal.ScopeRefused);

        IReadOnlyList<StudioActionLogEntry> audited = harness.Ring.GetLatest();
        audited.Select(static x => x.Action).Should().BeEquivalentTo(
            [DatabaseAccess.ListAction, DatabaseAccess.ObjectAction, DatabaseAccess.DefinitionAction],
            "each by-name read the store policy refused is in the trail");
        audited.Should().OnlyContain(static x =>
            x.Outcome == StudioActionOutcome.Refused
            && x.Capability == nameof(StudioCapability.BrowseDatabase)
            && x.Message == "Not authorized for this store, database or tenant.");
    }

    /// <summary>
    /// H1, item 7: a refusal is labelled as what it is, and the labels enumerate nothing. The store policy is asked before
    /// anything is looked up, so a store it refuses reads the same - <see cref="DatabaseRefusal.ScopeRefused" />, the same
    /// sentence - whether it is registered or not; only a key the policy passes and that names nothing is
    /// <see cref="DatabaseRefusal.NotFound" />, which its own sentence already says.
    /// </summary>
    [Fact]
    public async Task A_refused_scope_reads_the_same_whether_or_not_the_store_exists_and_a_missing_one_says_so()
    {
        await using Harness harness = Harness.Create(static options => options.Capabilities.BrowseDatabase = true);
        harness.Policies.Allow(static resource => resource.StoreName is not ("default" or "ghost"));

        IDatabaseObjectService objects = harness.Resolve<IDatabaseObjectService>();

        DatabaseObjectDetail registered = await objects.GetObjectAsync(new StudioScope("default", string.Empty, null), "public", "orders", Token);
        DatabaseObjectDetail unregistered = await objects.GetObjectAsync(new StudioScope("ghost", string.Empty, null), "public", "orders", Token);

        (registered.Refusal, registered.Reason).Should().Be((unregistered.Refusal, unregistered.Reason),
            "a store the policy refuses reads the same whether it exists or not");
        registered.Refusal.Should().Be(DatabaseRefusal.ScopeRefused);

        (await objects.GetOverviewAsync(new StudioScope("ghost", string.Empty, null), Token)).Refusal.Should().Be(DatabaseRefusal.ScopeRefused);

        const string Hostile = "nowhere\r\nforged\u001b";
        DatabaseObjectDetail missing = await objects.GetObjectAsync(new StudioScope(Hostile, string.Empty, null), "public", "orders", Token);

        missing.Refusal.Should().Be(DatabaseRefusal.NotFound, "the policy passed it, and nothing is registered under it");
        missing.Reason.Should().Be("No Marten store is registered under '" + StudioLogValue.Cap(Hostile) + "'.",
            "the visitor's key is escaped and bounded in the sentence (H1, item 1)");

        (await objects.GetOverviewAsync(new StudioScope(Hostile, string.Empty, null), Token)).Refusal.Should().Be(DatabaseRefusal.NotFound);

        DatabasePresentation.StructureStillShown(DatabaseRefusal.ScopeRefused, DataStudio.Marten.Services.MartenText.Instance).Should().BeNull(
            "nothing of a refused scope is shown, so the page does not say its structure is");
    }

    /// <summary>
    /// H1, item 2 (D29): the gate asks both policies about the store and database the scope resolved to - the registered
    /// key and the database's own identity - never the visitor's spelling of either, so a handler that keys on the names it
    /// was promised cannot be passed by a key in another case or an empty <c>?db=</c>, and open structure the enforcement
    /// would refuse.
    /// </summary>
    [Fact]
    public async Task The_gate_asks_the_policies_by_the_registered_key_and_the_databases_identity()
    {
        await using Harness harness = Harness.Create(static options => options.Capabilities.BrowseDatabase = true);

        StudioScope spelled = new("DEFAULT", string.Empty, "acme");
        ResolvedScope resolved = await harness.Resolve<StudioScopeResolver>().ResolveAsync(spelled with { TenantId = null }, null, Token);
        harness.Policies.Calls.Clear();

        try
        {
            await harness.Access.GateAsync(spelled, resolved, Token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The schema list is read after the policies, from a database this test does not have.
        }

        harness.Policies.Calls.Should().NotBeEmpty("the premise: the gate asked the policies");
        harness.Policies.Calls.Where(static x => x.Resource.StoreName is "DEFAULT" or "default").Should().OnlyContain(
            x => x.Resource.StoreName == "default" && x.Resource.DatabaseIdentifier == resolved.Database.Id.Identity && x.Resource.TenantId == null,
            "the gate's questions name what was resolved");
        harness.Policies.Calls.Should().Contain(static x => x.Resource.Capability == nameof(StudioCapability.BrowseDatabase));
    }

    /// <summary>
    /// POLISH P2: the enforcement's own store-policy refusal - <see cref="DatabaseAccess.RequireBrowseAsync(StudioScope, string, string, CancellationToken)" />,
    /// asked before the write policy - is recorded under <c>BrowseDatabase</c> too, as the write policy's
    /// refusal always was.
    /// </summary>
    [Fact]
    public async Task The_gates_store_policy_refusal_is_recorded_under_the_capability()
    {
        await using Harness harness = Harness.Create(static options => options.Capabilities.BrowseDatabase = true);
        harness.Policies.Allow(static resource => resource.TenantId == "acme");

        DatabaseBrowseGrant grant = await harness.Access.RequireBrowseAsync(TenantScope, "Test", "hr.salaries", Token);

        grant.Refusal.Should().Be(DatabaseRefusal.StorePolicy, "the premise: the store policy is the one that said no");

        StudioActionLogEntry entry = harness.Ring.GetLatest().Should().ContainSingle().Which;
        entry.Target.Should().Be("hr.salaries");
        entry.Capability.Should().Be(nameof(StudioCapability.BrowseDatabase));
    }

    /// <summary>
    /// DB-1-fix re-review, item 4: in a schema the resolved store does not declare, a hidden type's table
    /// or function is asked the capability, the policies and the schema list first, like every other name
    /// there - "not found" where the rest get "capability off" would say which names are hidden types'.
    /// </summary>
    [Theory]
    [InlineData(false, true, nameof(DatabaseRefusal.CapabilityOff))]
    [InlineData(true, false, nameof(DatabaseRefusal.WritePolicy))]
    [InlineData(true, true, nameof(DatabaseRefusal.SchemaNotBrowsable))]
    public async Task A_hidden_name_in_another_stores_schema_is_refused_exactly_as_any_other_name_there(
        bool capability,
        bool policyAllows,
        string expectedRefusal)
    {
        DatabaseRefusal expected = Enum.Parse<DatabaseRefusal>(expectedRefusal);

        await using Harness harness = Harness.Create(
            options =>
            {
                options.Capabilities.BrowseDatabase = capability;
                options.IsDocumentTypeVisible = static type => type != typeof(DbSecret);
                options.BrowsableSchemas.Add("quartz");
            },
            static services => services.AddMartenStore<IElsewhereStore>(options =>
            {
                options.Connection(DummyConnectionString);
                options.DatabaseSchemaName = "elsewhere";
                options.Schema.For<DbSecret>();
            }));

        if (!policyAllows)
        {
            harness.Policies.Allow(static resource => resource.Capability is null);
        }

        IDatabaseObjectService objects = harness.Resolve<IDatabaseObjectService>();

        foreach (DatabaseObjectRef reference in new[]
                 {
                     new DatabaseObjectRef(DatabaseObjectKind.View, "elsewhere", "mt_doc_dbsecret"),
                     new DatabaseObjectRef(DatabaseObjectKind.Function, "elsewhere", "mt_upsert_dbsecret", Arguments: "doc jsonb"),
                     new DatabaseObjectRef(DatabaseObjectKind.View, "elsewhere", "mt_doc_nosuchthing"),
                     new DatabaseObjectRef(DatabaseObjectKind.View, "elsewhere", "some_view"),
                 })
        {
            DatabaseObjectDefinition definition = await objects.GetDefinitionAsync(TenantScope, reference, Token);

            definition.Refusal.Should().Be(expected, reference.Name);
        }
    }

    /// <summary>
    /// DB-1-fix re-review, item 5: another store's policies are asked about <em>this</em> database, by that
    /// store's own identity for it - never with the visitor's database id, which is this store's spelling
    /// and, empty, means "this store's default" and so "that store's default" to the other.
    /// </summary>
    [Fact]
    public async Task Another_stores_policy_is_asked_about_this_database_as_that_store_names_it()
    {
        await using Harness harness = Harness.Create(
            static options => options.Capabilities.BrowseDatabase = true,
            static services => services.AddMartenStore<IElsewhereStore>(options =>
            {
                options.Connection(DummyConnectionString.Replace("Host=marten-studio-database-access.invalid", "Host=MARTEN-STUDIO-DATABASE-ACCESS.invalid", StringComparison.Ordinal));
                options.DatabaseSchemaName = "elsewhere";
            }));

        DatabaseBrowseGrant grant = await harness.Access.RequireBrowseAsync(TenantScope, DatabaseAccess.ListAction, "elsewhere", Token);
        grant.Allowed.Should().BeTrue(grant.Reason);

        IReadOnlyList<global::Marten.Storage.IMartenDatabase> elsewhere = await harness.Resolve<IElsewhereStore>().Storage.AllDatabases();
        string theirs = elsewhere.Single().Id.Identity;

        try
        {
            await harness.Access.GateAsync(TenantScope, grant.Resolved!, Token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The schema list needs a database, which this test has none of; the policies were asked first.
        }

        MartenStoreResource asked = harness.Policies.Calls.Select(static x => x.Resource).Last(static x => x.StoreName == nameof(IElsewhereStore));

        TenantScope.DatabaseId.Should().BeEmpty("the premise: the visitor's own id means this store's default");
        asked.DatabaseIdentifier.Should().Be(theirs, "that store's own identity for the resolved database");
        asked.DatabaseIdentifier.Should().BeEquivalentTo(grant.Resolved!.Target.Identity, "the same database, however its host is spelled");
        asked.TenantId.Should().BeNull();
    }

    [Fact]
    public async Task A_table_a_sequence_and_an_aggregate_have_no_definition_to_ask_for()
    {
        await using Harness harness = Harness.Create(static _ => { });

        IDatabaseObjectService objects = harness.Resolve<IDatabaseObjectService>();

        foreach (DatabaseObjectKind kind in new[] { DatabaseObjectKind.Table, DatabaseObjectKind.Sequence, DatabaseObjectKind.Aggregate })
        {
            DatabaseObjectDefinition definition = await objects.GetDefinitionAsync(
                TenantScope, new DatabaseObjectRef(kind, "public", "anything"), Token);

            definition.Refusal.Should().Be(DatabaseRefusal.NotApplicable, kind.ToString());
        }

        harness.Policies.Calls.Should().BeEmpty("nothing is asked for a request that does not apply");
    }

    /// <summary>A store an application registered that cannot be built.</summary>
    public interface IBrokenStore : IDocumentStore;

    /// <summary>A document type the host hides, and never registers with <c>Schema.For</c>.</summary>
    public class LateSecret
    {
        /// <summary>The id.</summary>
        public Guid Id { get; set; }
    }

    /// <summary>A real studio container over a store that never connects.</summary>
    private sealed class Harness : IAsyncDisposable
    {
        private readonly ServiceProvider provider;
        private readonly IServiceScope scope;

        private Harness(ServiceProvider provider, IServiceScope scope, TestStoreAuthorizationService policies)
        {
            this.provider = provider;
            this.scope = scope;
            Policies = policies;
        }

        public TestStoreAuthorizationService Policies { get; }

        public StudioActionLogService Ring => provider.GetRequiredService<StudioActionLogService>();

        public DatabaseAccess Access => Resolve<DatabaseAccess>();

        public T Resolve<T>() where T : notnull => scope.ServiceProvider.GetRequiredService<T>();

        /// <summary>Another circuit over the same container.</summary>
        public IServiceScope NewScope() => provider.CreateScope();

        public static Harness Create(Action<MartenOptions> configure, Action<IServiceCollection>? extra = null)
        {
            var users = new TestAuthenticationStateProvider();
            users.SignIn("tester");

            var policies = new TestStoreAuthorizationService();

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddMarten(x => x.Connection(DummyConnectionString));
            services.AddDataStudio().AddMarten(options =>
            {
                options.StoreAuthorizationPolicy = StorePolicy;
                options.WriteAuthorizationPolicy = WritePolicy;
                configure(options);
            });

            extra?.Invoke(services);

            services.AddSingleton<IAuthorizationService>(policies);
            services.AddScoped<AuthenticationStateProvider>(_ => users);

            ServiceProvider provider = services.BuildServiceProvider();

            return new Harness(provider, provider.CreateScope(), policies);
        }

        public async ValueTask DisposeAsync()
        {
            scope.Dispose();
            await provider.DisposeAsync();
        }
    }
}

/// <summary>A second store, in a schema of its own, that registers the type the host hides.</summary>
public interface IElsewhereStore : IDocumentStore;
