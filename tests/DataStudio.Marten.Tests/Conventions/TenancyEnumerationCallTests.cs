using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// F8-D3: every call in <c>src/</c> that asks a Marten tenancy for its databases, or for one database or
/// tenant by name, is one of today's sites.
/// </summary>
/// <remarks>
/// <para>
/// None of these is read-only on a dynamic tenancy, at any Marten through 9.54.1 (AGENTS.md D27).
/// <c>AllDatabases()</c>, <c>DescribeDatabasesAsync()</c> and 9.50.1's <c>TryDescribeDatabasesAsync()</c> all
/// run <c>Tenancy.BuildDatabases()</c>: a read of a master-table or sharded tenancy's lookup table every
/// time, and the first time per store instance that table's apply under the store's
/// <c>AutoCreateSchemaObjects</c> and its seed rows' upsert - or, on a single-server tenancy, a
/// <c>CREATE DATABASE</c> for every configured database that does not exist yet. The admin reads
/// <c>AllDisabledAsync()</c> (both tenancies, and JasperFx's <c>AllDisabledTenantsAsync</c> over them) and the
/// sharded pool's <c>ListDatabasesAsync(token)</c> apply the same table before they read it.
/// <c>FindDatabase(id)</c> rebuilds on a miss. <c>FindOrCreateDatabase</c>, <c>GetTenant</c> and
/// <c>GetTenantAsync</c> provision a tenant a sharded or single-server tenancy does not have.
/// <c>TryFindDatabase</c> and 9.50's <c>FindDatabaseForTenantAsync</c> never provision, but on a master-table
/// or sharded miss they build a data source nothing caches. A projection coordinator's <c>AllDaemonsAsync()</c>
/// is <c>Store.Storage.AllDatabases()</c> inside Marten's own coordinator (read at <c>V9.39.0</c> and
/// <c>V9.50.2</c>), so it is a site too, though the enumeration it makes is Marten's.
/// </para>
/// <para>
/// So a new call is a decision, not a convenience: it goes on <see cref="AllowedSites" /> with what it needs,
/// or it does not go in. The list is by file, member and <em>count</em>, so a second call in a file that
/// already has one fails as surely as a call in a new file, and a call that goes away fails until its entry
/// is pruned - the list is a statement about the code that exists, never a standing exemption.
/// </para>
/// <para>
/// <b>It counts call sites, not reach.</b> A helper that makes one of these calls is one site however many
/// paths reach it, and how often a page polls through a site is not measured here: that is what the doc comment
/// at each site, the "needs" on its entry and the live <c>Tenancy/</c> suite are for.
/// </para>
/// <para>
/// A call is a member access followed by an argument list - <c>.AllDatabases(</c> - read after
/// <see cref="SourceScanner" /> has blanked comments and strings, because every one of these is explained at
/// length in the doc comments of the files that make it. The dot is what keeps a studio method that happens
/// to share a name out of it (<c>ConfigurationService</c> has a private <c>DescribeDatabasesAsync</c> of its
/// own, called without a receiver); every call into Marten has a receiver. <c>ListDatabasesAsync</c> is matched
/// only with a single argument, the pool's shape, because the studio's own scope catalog has a
/// <c>ListDatabasesAsync(storeKey, token)</c> that its state calls with a receiver.
/// <see cref="The_scanner_finds_a_real_call_and_ignores_one_in_a_comment_a_string_or_a_studio_helper" /> is the
/// anti-vacuity half, <see cref="What_the_scanner_cannot_see_is_written_down" /> records the shapes it misses,
/// and <see cref="NoSchemaBuildingCallTests.Every_scanned_file_is_one_the_scanner_can_follow_to_the_end" />
/// already fails on a file the stripping pass cannot follow to its end, which would hide a call here too.
/// </para>
/// </remarks>
public class TenancyEnumerationCallTests
{
    /// <summary>
    /// A call to one of the members, as a member access. <c>TryDescribeDatabasesAsync</c> and
    /// <c>DescribeDatabasesAsync</c> are told apart by the dot, which a <c>Try</c> prefix would sit between.
    /// <c>DatabasesAsync</c> is the shared source seam's (<c>IStudioSource.DatabasesAsync</c>): on a Marten source it
    /// <em>is</em> <c>Storage.AllDatabases()</c>, so a caller of the seam is a caller of the enumeration, and is counted
    /// where it calls rather than once inside the implementation.
    /// <c>ListDatabasesAsync</c> is the second alternative: a call whose argument list holds no top-level comma -
    /// the pool's <c>ListDatabasesAsync(token)</c> - and never the studio catalog's two-argument one.
    /// </summary>
    private static readonly Regex TenancyCall = new(
        @"\.\s*(?:(?<member>AllDatabases|BuildDatabases|TryDescribeDatabasesAsync|DescribeDatabasesAsync"
        + @"|FindOrCreateDatabase|GetTenantAsync|GetTenant|TryFindDatabase|FindDatabaseForTenantAsync|FindDatabase"
        + @"|AllDisabledTenantsAsync|AllDisabledAsync|AllDaemonsAsync|DatabasesAsync|TryListDatabasesAsync)\s*\("
        + @"|(?<member>ListDatabasesAsync)\s*\((?=[^,()]*(?:\([^()]*\)[^,()]*)*\)))",
        RegexOptions.Compiled,
        TimeSpan.FromSeconds(5));

    /// <summary>
    /// Today's sites: the file, the member, how many calls, and what each one needs from the answer.
    /// </summary>
    /// <remarks>
    /// "Names" is what a list or a policy question is keyed by - <c>Id.Identity</c>, <c>Id.Name</c>,
    /// <c>Id.Server</c>; "the instances" is a site that hands a <c>IMartenDatabase</c> on to something that
    /// reads it; "tenant ids" is a site that reads <c>TenantIds</c> or a descriptor's.
    /// </remarks>
    private static readonly AllowedSite[] AllowedSites =
    [
        // PS-1a: the resolver's and the scope catalog's three enumerations are one call now, the Marten source's
        // DatabasesAsync, which the shared resolver and catalog ask exactly where they used to ask the store.
        new("src/DataStudio.Marten/Services/MartenSourceProvider.cs", "AllDatabases", 1,
            "the implementation of IStudioSource.DatabasesAsync for a Marten store, and nothing else: every caller of "
            + "the seam is counted at its own call below"),
        new("src/DataStudio.Database/Services/Sources/StudioSourceResolver.cs", "DatabasesAsync", 1,
            "the instance: every resolution matches the URL's database by identity against what the source lists, "
            + "never FindOrCreateDatabase, which would create the database a URL named"),
        new("src/DataStudio.Database/Services/StudioScopeCatalog.cs", "DatabasesAsync", 2,
            "names, for the database picker; and the instance tenant discovery reads, for the header. A Find under a store policy with no "
            + "tenant selected also calls catalog.DescribeAsync (once per Find, for the tenants the header lists), which reads the second"),
        // 1.2-SCOPE-3-FU: Find's "Search in" another store.
        new("src/DataStudio.Database/Components/Layout/FindBox.razor", "TryListDatabasesAsync", 1,
            "names, to search the first database the catalog lists for this visitor in another store: asked only when the visitor "
            + "presses that store's button, once, and it is the listing the header's picker makes when that store is selected - "
            + "never on a render, a poll or a keystroke. The store may be the active one (the button is offered for every other store "
            + "from a search made in another, so 'Search in' can name the store the box started in)"),
        // Issue #20: Sessions > Holders names a database of the server only where a registered source holds it and the policy
        // admits it.
        new("src/DataStudio.Postgres/Services/Database/SessionHolderNames.cs", "DatabasesAsync", 1,
            "names, matched to the Postgres names of the databases the server has sessions in, to decide which one the source "
            + "policy lets a visitor be told: asked only of a source whose cardinality is Single or StaticMultiple - a "
            + "DynamicMultiple source is never enumerated - and only when a database other than the page's own has sessions"),
        // Issue #43: the opt-in connection history finds the servers to sample, in the background, every ten minutes.
        new("src/DataStudio.Postgres.Diagnostics/Services/ConnectionHistory/ConnectionHistorySampler.cs", "DatabasesAsync", 1,
            "the data sources, grouped by the server their connection string names, to sample each server once: asked only of a "
            + "source whose cardinality is Single or StaticMultiple - a DynamicMultiple source is never enumerated, so the "
            + "background loop never builds a tenancy's databases - and read again only every ConnectionHistorySampler.ServersFor"),
        // P401B: the Fisher module's listing of a store's files. A Fisher store's fixed tenancies (one file, or the files named at configuration) hold their databases from construction, so
        // this is a list and neither registers a tenant nor creates a file. A dynamic tenancy is listed from its source, or its registry file, and asked only for what it has already
        // resolved (task gc8z: a tenant moved since is still written to its old file): DynamicTenancy.AllDatabases() is its cache: _databases.Values.ToList() at Fisher 2.0.0-rc.4 and rc.5, a read of its published snapshot (Volatile.Read of _allDatabases) at rc.6.
        new("src/DataStudio.Fisher/Services/FisherTenancyReader.cs", "AllDatabases", 2,
            "names, the files of a Fisher store whose tenancy is fixed (DefaultTenancy, SeparateDatabaseTenancy): a list held since the store was built, which registers nothing; "
            + "and the databases a DynamicTenancy has already resolved, read from its cache with no I/O and registering nothing, to find a tenant moved since"),
        new("src/DataStudio.Marten/Services/StoreInfoService.cs", "AllDatabases", 1,
            "names, for the Stores page's cards and the Overview's one store card: one enumeration per store per load (F8-D3 C3; "
            + "1.2-SCOPE-1: the Overview passes the selected store's key, so a load costs one enumeration, not one per store)"),
        new("src/DataStudio.Marten/Services/TenantDiscovery.cs", "DescribeDatabasesAsync", 1,
            "tenant ids, for every tenancy but master-table and sharded, which are read from the instance (F8-D3 C4)"),
        // PS-1b: moved with the code, from DatabaseAccess.cs to the Marten module's IDatabaseDeclarationsSource.
        new("src/DataStudio.Marten/Services/MartenDatabaseDeclarationsSource.cs", "AllDatabases", 1,
            "names: another store's spelling of this database's identity, walked only when a policy will be asked "
            + "and only on a Single or StaticMultiple store (F8-D3 C1)"),
        new("src/DataStudio.Marten/Services/Configuration/ConfigurationService.cs", "DescribeDatabasesAsync", 1,
            "the descriptors, which are what the Configuration screen's database list prints"),
        new("src/DataStudio.Marten/Services/Configuration/ConfigurationService.cs", "AllDatabases", 1,
            "names, so that each descriptor can be put to the store policy as a URL would name its database"),
        new("src/DataStudio.Marten/Services/DatabaseReach.cs", "AllDatabases", 2,
            "tenant ids: exclusivity reads them reconciled, and a tenant is proven present before it is asked for"),
        new("src/DataStudio.Marten/Services/DatabaseReach.cs", "DescribeDatabasesAsync", 1,
            "tenant ids a single-server tenancy carries only on its descriptors"),
        new("src/DataStudio.Marten/Services/DatabaseReach.cs", "GetTenantAsync", 1,
            "the tenant's database, asked only of a tenancy that never provisions, or for a tenant proven present"),
        new("src/DataStudio.Marten/Services/DatabaseReachAuthorization.cs", "AllDatabases", 1,
            "names: every database an operation asked for without a tenant reaches, each put to the policy"),
        // H8-fix F5: the daemon card's list and C02's pool budget - both read inside every health sweep, the opt-in
        // export's included - and the export itself all go through one helper, which never builds anything.
        new("src/DataStudio.Marten/Services/HeldDatabases.cs", "AllDatabases", 2,
            "the instances a tenancy holds, from configuration or memory: Storage.AllDatabases() only on a Single "
            + "or StaticMultiple store, and on a single-server tenancy Weasel's own SingleServerDatabaseCollection."
            + "AllDatabases(), the databases already built - never Tenancy.BuildDatabases() on a dynamic tenancy"),
        new("src/DataStudio.Marten/Services/HeldDatabases.cs", "TryFindDatabase", 1,
            "the instances a master-table or sharded tenancy holds: each id comes from ITenantedSource.AllActive(), "
            + "the tenancy's own cache, and an id TenantIdStyle would correct is skipped - so every lookup is a "
            + "cache hit, never the master-table read and uncached data source a miss builds"),
        // H8-fix2: the one way to find a hosted daemon that never provisions. DaemonForDatabase(id) would be worse:
        // on Marten's coordinator it is FindOrCreateDatabase.
        new("src/DataStudio.Marten/Services/Projections/DaemonAccessor.cs", "AllDaemonsAsync", 1,
            "the instances' daemons, matched by tracker to the swept database - asked only once a projection coordinator "
            + "is registered in this process, and once per sweep (memoised). On Marten's coordinator it enumerates the "
            + "store, as the coordinator's own leadership loop does every cycle, so a probe can be the first enumerator "
            + "only in the window before that loop's first cycle - or always, under MartenDaemonModeIsSolo(), a "
            + "testing coordinator with no loop"),
    ];

    [Fact]
    public void Every_tenancy_enumeration_in_src_is_one_of_todays_sites()
    {
        Dictionary<(string File, string Member), int> found = FoundCalls();

        found.Should().NotBeEmpty("scanning nothing would pass for the wrong reason");

        string[] offenders =
        [
            .. found
                .Where(x => x.Value > AllowedCount(x.Key))
                .Select(x => $"{x.Key.File}: {x.Key.Member} x{x.Value} (allowed {AllowedCount(x.Key)})")
                .Order(StringComparer.Ordinal),
        ];

        offenders.Should().BeEmpty(
            "AGENTS.md D27: on a master-table or sharded tenancy each of these is a read of the lookup table, and the "
            + "first one in the process applies it; on a sharded or single-server tenancy a lookup by name can "
            + "provision. Reuse an enumeration the request already made, or add the site to AllowedSites with what it "
            + "needs. Offenders: " + string.Join(", ", offenders));
    }

    /// <summary>
    /// The allow-list is a statement about code that exists, not a permanent exemption.
    /// </summary>
    [Fact]
    public void Every_allowed_site_is_still_there_so_the_list_cannot_go_stale()
    {
        Dictionary<(string File, string Member), int> found = FoundCalls();

        string[] stale =
        [
            .. AllowedSites
                .Where(x => found.GetValueOrDefault((x.File, x.Member)) != x.Count)
                .Select(x => $"{x.File}: {x.Member} allowed x{x.Count}, found x{found.GetValueOrDefault((x.File, x.Member))}")
                .Order(StringComparer.Ordinal),
        ];

        stale.Should().BeEmpty("an entry that excuses calls which are no longer there would excuse whatever is written there next - prune it: "
            + string.Join(", ", stale));

        AllowedSites.Should().OnlyContain(static x => !string.IsNullOrWhiteSpace(x.Needs), "every site says what it needs");
        AllowedSites.Select(static x => (x.File, x.Member)).Should().OnlyHaveUniqueItems();
    }

    /// <summary>The anti-vacuity check: the scanner has to be able to fail, and to tell a call from prose.</summary>
    [Theory]
    [InlineData("var all = await store.Storage.AllDatabases();", "AllDatabases")]
    [InlineData("await store.Options.Tenancy\n    .DescribeDatabasesAsync(token);", "DescribeDatabasesAsync")]
    [InlineData("var usage = await ((IEventStore) store).TryDescribeDatabasesAsync(token);", "TryDescribeDatabasesAsync")]
    [InlineData("var list = await tenancy.BuildDatabases();", "BuildDatabases")]
    [InlineData("var db = await store.Storage.FindOrCreateDatabase(id);", "FindOrCreateDatabase")]
    [InlineData("Tenant t = await tenancy.GetTenantAsync(tenantId);", "GetTenantAsync")]
    [InlineData("Tenant t = tenancy.GetTenant (tenantId);", "GetTenant")]
    [InlineData("var db = await tenancy.TryFindDatabase(id);", "TryFindDatabase")]
    [InlineData("var db = await tenancy.FindDatabase(databaseId);", "FindDatabase")]
    [InlineData("var db = await events.FindDatabaseForTenantAsync(id, token);", "FindDatabaseForTenantAsync")]
    [InlineData("var all = store?.Storage.AllDatabases();", "AllDatabases")]
    [InlineData("var off = await masterTable.AllDisabledAsync();", "AllDisabledAsync")]
    [InlineData("var off = await services.AllDisabledTenantsAsync();", "AllDisabledTenantsAsync")]
    [InlineData("var pool = await sharded.ListDatabasesAsync(token);", "ListDatabasesAsync")]
    [InlineData("var pool = await sharded.ListDatabasesAsync(CancellationToken.None);", "ListDatabasesAsync")]
    [InlineData("var pool = await sharded\n    .ListDatabasesAsync(cts.Token);", "ListDatabasesAsync")]
    [InlineData("var pool = await sharded.ListDatabasesAsync(Token());", "ListDatabasesAsync")]
    [InlineData("var pool = await ((ITenantDatabasePool) tenancy).ListDatabasesAsync(default);", "ListDatabasesAsync")]
    [InlineData("AvailableDatabases = await catalog.ListDatabasesAsync(store.Key, cancellationToken).ConfigureAwait(false);", null)]
    [InlineData("AvailableDatabases = await catalog.ListDatabasesAsync(\n    store.Key,\n    cancellationToken);", null)]
    [InlineData("IReadOnlyList<DatabaseOverview>? databases = await ListDatabasesAsync(storeKey, store, cancellationToken);", null)]
    [InlineData("IReadOnlyList<DatabaseListing> databases = await ListDatabasesAsync(registration.Key, store, cancellationToken);", null)]
    [InlineData("var daemons = await coordinator.AllDaemonsAsync();", "AllDaemonsAsync")]
    [InlineData("IReadOnlyList<IStudioDatabase> databases = await source.DatabasesAsync(token);", "DatabasesAsync")]
    [InlineData("foreach (IStudioDatabase database in await source\n    .DatabasesAsync(cancellationToken).ConfigureAwait(false))", "DatabasesAsync")]
    [InlineData("public async ValueTask<IReadOnlyList<IStudioDatabase>> DatabasesAsync(CancellationToken cancellationToken)", null)]
    [InlineData("StoreDatabases listed = await StoreDatabases.ListAsync(store);", null)]
    [InlineData("/// <c>Storage.AllDatabases()</c> is a query on a master-table tenancy.", null)]
    [InlineData("// tenancy.GetTenantAsync(id) provisions a sharded tenant", null)]
    [InlineData("/* store.Storage.FindOrCreateDatabase(id) */", null)]
    [InlineData("var why = \"never call Storage.AllDatabases() here\";", null)]
    [InlineData("@* the picker never calls Tenancy.BuildDatabases() *@", null)]
    [InlineData("await DescribeDatabasesAsync(resolved, cancellationToken);", null)]
    [InlineData("private async Task<int> DescribeDatabasesAsync(ResolvedScope resolved)", null)]
    [InlineData("IMartenDatabase? found = await FindDatabaseAsync(store, id);", null)]
    [InlineData("var ids = await tenancy.GetTenantIdsAsync(token);", null)]
    [InlineData("var count = databases.AllDatabasesCount();", null)]
    public void The_scanner_finds_a_real_call_and_ignores_one_in_a_comment_a_string_or_a_studio_helper(
        string source, string? member)
    {
        Match match = TenancyCall.Match(SourceScanner.StripCommentsAndStrings(source));

        if (member is null)
        {
            match.Success.Should().BeFalse("'{0}' is not a call into a tenancy", source);
        }
        else
        {
            match.Success.Should().BeTrue("'{0}' calls {1}", source, member);
            match.Groups["member"].Value.Should().Be(member);
        }
    }

    /// <summary>
    /// The shapes the scanner does <em>not</em> see, written down as facts so that they are a decision rather than
    /// a surprise - and so that a scanner taught to see one of them fails here, and this list is updated.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>
    /// A <b>method group</b> - <c>store.Storage.AllDatabases</c> handed on as a delegate - is not a call, and the
    /// delegate's later invocation (<c>all()</c>) names nothing the scanner knows. Nothing in <c>src/</c> does this,
    /// and review is what keeps it so.
    /// </description></item>
    /// <item><description>
    /// A call inside an <b>interpolation hole</b> - <c>$"{await store.Storage.AllDatabases()}"</c> - is blanked
    /// with the rest of the string literal by <see cref="SourceScanner" />, which does not parse holes.
    /// </description></item>
    /// <item><description>
    /// A pool <b><c>ListDatabasesAsync</c> whose one argument nests calls two deep</b> - <c>F(G(x))</c> - is
    /// beyond the one level of parentheses the single-argument pattern follows.
    /// </description></item>
    /// <item><description>
    /// A call made through <b>reflection or <c>dynamic</c></b> names the member as a string or not at all.
    /// </description></item>
    /// </list>
    /// </remarks>
    [Theory]
    [InlineData("Func<ValueTask<IReadOnlyList<IMartenDatabase>>> all = store.Storage.AllDatabases;", "a method group")]
    [InlineData("var databases = await all();", "the method group's invocation")]
    [InlineData("var text = $\"{(await store.Storage.AllDatabases()).Count} databases\";", "an interpolation hole")]
    [InlineData("var pool = await sharded.ListDatabasesAsync(Tokens(Source(cts)));", "two nested levels in the pool's argument")]
    [InlineData("var all = typeof(IMartenStorage).GetMethod(\"AllDatabases\")!.Invoke(store.Storage, null);", "reflection")]
    public void What_the_scanner_cannot_see_is_written_down(string source, string shape)
    {
        TenancyCall.IsMatch(SourceScanner.StripCommentsAndStrings(source)).Should().BeFalse(
            "{0} is a known limit of a call-site scan; if the scanner now sees it, move the row to the theory above "
            + "and the bullet out of this remark",
            shape);
    }

    private static int AllowedCount((string File, string Member) site) =>
        AllowedSites.FirstOrDefault(x =>
            string.Equals(x.File, site.File, StringComparison.Ordinal)
            && string.Equals(x.Member, site.Member, StringComparison.Ordinal))?.Count ?? 0;

    /// <summary>Every call the shipped source makes, counted by file and member.</summary>
    private static Dictionary<(string File, string Member), int> FoundCalls()
    {
        string[] files = SourceScanner.ShippedSourceFiles();
        files.Should().NotBeEmpty("scanning nothing would pass for the wrong reason");

        Dictionary<(string File, string Member), int> found = new();

        foreach (string path in files)
        {
            string relative = SourceScanner.Relative(path);
            string code = SourceScanner.StripCommentsAndStrings(File.ReadAllText(path));

            foreach (Match match in TenancyCall.Matches(code))
            {
                (string File, string Member) key = (relative, match.Groups["member"].Value);
                found[key] = found.GetValueOrDefault(key) + 1;
            }
        }

        return found;
    }

    /// <summary>One allowed site.</summary>
    /// <param name="File">The file, relative to the repository root, with forward slashes.</param>
    /// <param name="Member">The member called.</param>
    /// <param name="Count">How many calls of it the file makes.</param>
    /// <param name="Needs">What the site needs from the answer.</param>
    private sealed record AllowedSite(string File, string Member, int Count, string Needs);
}
