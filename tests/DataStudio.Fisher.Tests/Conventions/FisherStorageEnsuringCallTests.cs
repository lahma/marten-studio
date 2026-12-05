using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;

using DataStudio.Marten.Tests.Conventions;

using Fisher;

namespace DataStudio.Fisher.Tests.Conventions;

/// <summary>
/// D54: the Fisher module never calls an API of Fisher, JasperFx or Weasel that provisions a file, creates or migrates a table, or registers a tenant - which every "preview" and every read of the store's own
/// diagnostics does first (MAP-P401 §2.1 and §2.2). A read path that reached one would write because somebody opened a page. The module reads its tables with its own statements, on the SQLite module's
/// read-only connection, and that is all it does but for the one gated write that names its call in <see cref="Allowed" />: the Schema page's apply (<c>ApplySchemaChanges</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Two layers, one list.</b> The <em>source</em> layer reads <c>src/DataStudio.Fisher</c> after comments and strings are blanked and matches a member access to a listed name, so it can mistake a studio method
/// of the same name; the <em>compiled</em> layer reads the IL of <c>DataStudio.Fisher.dll</c> and matches a call, a virtual call or a method group whose target is declared in Fisher, JasperFx or Weasel, so it
/// sees a lambda's body and never a studio method that shares a name. A method token it cannot resolve is a failure, not a skip. Both are held to <see cref="Allowed" />, which holds the pure reads (the store's
/// <c>Subject</c>, a uri built from its name, asked of the event store and of the diagnostics writer, and a directory or in-memory tenant source's <c>AllAsync</c>) and the two gated writes of the
/// Schema page (<c>ITenancy.ExistingDatabaseFor</c> and <c>FisherDatabase.ApplyAllConfiguredChangesToDatabaseAsync</c>, both in <c>FisherSchemaApplier</c>, both gated by <c>ApplySchemaChanges</c>); a later
/// write adds its own entry, named with the capability that gates it.
/// </para>
/// <para>
/// <b>What is listed.</b> The names MAP-P401 marks as provisioning or registering - <c>DatabaseFor</c>, <c>ExistingDatabaseFor</c>, <c>RefreshAsync</c>, <c>Tenancy.Default</c> (a dynamic tenancy registers the
/// default tenant), <c>MasterTableTenantSource.AllAsync</c> (creates the registry file and writes its seed rows), <c>OpenConnectionAsync</c>, any session, <c>CreateMigrationAsync</c>,
/// <c>CreateAllMigrationsAsync</c>, <c>AssertDatabaseMatchesConfigurationAsync</c>, <c>PreviewHighWaterAdvanceAsync</c>, <c>AdvanceHighWaterMarkToLatestAsync</c>, <c>AllProjectionProgress</c>,
/// <c>BuildProjectionDaemonAsync</c> - and every member of <c>IDocumentStoreDiagnostics</c>, <c>IDocumentStoreDiagnosticsWriter</c>, <c>IEventStore</c>, <c>IDocumentCleaner</c> and the session interfaces.
/// A tenant source's <c>AllAsync</c> is listed through its interface and every class (<c>ITenantSource</c>, <c>DirectoryTenantSource</c>, the registry's), because the registry's creates its file and table and writes its
/// seed rows; so are the registry base's reads (<c>BuildDatabasesAsync</c>, <c>AllDisabledAsync</c> and <c>TryFindDatabaseAsync</c> create the tenants table first) and writes - every member of
/// <c>MasterTableTenancyBase</c> and <c>MasterTableTenantSource</c> but the pure <c>QualifiedTableName</c>, <c>Options</c> and <c>TryFind</c> - the destructive <c>Advanced</c> calls
/// (<c>ResetAllDataAsync</c>, <c>DeleteAllTenantDataAsync</c>, <c>Clean</c>) and the constructor of <c>DirectoryTenantSource</c>, which creates its directory. It is not proven complete;
/// <c>FisherReadsLeaveTheFileAloneTests</c> is what sees a read that provisions anything else.
/// </para>
/// <para>
/// <b>The allow-list is checked both ways.</b> A call that is not in <see cref="Allowed" /> fails, and an entry no call uses fails too (a stale entry would let the next call through unseen): the compiled
/// scan must find every entry, and the source scan allows a name only in the file that declares the entry's type. An entry names the type that calls and the type that declares the member it calls,
/// so a call of the same name on another type (the registry's own <c>AllAsync</c>, say, where the sealed directory source's is allowed) is a different call.
/// </para>
/// <para>
/// <b>Fisher's own connection.</b> <c>FisherDatabase</c>, <c>AdvancedOperations</c> and JasperFx's <c>IEventDatabase</c> are listed whole, because a read through any of them opens Fisher's own connection
/// (which creates a missing file, and migrates a tenant's file that "migrates on first use"), and a write through one is a write: <c>FetchDeadLetterCountsAsync</c>, <c>FetchHighWaterStatusAsync</c>,
/// <c>FetchTagValuesAsync</c>, <c>FetchEventStoreStatisticsAsync</c>, <c>SetProjectionFloorAsync</c> and the rest are the shortcuts a service would reach for, and none of them is a read of the studio's.
/// The members of <see cref="PureFisherMembers" /> are the exceptions, each read at the floor: they build objects from the options, or answer a name, and open nothing. Every name in that list must exist on
/// one of the three types (a renamed member fails the test instead of silently banning nothing), and the source scan's names for the three types come from the types themselves.
/// </para>
/// </remarks>
public partial class FisherStorageEnsuringCallTests
{
    /// <summary>The members that provision, create, migrate or register, by a name the studio does not share.</summary>
    private static readonly string[] Members =
    [
        "DatabaseFor", "ExistingDatabaseFor", "RefreshAsync", "RefreshTenantsAsync", "OpenConnectionAsync", "EnsureMigratedAsync",
        "CreateMigrationAsync", "CreateAllMigrationsAsync", "AssertDatabaseMatchesConfigurationAsync", "ApplyAllConfiguredChangesToDatabaseAsync",
        "PreviewHighWaterAdvanceAsync", "AdvanceHighWaterMarkToLatestAsync", "TryCorrectProgressInDatabaseAsync", "AllProjectionProgress",
        "BuildProjectionDaemonAsync", "BuildProjectionDaemonsAsync",
        "QuerySession", "LightweightSession", "OpenSession", "OpenReadOnlyEventStore",
        "DocumentTypesAsync", "QueryDocumentsAsync", "LoadDocumentJsonAsync", "SaveDocumentJsonAsync", "DeleteDocumentAsync", "UndeleteDocumentAsync", "PreviewDocumentJsonAsync",
        "GetRecentStreamsAsync", "ReadStreamAsync", "GetStreamMetadataAsync",
        "EnsureDocumentTableAsync", "EnsureEventStorageAsync", "EnsureStorageExistsAsync",
        "ResetAllDataAsync", "DeleteAllTenantDataAsync",
        "AllAsync", "BuildDatabasesAsync", "AllDisabledAsync", "TryFindDatabaseAsync",
        "AddTenantAsync", "DisableTenantAsync", "RemoveTenantAsync", "EnableTenantAsync", "AddDatabaseRecordAsync",
        // Weasel's own members a FisherDatabase inherits (MAP-P402 3.3): each opens a connection, creates a file or a table, writes a script to disk, or changes what a later call will do.
        .. InheritedWeaselMembers,
        // REVIEW-4F F1: arbitrary SQL and migrations on Fisher's own connection, reached through an explicit interface implementation (IStorageDatabase), a Weasel extension on IConnectionSource<T>
        // or the migrator the pure get_Migrator hands out. Banned by name, on any owner.
        "RunSql", "RunSqlAsync", "CreateStorageConnection", "ApplyAllAsync",
    ];

    /// <summary>
    /// The members a <c>FisherDatabase</c> inherits from Weasel (<c>DatabaseBase</c>, <c>IDatabase</c> and its extensions) that provision, connect, write files or change what a later call does, and that
    /// the first listing missed because they are not declared on Fisher's own types (read at Weasel <c>v10.0.0</c>, MAP-P402 3.3). <c>FisherInheritedMembersTests</c> proves a synthetic call of each fires.
    /// </summary>
    internal static string[] InheritedWeaselMembers =>
    [
        "AssertConnectivityAsync", "CreateConnection", "WriteCreationScriptToFileAsync", "WriteScriptsByTypeAsync", "WriteMigrationFileAsync", "EnsureStorageExists",
        "MarkAllFeaturesAsChecked", "ResetSchemaExistenceChecks", "AddInitializer",
    ];

    /// <summary>The interfaces of which every member is listed.</summary>
    private static readonly string[] Types =
    [
        "IDocumentStoreDiagnostics", "IDocumentStoreDiagnosticsWriter", "IEventStore", "IQuerySession", "IDocumentSession", "IDocumentOperations", "ISessionFactory", "IDocumentCleaner",
        // The daemon's own surface: a write that controls it names each call in the allow-list (MAP-P402 3.2).
        "IProjectionDaemon", "IProjectionCoordinator",
        // REVIEW-4F F1: Weasel's extensions that run SQL on a database's own connection, Hi-Lo's sequence (it writes), and the concrete daemon classes a cast reaches.
        "ConnectionSourceExtensions", "ISequence", "JasperFxAsyncDaemon", "FisherProjectionDaemon",
    ];

    /// <summary>
    /// Members of the registry's classes that read nothing and write nothing: the table's name, the options, the options' connection string and schema name (read to
    /// open the studio's own read-only connection to the registry and name its table) and the cached lookup.
    /// </summary>
    private static readonly string[] PureRegistryMembers = ["get_QualifiedTableName", "get_Options", "get_ConnectionString", "get_SchemaName", "TryFind"];

    /// <summary>
    /// Calls the module may make today: the outermost type that makes it (full name), the member it calls, the type that declares that member (its name) and what gates it. Each is used by the compiled module (a stale entry fails), and is
    /// allowed in the source only in the file named after its type.
    /// The one write is the Schema page's apply (P401D), which <c>FisherSchemaService</c> reaches only after the capability, both policies, the typed
    /// confirmation and the preview.
    /// </summary>
    private static (string Type, string Member, string Target, string Needs)[] Allowed =>
    [
        .. OwnAllowed,
        .. FisherAllowedCalls.Documents,
        .. FisherAllowedCalls.Events,
        .. FisherAllowedCalls.Projections,
    ];

    private static readonly (string Type, string Member, string Target, string Needs)[] OwnAllowed =
    [
        // A pure read, listed because the scan bans every IEventStore member: at rc.4 IEventStore.Subject is
        // StoreSubject.For(Options.StoreName) (DocumentStore.EventStore.cs:68), a uri built from the store's name.
        ("DataStudio.Fisher.Services.FisherStoreRegistry", "get_Subject", "IEventStore",
            "nothing: a uri built from the store's name, to match a store to its IEventStore; it opens no connection and registers nothing"),
        ("DataStudio.Fisher.Services.FisherStoreRegistry", "get_Subject", "IDocumentStoreDiagnosticsWriter",
            "nothing: the same uri, asked of the diagnostics writer the store is matched to; it opens no connection and registers nothing"),
        // The tenancy reader lists a dynamic tenancy's tenants with its source's AllAsync only when the source is the sealed DirectoryTenantSource
        // or InMemoryTenantSource, whose AllAsync reads a directory listing or a list and writes nothing (MAP-P401 2.1; P0 A3); a registry
        // (MasterTableTenantSource, whose AllAsync creates its file and table) is read with the studio's own SQL instead, never through AllAsync.
        ("DataStudio.Fisher.Services.FisherTenancyReader", "AllAsync", "ITenantSource",
            "nothing: asked only of the sealed DirectoryTenantSource and InMemoryTenantSource, which list without writing; a registry is read by the studio's own SQL"),
        // The apply (D-5): the one database of a file the visitor resolved, and the one migration Fisher runs on it, under AutoCreate.CreateOrUpdate and never All.
        ("DataStudio.Fisher.Services.Schema.FisherSchemaApplier", "ExistingDatabaseFor", "ITenancy",
            "ApplySchemaChanges: a runtime tenant's database, asked for only after the tenant source's TryFindExisting reported its file; it REGISTERS the tenant in the running process, which the page says before it asks"),
        ("DataStudio.Fisher.Services.Schema.FisherSchemaApplier", "ApplyAllConfiguredChangesToDatabaseAsync", "FisherDatabase",
            "ApplySchemaChanges: creates or migrates the tables of one file under CreateOrUpdate, after the typed confirmation of the file's name and the rendered preview; audited on failure as on success"),
    ];

    /// <summary>
    /// The types of which every member is listed but the pure ones: their reads open Fisher's own connection and their writes write (N1). Derived from <c>FisherDatabase</c> itself - its base
    /// types and every interface it implements, explicit implementations included - and not typed in, so that an interface the next Fisher or Weasel gives it is banned until someone reads it
    /// (REVIEW-4F F1); <see cref="FisherDatabase_gains_no_interface_nobody_has_read" /> then fails, to make that reading happen.
    /// </summary>
    private static readonly string[] OwnConnectionTypes = [.. OwnConnectionClrTypes.Select(static x => x.Name.Split('`')[0]).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// The members of <see cref="OwnConnectionTypes" /> that open nothing and write nothing (read at <c>v2.0.0-rc.4</c>): the feature schemas Fisher builds from the options
    /// (<c>BuildFeatureSchemas</c>, <c>FindFeature</c>, which the module reads the declared tables through), the storage identifier, the registered shards' names, Hi-Lo's defaults and the three
    /// objects of the options' schema (<c>ToDatabaseScript</c>, <c>AllObjects</c>, <c>AllSchemaNames</c>, which Fisher answers from its mappings, with no I/O).
    /// </summary>
    private static readonly string[] PureFisherMembers =
    [
        "BuildFeatureSchemas", "FindFeature", "get_StorageIdentifier", "get_Identifier", "AllAsyncProjectionShardNames", "get_HiloSequenceDefaults",
        "ToDatabaseScript", "AllObjects", "AllSchemaNames",
        // What the inherited Weasel types answer from fields and options with no I/O (read at Weasel v10.0.0): the description, the migrator, the identity and the settings.
        "Describe", "get_AutoCreate", "get_Migrator", "get_Id", "get_TenantIds", "get_ConnectionString", "get_ResourceMigrationFailureMode",
        // Not ReleaseConnectionPoolAsync: it opens nothing, but it clears the host's own pool for the file (Weasel DatabaseBase.cs:421-425), and no read needs it.
    ];

    /// <summary>The base types and interfaces of a <c>FisherDatabase</c>, read at Fisher <c>v2.0.0-rc.4</c>, Weasel <c>v10.0.0</c> and JasperFx <c>v3.20.0</c> (REVIEW-4F F1): each banned whole but for the names in <see cref="PureFisherMembers" />.</summary>
    private static string[] ReviewedOwnConnectionTypes =>
    [
        "FisherDatabase", "SqliteDatabase", "DatabaseBase", "IStorageDatabase", "ISequenceSource", "IConnectionSource", "IDatabase", "IDatabaseWithMigrationLogger", "IEventDatabase",
    ];

    /// <summary>Names too common in studio code for the source scan to list (the compiled scan still bans every one of them on the three types).</summary>
    private static readonly string[] TooCommonForTheSource = ["Dispose", "DisposeAsync", "Equals", "GetHashCode", "ToString", "GetType"];

    /// <summary>
    /// The CLR types behind <see cref="OwnConnectionTypes" />: Fisher's own and the three Weasel types a <c>FisherDatabase</c> inherits from (<c>SqliteDatabase</c>, <c>DatabaseBase&lt;T&gt;</c> and
    /// <c>IDatabase</c>, with its extension class), so that a member the next Weasel release adds is banned until someone reads it.
    /// </summary>
    private static Type[] OwnConnectionClrTypes
    {
        get
        {
            Type database = typeof(global::Fisher.Storage.FisherDatabase);
            List<Type> types = [typeof(AdvancedOperations), typeof(Weasel.Core.Migrations.DatabaseExtensions), typeof(Weasel.Core.ConnectionSourceExtensions)];

            for (Type? type = database; type is not null && type != typeof(object); type = type.BaseType)
            {
                types.Add(Open(type));
            }

            types.AddRange(database.GetInterfaces().Select(Open));

            return [.. types.Where(static x => !IsFrameworkType(x)).Distinct()];
        }
    }

    private static Type Open(Type type) => type.IsGenericType ? type.GetGenericTypeDefinition() : type;

    private static bool IsFrameworkType(Type type) =>
        type.Assembly.GetName().Name is { } name && (name.StartsWith("System", StringComparison.Ordinal) || name is "mscorlib" or "netstandard" || name.StartsWith("Microsoft.", StringComparison.Ordinal));

    /// <summary>The names of the methods of the three types, from the types themselves, that are not pure: listed in the source scan.</summary>
    private static readonly string[] OwnConnectionMembers =
    [
        .. OwnConnectionClrTypes
            .SelectMany(static x => x.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(static x => !x.IsSpecialName)
            .Select(static x => x.Name)
            .Distinct(StringComparer.Ordinal)
            .Where(static x => !PureFisherMembers.Contains(x, StringComparer.Ordinal) && !TooCommonForTheSource.Contains(x, StringComparer.Ordinal)),
    ];

    private static readonly Regex SourceCall = new(
        @"\.\s*(?<member>" + string.Join("|", Members.Concat(OwnConnectionMembers).Distinct(StringComparer.Ordinal)) + @")\s*(?:<[^>;]*>)?\s*\("
            + @"|\b(?<default>Tenancy\s*\.\s*Default)\b"
            + @"|\bnew\s+(?<ctor>DirectoryTenantSource|MasterTableTenantSource)\b"
            + @"|\.\s*(?<clean>Clean)\s*\.",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromSeconds(5));

    /// <summary>The members a stripped source calls that are listed, as the compiled scan names them (<c>get_Default</c>, <c>.ctor</c>, <c>get_Clean</c>).</summary>
    private static IEnumerable<string> SourceMembers(string stripped) =>
        SourceCall.Matches(stripped).Select(static m =>
            m.Groups["default"].Success ? "get_Default"
            : m.Groups["ctor"].Success ? ".ctor"
            : m.Groups["clean"].Success ? "get_Clean"
            : m.Groups["member"].Value);

    private static string TypeStem(string typeFullName) => typeFullName[(typeFullName.LastIndexOf('.') + 1)..];

    [Fact]
    public void No_source_file_of_the_module_calls_an_api_that_provisions()
    {
        string[] files = SourceFiles();
        files.Should().NotBeEmpty();

        // A call is judged by the type its file declares and the member it names: a file that is allowed one call is not allowed another.
        string[] offenders =
        [
            .. files.SelectMany(file => Offences(Path.GetFileNameWithoutExtension(file), File.ReadAllText(file), Allowed)
                .Select(member => Path.GetRelativePath(RepositoryRoot.Combine("src"), file).Replace('\\', '/') + ": " + member))
                .Distinct(),
        ];

        offenders.Should().BeEmpty("a read never provisions: a gated write names its call in Allowed, in the file of the type that makes it");
    }

    [Fact]
    public void No_method_of_the_compiled_module_calls_an_api_that_provisions_and_every_allowed_call_is_made()
    {
        IlScan.Result scan = IlScan.Scan(typeof(FisherOptions).Assembly, Provisions);

        scan.Unresolved.Should().BeEmpty("a call the scan cannot judge is a failure, never a skip");
        scan.Calls.Keys.Where(x => !Allowed.Any(a => a.Type == x.Type && a.Member == x.Member && a.Target == x.Target)).Should().BeEmpty();
        Allowed.Should().OnlyContain(static x => !string.IsNullOrWhiteSpace(x.Needs), "every allowed call says what gates it");
        Stale(Allowed, scan.Calls.Keys).Should().BeEmpty("an entry no compiled call uses is stale, and a stale entry lets the next call through");
    }

    [Fact]
    public void The_source_allows_a_name_only_in_the_file_of_the_type_that_is_allowed_it()
    {
        (string Type, string Member, string Target, string Needs)[] allowed = [("DataStudio.Fisher.Services.FisherTenancyReader", "AllAsync", "ITenantSource", "x")];
        const string code = "await source.AllAsync(token);";

        Offences("FisherTenancyReader", code, allowed).Should().BeEmpty();
        Offences("FisherOtherReader", code, allowed).Should().Equal("AllAsync");
        Offences("FisherTenancyReader", "await source.DatabaseFor(t);", allowed).Should().Equal("DatabaseFor");
    }

    private static IEnumerable<string> Offences(string fileStem, string code, IEnumerable<(string Type, string Member, string Target, string Needs)> allowed) =>
        SourceMembers(Strip(code)).Where(member => !allowed.Any(a => a.Member == member && TypeStem(a.Type) == fileStem));

    [Fact]
    public void An_allowed_entry_nothing_calls_is_stale()
    {
        (string Type, string Member, string Target, string Needs)[] allowed = [("A.B", "DatabaseFor", "ITenancy", "x"), ("A.C", "AllAsync", "ITenantSource", "y")];
        (string Type, string Member, string Target)[] calls = [("A.B", "DatabaseFor", "ITenancy")];

        Stale(allowed, calls).Should().Equal([("A.C", "AllAsync", "ITenantSource")]);
        Stale(allowed, [("A.B", "DatabaseFor", "ITenancy"), ("A.C", "AllAsync", "ITenantSource")]).Should().BeEmpty();

        // The same member on another declaring type is another call: the entry is stale and the call is not allowed.
        Stale(allowed, [("A.B", "DatabaseFor", "MasterTableTenantSource"), ("A.C", "AllAsync", "ITenantSource")]).Should().Equal([("A.B", "DatabaseFor", "ITenancy")]);
    }

    private static List<(string Type, string Member, string Target)> Stale(IEnumerable<(string Type, string Member, string Target, string Needs)> allowed, IEnumerable<(string Type, string Member, string Target)> calls) =>
        [.. allowed.Where(a => !calls.Contains((a.Type, a.Member, a.Target))).Select(static a => (a.Type, a.Member, a.Target))];

    [Fact]
    public void The_compiled_scan_sees_each_way_of_calling_one()
    {
        IlScan.Result scan = IlScan.Scan(typeof(FisherStorageEnsuringCallTests).Assembly, Provisions);
        string[] found = [.. scan.Calls.Where(static x => x.Key.Type == typeof(FisherStorageEnsuringCallTests).FullName).Select(static x => x.Key.Member).Distinct().Order(StringComparer.Ordinal)];

        found.Should().Contain(
            [
                "AllAsync", "AllDisabledAsync", "BuildDatabasesAsync", "CreateMigrationAsync", "DatabaseFor", "DocumentTypesAsync", "GetRecentStreamsAsync", "LightweightSession", "QuerySession",
                "ResetAllDataAsync", "TryCorrectProgressInDatabaseAsync", "get_Clean", "get_Default", ".ctor",
                "FetchDeadLetterCountsAsync", "FetchEventStoreStatisticsAsync", "FetchHighestEventSequenceNumber", "SetProjectionFloorAsync", "FetchTagValuesAsync",
            ],
            "the scan reads a direct call, an interface member, a registry's read, a property, a constructor, a lambda's body and a method group");
        found.Should().NotContain(PureRegistryMembers, "the table's name, the options and the cached lookup are pure");
        found.Should().NotContain(PureFisherMembers, "the feature schemas, the identifier and the options' objects open nothing");
        scan.Calls.Values.SelectMany(static x => x).Should().NotContain(nameof(Probe.Harmless), "a studio method that shares a name is not a Fisher call");
    }

    /// <summary>
    /// MAP-P402 3.3: each Weasel member a <c>FisherDatabase</c> inherits and that opens a connection, writes a file or changes what a later call does is banned, and a synthetic call of each - in
    /// the compiled scan and in the source scan - fires. Without the entry a call of the member would pass both scans unseen.
    /// </summary>
    [Fact]
    public void Every_inherited_weasel_member_that_provisions_is_banned_and_a_synthetic_call_of_each_fires()
    {
        IlScan.Result scan = IlScan.Scan(typeof(FisherStorageEnsuringCallTests).Assembly, Provisions);
        string[] found = [.. scan.Calls.Where(static x => x.Key.Type == typeof(FisherStorageEnsuringCallTests).FullName).Select(static x => x.Key.Member).Distinct().Order(StringComparer.Ordinal)];

        InheritedWeaselMembers.Should().HaveCount(9).And.OnlyHaveUniqueItems();
        found.Should().Contain(InheritedWeaselMembers, "the compiled scan sees a call of each inherited member through FisherDatabase and through IDatabase");

        foreach (string member in InheritedWeaselMembers)
        {
            SourceMembers(Strip("await database." + member + "(token);")).Should().Equal([member], member + " is a listed name in the source scan too");
        }

        // The members that only answer from fields stay allowed: the scan does not ban the description, the identity or the settings.
        found.Should().NotContain(["Describe", "get_Identifier", "get_Id", "get_TenantIds", "get_AutoCreate"]);
    }

    /// <summary>
    /// REVIEW-4F F1: a pinned list of the interfaces and base types a <c>FisherDatabase</c> has, as read at Fisher <c>v2.0.0-rc.4</c> and Weasel <c>v10.0.0</c>. The ban is derived from the type, so a new
    /// one is banned at once; this test fails to make someone read it (its members, and which are pure) and add it here.
    /// </summary>
    [Fact]
    public void FisherDatabase_gains_no_interface_nobody_has_read()
    {
        string[] reviewed = ReviewedOwnConnectionTypes;
        string[] actual = [.. OwnConnectionTypes.Where(static x => x is not ("AdvancedOperations" or "DatabaseExtensions" or "ConnectionSourceExtensions")).Order(StringComparer.Ordinal)];

        actual.Should().Equal(reviewed.Order(StringComparer.Ordinal), "FisherDatabase now has a base type or an interface that is banned whole but was never read; read its members, list the pure ones in PureFisherMembers and add it to ReviewedOwnConnectionTypes");
        OwnConnectionTypes.Should().Contain(["IStorageDatabase", "ISequenceSource", "IConnectionSource", "IDatabase", "IEventDatabase", "SqliteDatabase", "DatabaseBase", "AdvancedOperations"]);
    }

    /// <summary>
    /// REVIEW-4F F1: <c>new SqliteConnection(file.Database.ConnectionString)</c> is a writable connection that no Fisher, JasperFx or Weasel predicate can see. Every read goes through the SQLite
    /// module's runner, which opens the guarded read-only one; the module constructs no connection of its own, in the compiled assembly or in its source.
    /// </summary>
    /// <summary>REVIEW-4F F1: each of the new bans fires on a synthetic call, through the interface, the extension, the migrator, the sequence and the concrete daemon.</summary>
    [Fact]
    public void Each_ban_added_for_the_explicit_interfaces_and_the_connection_source_extensions_fires()
    {
        IlScan.Result scan = IlScan.Scan(typeof(FisherStorageEnsuringCallTests).Assembly, Provisions);
        string[] found = [.. scan.Calls.Where(static x => x.Key.Type == typeof(FisherStorageEnsuringCallTests).FullName).Select(static x => x.Key.Member).Distinct().Order(StringComparer.Ordinal)];

        found.Should().Contain(["RunSql", "RunSqlAsync", "CreateStorageConnection", "ApplyAllAsync", "ReleaseConnectionPoolAsync", "SequenceFor", "NextInt", "StartAllAsync"]);
        scan.Calls.Keys.Where(static x => x.Type == typeof(FisherStorageEnsuringCallTests).FullName).Select(static x => x.Target).Distinct()
            .Should().Contain(["ConnectionSourceExtensions", "IStorageDatabase", "ISequenceSource", "ISequence", "JasperFxAsyncDaemon"]);

        foreach (string member in new[] { "RunSql", "RunSqlAsync", "CreateStorageConnection", "ApplyAllAsync" })
        {
            SourceMembers(Strip("await database." + member + "(sql);")).Should().Equal([member], member + " is a listed name in the source scan too");
        }
    }

    [Fact]
    public void The_module_never_constructs_a_SqliteConnection_of_its_own()
    {
        IlScan.Result scan = IlScan.Scan(typeof(FisherOptions).Assembly, ConstructsAConnection);

        scan.Unresolved.Should().BeEmpty("a call the scan cannot judge is a failure, never a skip");
        scan.Calls.Keys.Should().BeEmpty("the module reads through the SQLite module's guarded runner and constructs no connection");

        string[] offenders = [.. SourceFiles().Where(static x => ConstructsInSource(Strip(File.ReadAllText(x)))).Select(static x => Path.GetFileName(x))];
        offenders.Should().BeEmpty();

        // The scan can see one: a synthetic construction in this assembly, and the source pattern on text.
        IlScan.Scan(typeof(FisherStorageEnsuringCallTests).Assembly, ConstructsAConnection).Calls.Keys.Select(static x => x.Member).Should().Contain(".ctor");
        ConstructsInSource(Strip("var c = new SqliteConnection(file.Database.ConnectionString);")).Should().BeTrue();
        ConstructsInSource(Strip("var c = new Microsoft.Data.Sqlite.SqliteConnection(text);")).Should().BeTrue();
        ConstructsInSource(Strip("var b = new SqliteConnectionStringBuilder(text);")).Should().BeFalse("a builder opens nothing");
        ConstructsInSource(Strip("// new SqliteConnection(text)")).Should().BeFalse();
    }

    private static bool ConstructsAConnection(MethodBase target) => target is ConstructorInfo && target.DeclaringType == typeof(Microsoft.Data.Sqlite.SqliteConnection);

    private static bool ConstructsInSource(string stripped) =>
        Regex.IsMatch(stripped, @"\bnew\s+(?:Microsoft\s*\.\s*Data\s*\.\s*Sqlite\s*\.\s*)?SqliteConnection\s*\(", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    [Fact]
    public void The_daemon_types_are_banned_whole_so_that_a_control_names_its_call_in_the_allow_list()
    {
        Types.Should().Contain(["IProjectionDaemon", "IProjectionCoordinator"]);
        OwnConnectionTypes.Should().Contain(["SqliteDatabase", "DatabaseBase", "IDatabase"], "the inherited Weasel members are banned by their declaring type, minus the pure ones");
    }

    [Fact]
    public void Every_pure_member_of_Fishers_own_connection_types_exists_and_is_not_banned_by_name_in_the_source_scan()
    {
        string[] names =
        [
            .. OwnConnectionClrTypes.SelectMany(static x => x.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                .Select(static x => x.Name)
                .Distinct(StringComparer.Ordinal),
        ];

        PureFisherMembers.Where(x => !names.Contains(x, StringComparer.Ordinal)).Should().BeEmpty("a pure name no type has any more is a stale exception, or a renamed member that is banned by accident");
        OwnConnectionMembers.Should().Contain(["FetchDeadLetterCountsAsync", "FetchEventStoreStatisticsAsync", "FetchTagValuesAsync", "SetProjectionFloorAsync", "RequestParkedActionAsync", "BulkInsertAsync"], "the source scan reads the types, not a list");
        OwnConnectionMembers.Should().NotContain(PureFisherMembers);
    }

    [Theory]
    [InlineData("var x = await database.FetchDeadLetterCountsAsync(token);", true)]
    [InlineData("var x = await store.Advanced.FetchEventStoreStatisticsAsync();", true)]
    [InlineData("var x = await eventDatabase.FetchHighestEventSequenceNumber(token);", true)]
    [InlineData("await database.SetProjectionFloorAsync(\"p\", null, 1, token);", true)]
    [InlineData("var schemas = store.Database.BuildFeatureSchemas();", false)]
    [InlineData("var objects = store.Advanced.AllObjects();", false)]
    [InlineData("var id = database.StorageIdentifier;", false)]
    [InlineData("var x = Tags.FetchTagValuesAsync();", true)]
    public void The_source_scan_names_Fishers_own_connection_members_and_not_their_pure_ones(string code, bool matches)
    {
        SourceMembers(Strip(code)).Any().Should().Be(matches);
    }

    [Theory]
    [InlineData("var x = store.Tenancy.DatabaseFor(\"t\");", true)]
    [InlineData("await store.Advanced.CreateMigrationAsync();", true)]
    [InlineData("var d = tenancy.Default;", false)]
    [InlineData("var d = store.Tenancy.Default;", true)]
    [InlineData("// store.Tenancy.DatabaseFor(\"t\")", false)]
    [InlineData("var s = \"store.QuerySession()\";", false)]
    [InlineData("var s = store.QuerySession();", true)]
    [InlineData("var s = new MasterTableTenantSource(x);", true)]
    [InlineData("var s = await dynamic.Source.AllAsync();", true)]
    [InlineData("var s = await registry.BuildDatabasesAsync();", true)]
    [InlineData("var s = await registry.AllDisabledAsync(token);", true)]
    [InlineData("await store.Advanced.TryCorrectProgressInDatabaseAsync();", true)]
    [InlineData("await database.EnsureStorageExistsAsync(token);", true)]
    [InlineData("await store.Advanced.ResetAllDataAsync();", true)]
    [InlineData("await store.Advanced.Clean.DeleteAllDocumentsAsync();", true)]
    [InlineData("var s = new DirectoryTenantSource(path);", true)]
    [InlineData("var q = registry.QualifiedTableName;", false)]
    public void The_source_scan_sees_a_call_and_not_a_comment_or_a_string(string code, bool matches)
    {
        SourceMembers(Strip(code)).Any().Should().Be(matches);
    }

    // ---- the scans ----

    private static bool Provisions(MethodBase target)
    {
        Type? owner = target.DeclaringType;
        string assembly = owner?.Assembly.GetName().Name ?? string.Empty;

        if (owner is null || !(assembly == "Fisher" || assembly.StartsWith("Fisher.", StringComparison.Ordinal) || assembly.StartsWith("JasperFx", StringComparison.Ordinal) || assembly.StartsWith("Weasel", StringComparison.Ordinal)))
        {
            return false;
        }

        string ownerName = owner.Name.Split('`')[0];

        return Members.Contains(target.Name, StringComparer.Ordinal)
            || Types.Contains(ownerName, StringComparer.Ordinal)
            || (OwnConnectionTypes.Contains(ownerName, StringComparer.Ordinal) && !PureFisherMembers.Contains(target.Name, StringComparer.Ordinal))
            || (target.Name == "get_Default" && ownerName.Contains("Tenancy", StringComparison.Ordinal))
            || (target.Name == "get_Clean" && ownerName == "AdvancedOperations")
            || (target.Name == "AllAsync" && ownerName.Contains("TenantSource", StringComparison.Ordinal))
            || (ownerName.StartsWith("MasterTable", StringComparison.Ordinal) && !PureRegistryMembers.Contains(target.Name, StringComparer.Ordinal))
            || (ownerName == "DirectoryTenantSource" && target is ConstructorInfo);
    }

    private static string[] SourceFiles() =>
    [
        .. Directory.EnumerateFiles(RepositoryRoot.Combine("src", "DataStudio.Fisher"), "*.*", SearchOption.AllDirectories)
            .Where(static x => (x.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
                && !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
    ];

    /// <summary>The code with its comments, string literals and character literals blanked, so a name in a sentence is not a call.</summary>
    private static string Strip(string source)
    {
        System.Text.StringBuilder result = new(source.Length);
        int i = 0;

        while (i < source.Length)
        {
            char c = source[i];

            if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
            {
                while (i < source.Length && source[i] != '\n')
                {
                    i++;
                }
            }
            else if (c == '/' && i + 1 < source.Length && source[i + 1] == '*')
            {
                int end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? source.Length : end + 2;
            }
            else if (c == '"' && i + 2 < source.Length && source[i + 1] == '"' && source[i + 2] == '"')
            {
                int end = source.IndexOf("\"\"\"", i + 3, StringComparison.Ordinal);
                i = end < 0 ? source.Length : end + 3;
                result.Append("\"\"");
            }
            else if (c == '"')
            {
                bool verbatim = i > 0 && source[i - 1] == '@' || (i > 1 && source[i - 1] == '$' && source[i - 2] == '@') || (i > 1 && source[i - 1] == '@' && source[i - 2] == '$');
                i++;

                while (i < source.Length)
                {
                    if (!verbatim && source[i] == '\\')
                    {
                        i += 2;
                    }
                    else if (verbatim && source[i] == '"' && i + 1 < source.Length && source[i + 1] == '"')
                    {
                        i += 2;
                    }
                    else if (source[i] == '"')
                    {
                        i++;
                        break;
                    }
                    else
                    {
                        i++;
                    }
                }

                result.Append("\"\"");
            }
            else if (c == '\'' && i + 2 < source.Length)
            {
                int end = source.IndexOf('\'', i + (source[i + 1] == '\\' ? 3 : 2));
                i = end < 0 ? i + 1 : end + 1;
                result.Append("' '");
            }
            else
            {
                result.Append(c);
                i++;
            }
        }

        return result.ToString();
    }

    /// <summary>Calls into Fisher, JasperFx and Weasel that provision, written the ways a studio could write them; never run.</summary>
    private static class Probe
    {
        public static global::Fisher.Storage.FisherDatabase Direct(IDocumentStore store) => store.Tenancy.DatabaseFor("tenant");

        public static Task<Weasel.Core.SchemaMigration> Interface(IDocumentStore store) => store.Advanced.CreateMigrationAsync();

        public static global::Fisher.Storage.FisherDatabase Property(global::Fisher.Storage.ITenancy tenancy) => tenancy.Default;

        public static IQuerySession Session(IDocumentStore store) => store.QuerySession();

        public static IDocumentSession Writing(DocumentStore store) => store.LightweightSession();

        public static Func<CancellationToken, Task<IReadOnlyList<JasperFx.Documents.DocumentTypeRef>>> MethodGroup(JasperFx.Documents.IDocumentStoreDiagnostics diagnostics) =>
            diagnostics.DocumentTypesAsync;

        public static Func<Task> Lambda(JasperFx.Documents.IDocumentStoreDiagnostics diagnostics) => () => diagnostics.DocumentTypesAsync(default);

        public static Task<IReadOnlyList<JasperFx.Descriptors.StreamSummary>> Explorer(JasperFx.Events.IEventStore store) => store.GetRecentStreamsAsync(default!, default);

        public static ValueTask<IReadOnlyList<global::Fisher.Storage.TenantRegistration>> Source(global::Fisher.Storage.ITenantSource source) => source.AllAsync();

        public static global::Fisher.Storage.DirectoryTenantSource Directory() => new("somewhere");

        public static Task<IReadOnlyList<string>> RegistryRead(global::Fisher.Storage.MasterTableTenantSource registry) => registry.AllDisabledAsync();

        public static Task<IReadOnlyList<global::Fisher.Storage.TenantRegistration>> RegistryBuild(global::Fisher.Storage.MasterTableTenantSource registry) => registry.BuildDatabasesAsync();

        public static Task Correct(IDocumentStore store) => store.Advanced.TryCorrectProgressInDatabaseAsync();

        public static Task Reset(IDocumentStore store) => store.Advanced.ResetAllDataAsync();

        public static object Cleaner(IDocumentStore store) => store.Advanced.Clean;

        public static string PureName(global::Fisher.Storage.MasterTableTenantSource registry) => registry.QualifiedTableName;

        public static Task<IReadOnlyList<JasperFx.Events.Daemon.DeadLetterShardCount>> OwnConnectionDatabase(global::Fisher.Storage.FisherDatabase database) => database.FetchDeadLetterCountsAsync(CancellationToken.None);

        public static Task OwnConnectionDatabaseWrite(global::Fisher.Storage.FisherDatabase database) => database.SetProjectionFloorAsync("p", null, 1);

        public static Task<JasperFx.Events.Tags.TagValuePage> OwnConnectionDatabaseTags(global::Fisher.Storage.FisherDatabase database) => database.FetchTagValuesAsync(new JasperFx.Events.Tags.TagValueQuery("t"));

        public static Task<global::Fisher.Events.EventStoreStatistics> OwnConnectionAdvanced(IDocumentStore store) => store.Advanced.FetchEventStoreStatisticsAsync();

        public static Task<long> OwnConnectionInterface(JasperFx.Events.IEventDatabase database) => database.FetchHighestEventSequenceNumber(CancellationToken.None);

        public static object[] PureMembers(IDocumentStore store) => [store.Database.BuildFeatureSchemas(), store.Database.StorageIdentifier, store.Advanced.AllObjects(), store.Advanced.AllSchemaNames()];

        public static Task InheritedAssertConnectivity(global::Fisher.Storage.FisherDatabase database) => database.AssertConnectivityAsync();

        public static Microsoft.Data.Sqlite.SqliteConnection InheritedCreateConnection(global::Fisher.Storage.FisherDatabase database) => database.CreateConnection();

        public static Task InheritedWriteCreationScript(global::Fisher.Storage.FisherDatabase database) => database.WriteCreationScriptToFileAsync("script.sql");

        public static Task InheritedWriteScriptsByType(global::Fisher.Storage.FisherDatabase database) => database.WriteScriptsByTypeAsync("scripts");

        public static Task InheritedWriteMigrationFile(global::Fisher.Storage.FisherDatabase database) => database.WriteMigrationFileAsync("migration.sql");

#pragma warning disable CS0618 // the synchronous form is obsolete in Weasel, and exactly why a call of it must fire
        public static void InheritedEnsureStorageExists(global::Fisher.Storage.FisherDatabase database) => database.EnsureStorageExists(typeof(object));
#pragma warning restore CS0618

        public static void InheritedMarkAllFeaturesAsChecked(global::Fisher.Storage.FisherDatabase database) => database.MarkAllFeaturesAsChecked();

        public static void InheritedResetSchemaExistenceChecks(global::Fisher.Storage.FisherDatabase database) => database.ResetSchemaExistenceChecks();

        public static void InheritedAddInitializer(global::Fisher.Storage.FisherDatabase database) => database.AddInitializer(null!);

        public static object[] InheritedPureMembers(global::Fisher.Storage.FisherDatabase database) => [database.Describe(), database.Identifier, database.Id, database.TenantIds, database.AutoCreate];

        // REVIEW-4F F1: each new ban fires.
        public static Task BannedRunSqlAsync(global::Fisher.Storage.FisherDatabase database) => Weasel.Core.ConnectionSourceExtensions.RunSqlAsync(database, "delete from fi_event_progression");

#pragma warning disable CS0618 // the synchronous form is obsolete in Weasel, and exactly why a call of it must fire
        public static void BannedRunSql(global::Fisher.Storage.FisherDatabase database) => Weasel.Core.ConnectionSourceExtensions.RunSql(database, "delete from fi_event_progression");
#pragma warning restore CS0618

        public static Task BannedStorageRunSql(Weasel.Storage.IStorageDatabase database) => database.RunSqlAsync("delete from fi_event_progression");

        public static System.Data.Common.DbConnection BannedStorageConnection(Weasel.Storage.IStorageDatabase database) => database.CreateStorageConnection();

        public static Task BannedReleasePool(global::Fisher.Storage.FisherDatabase database) => database.ReleaseConnectionPoolAsync().AsTask();

        public static Task BannedApplyAll(global::Fisher.Storage.FisherDatabase database, System.Data.Common.DbConnection connection, Weasel.Core.SchemaMigration migration) =>
            database.Migrator.ApplyAllAsync(connection, migration, JasperFx.AutoCreate.All);

        public static object BannedSequence(Weasel.Core.Sequences.ISequenceSource source) => source.SequenceFor(typeof(object));

        public static int BannedSequenceNext(Weasel.Core.Sequences.ISequence sequence) => sequence.NextInt();

        public static Task BannedDaemonBase(global::Fisher.Events.Daemon.FisherProjectionDaemon daemon) => daemon.StartAllAsync();

        public static Microsoft.Data.Sqlite.SqliteConnection ConstructsOne(string connectionString) => new(connectionString);

        public static int Harmless(Namesake namesake) => namesake.DatabaseFor("x");
    }

    private sealed class Namesake
    {
        private readonly int offset = 1;

        public int DatabaseFor(string name) => name.Length + offset;
    }

    /// <summary>Reads method bodies for calls whose target a predicate counts.</summary>
    private static class IlScan
    {
        private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private static readonly Dictionary<short, OpCode> ByValue = typeof(OpCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(static field => (OpCode) field.GetValue(null)!)
            .GroupBy(static code => code.Value)
            .ToDictionary(static group => group.Key, static group => group.First());

        public static Result Scan(Assembly assembly, Func<MethodBase, bool> counts)
        {
            Dictionary<(string Type, string Member, string Target), List<string>> calls = [];
            List<string> unresolved = [];

            foreach (Type type in assembly.GetTypes())
            {
                foreach (MethodBase method in type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
                {
                    if (method.GetMethodBody()?.GetILAsByteArray() is not { } il)
                    {
                        continue;
                    }

                    foreach (MethodBase target in Targets(method, il, unresolved).Where(counts))
                    {
                        (string Type, string Member, string Target) key = (Outermost(type).FullName!, target.Name, target.DeclaringType!.Name.Split('`')[0]);

                        if (!calls.TryGetValue(key, out List<string>? sources))
                        {
                            calls[key] = sources = [];
                        }

                        sources.Add(method.Name);
                    }
                }
            }

            return new Result(calls, unresolved);
        }

        private static IEnumerable<MethodBase> Targets(MethodBase method, byte[] il, List<string> unresolved)
        {
            int position = 0;

            while (position < il.Length)
            {
                short value = il[position] == 0xFE && position + 1 < il.Length ? unchecked((short) (0xFE00 | il[++position])) : il[position];
                position++;

                OpCode code = ByValue[value];

                if (code == OpCodes.Call || code == OpCodes.Callvirt || code == OpCodes.Ldftn || code == OpCodes.Ldvirtftn || code == OpCodes.Newobj)
                {
                    int token = BitConverter.ToInt32(il, position);

                    if (Resolve(method, token) is { } target)
                    {
                        yield return target;
                    }
                    else
                    {
                        unresolved.Add($"{method.DeclaringType?.FullName}.{method.Name}: {code.Name} 0x{token:x8}");
                    }
                }

                position += code.OperandType switch
                {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                    OperandType.InlineVar => 2,
                    OperandType.InlineI8 or OperandType.InlineR => 8,
                    OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
                    _ => 4,
                };
            }
        }

        private static MethodBase? Resolve(MethodBase method, int token)
        {
            try
            {
                return method.Module.ResolveMethod(
                    token,
                    method.DeclaringType is { IsGenericType: true } owner ? owner.GetGenericArguments() : null,
                    method.IsGenericMethod ? method.GetGenericArguments() : null);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static Type Outermost(Type type)
        {
            while (type.DeclaringType is { } outer)
            {
                type = outer;
            }

            return type;
        }

        public sealed record Result(Dictionary<(string Type, string Member, string Target), List<string>> Calls, List<string> Unresolved);
    }
}
