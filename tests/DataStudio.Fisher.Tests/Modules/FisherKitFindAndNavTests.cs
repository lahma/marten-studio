using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Find;
using DataStudio.Database.Services.Sources;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Services;
using DataStudio.StoreKit.Services.Find;
using DataStudio.StoreKit.Services.Projections;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// The kit's Find contributors and sidebar badges, over Fisher's own services and real files (P402-7): a hit is a hit of the store the visitor is looking at, a count is a count of that file, and a
/// file with no event store gets no event read of any kind - and none is made for it.
/// </summary>
public sealed class FisherKitFindAndNavTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<FisherComponentContext> ContextAsync(FisherStoreFile file) =>
        await FisherKitPagesContext.Create(options => FisherStoreFile.Configure(options, file.FilePath, tenanted: false)).ReadyAsync();

    private static T Contributor<T>(FisherComponentContext context)
        where T : class =>
        context.Services.GetServices<IFindContributor>().OfType<T>().Single();

    // ---- Find ----

    [Fact]
    public async Task Find_by_a_document_id_a_stream_id_and_an_event_sequence_opens_each_in_the_kits_pages_at_fisher()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);
        StudioScope scope = context.State.ActiveScope!;

        FindContribution document = await Contributor<DocumentFindContributor>(context).FindAsync(scope, FindQuery.Parse(file.CustomerId.ToString()), Token);

        FindHit customer = document.Hits.Should().ContainSingle().Subject;
        customer.Title.Should().Contain("customer");
        customer.Url.Should().Contain("fisher/documents/customer/doc").And.Contain("id=" + file.CustomerId);

        FindContribution stream = await Contributor<StreamFindContributor>(context).FindAsync(scope, FindQuery.Parse(file.StreamId.ToString()), Token);

        stream.Hits.Should().ContainSingle().Which.Url.Should().Contain("fisher/events/streams/s").And.Contain("id=" + file.StreamId);

        FindContribution sequence = await Contributor<EventSequenceFindContributor>(context).FindAsync(scope, FindQuery.Parse("#" + file.BinarySeqId), Token);

        sequence.Hits.Should().ContainSingle().Which.Url.Should().Contain("fisher/events/");
    }

    [Fact]
    public async Task Find_by_an_id_nothing_has_is_empty_and_never_writes()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);
        StudioScope scope = context.State.ActiveScope!;
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        foreach (IFindContributor contributor in context.Services.GetServices<IFindContributor>())
        {
            (await contributor.FindAsync(scope, FindQuery.Parse(Guid.NewGuid().ToString()), Token)).Hits.Should().BeEmpty(contributor.GetType().Name);
        }

        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    // ---- nav badges ----

    [Fact]
    public async Task The_dead_letter_badge_counts_the_files_letters_and_is_absent_for_none()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);
        StudioScope scope = context.State.ActiveScope!;
        StoreNavIndicatorContributor contributor = context.Services.GetServices<INavIndicatorContributor>().OfType<StoreNavIndicatorContributor>().Single();

        (await contributor.ReadAsync(scope, Token)).Should().NotContainKey(StoreNavigation.DeadLettersBadge);

        await using (SqliteConnectionScope writer = new(file.ConnectionString))
        {
            writer.Execute("insert into fi_dead_letters (id, projection_name, shard_name, event_sequence, tenant_id, exception_type, exception_message, timestamp) values ('d1', 'Orders', 'All', 1, null, 'X.Boom', 'boom', '2026-12-05T10:00:00.000Z')");
            writer.Execute("insert into fi_dead_letters (id, projection_name, shard_name, event_sequence, tenant_id, exception_type, exception_message, timestamp) values ('d2', 'Orders', 'All', 2, null, 'X.Boom', 'boom', '2026-12-05T10:00:01.000Z')");
        }

        IReadOnlyDictionary<string, DataStudio.Services.Settings.StudioNavBadge> badges = await contributor.ReadAsync(scope, Token);

        badges[StoreNavigation.DeadLettersBadge].Text.Should().Be("2");
        badges[StoreNavigation.DeadLettersBadge].Tone.Should().Be(DataStudio.Services.Settings.StudioNavBadgeTone.Danger);
        badges[StoreNavigation.DeadLettersBadge].IsDot.Should().BeFalse("a count is a number, not a dot");
    }

    [Fact]
    public async Task A_file_with_no_event_tables_draws_no_badge_and_the_sidebar_read_creates_nothing()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ds-fisher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "store.db");

        try
        {
            await using (SqliteConnectionScope writer = new("Data Source=" + path + ";Pooling=False"))
            {
                writer.Execute("create table app_notes (id integer primary key, body text)");
            }

            await using FisherComponentContext context = await FisherKitPagesContext.Create(options => FisherStoreFile.Configure(options, path, tenanted: false)).ReadyAsync();
            StoreNavIndicatorContributor contributor = context.Services.GetServices<INavIndicatorContributor>().OfType<StoreNavIndicatorContributor>().Single();
            FisherFileProof before = FisherFileProof.Of(folder);

            StoreNavReading reading = await contributor.ReadNumbersAsync(context.State.ActiveScope!, Token);

            reading.ProjectionsNeedAttention.Should().BeFalse("no event store, so no projection read");
            (await contributor.ReadAsync(context.State.ActiveScope!, Token)).Should().NotContainKey(StoreNavigation.ProjectionsBadge);
            FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(folder));
            await using (SqliteConnectionScope check = new("Data Source=" + path + ";Pooling=False"))
            {
                check.Scalar("select count(*) from sqlite_master where name like '%fi_events%'").Should().Be(0, "the sidebar is on every route and must never create an event store (hard rule 14's analogue)");
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task The_projections_dot_follows_the_summary_of_a_lagging_shard()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync(events: 5);
        using ServiceProvider host = file.Host(daemon: false);
        using IServiceScope scope = host.CreateScope();
        StoreNavIndicatorContributor contributor = scope.ServiceProvider.GetServices<INavIndicatorContributor>().OfType<StoreNavIndicatorContributor>().Single();
        StudioScope studio = new("default", "store.db", null);

        ProjectionSummary summary = await scope.ServiceProvider.GetRequiredService<IProjectionDataService>().GetSummaryAsync(studio, Token);
        StoreNavReading reading = await contributor.ReadNumbersAsync(studio, Token);
        IReadOnlyDictionary<string, DataStudio.Services.Settings.StudioNavBadge> badges = await contributor.ReadAsync(studio, Token);

        summary.MaxLag.Should().Be(5);
        reading.ProjectionsNeedAttention.Should().Be(summary.NeedsAttention);
        badges.ContainsKey(StoreNavigation.ProjectionsBadge).Should().Be(summary.NeedsAttention);

        if (summary.NeedsAttention)
        {
            badges[StoreNavigation.ProjectionsBadge].Title.Should().Contain(FisherProjectionFile.Shard).And.Contain("events behind");
        }
    }

    /// <summary>UI-4 D6: the box offers what it finds on a Fisher store - ids as well as table names - and says the table names are exact, as they are on every database module.</summary>
    [Fact]
    public void The_find_box_is_called_by_what_it_finds_on_a_store()
    {
        DataStudio.Database.Services.Settings.DatabaseText text = DataStudio.Fisher.Services.FisherText.Instance;

        text.FindLabel.Should().Be("Find by id");
        text.FindHint.Should().Contain("document or stream id").And.Contain("exact table or view name");
    }

    /// <summary>UI-4 D6: Query is in the rail while the SQL console's capability is effectively on, and out of it otherwise, as the SQLite module's own rail does.</summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void The_Query_entry_is_drawn_exactly_while_the_SQL_console_is_on(bool runSql, bool readOnly, bool shown)
    {
        using ServiceProvider host = FisherHost.Build(o =>
        {
            o.Capabilities = new FisherCapabilities { RunSql = runSql };
            o.ReadOnly = readOnly;
        });
        DataStudio.Database.Services.Settings.IDatabaseSettings settings = host.GetRequiredService<DataStudio.Database.Services.Settings.IDatabaseSettings>();

        DataStudio.Services.Settings.StudioNavItem query = DataStudio.Fisher.Services.FisherDescriptor.Instance.Navigation(settings)[0].Items.Single(static x => x.Label == "Query");

        query.IsShown.Should().NotBeNull();
        query.IsShown!(settings).Should().Be(shown);
    }

    /// <summary>The descriptor's sidebar draws the kit's sections in order, and its Projections entry carries the badge key the contributor fills.</summary>
    [Fact]
    public void The_sidebar_has_the_kits_sections_the_modules_schema_entry_and_the_badge_keys()
    {
        using ServiceProvider host = FisherHost.Build();
        DataStudio.Database.Services.Settings.IDatabaseSettings settings = host.GetRequiredService<DataStudio.Database.Services.Settings.IDatabaseSettings>();

        IReadOnlyList<DataStudio.Services.Settings.StudioNavSection> sections = DataStudio.Fisher.Services.FisherDescriptor.Instance.Navigation(settings);

        sections.Select(static x => x.Title).Should().Equal("Data", "Database", "Events", "Operations", "System");
        sections[0].Items.Select(static x => x.Label).Should().Equal("Overview", "Stores", "Tenants", "Documents", "Query");
        sections[0].Items[4].Route.Should().Be("sqlite/query", "the SQL console is the SQLite module's page over the file");
        sections[1].Items.Select(static x => x.Label).Should().Equal("Tables", "Connection", "Relationships", "Storage", "Schema");
        sections[2].Items.Select(static x => x.Label).Should().Equal("Streams", "Feed", "Event types", "Event flow", "Dead letters");
        sections[3].Items.Select(static x => x.Route).Should().Equal("sqlite/health", "fisher/projections");
        sections[3].Items[1].BadgeKey.Should().Be(StoreNavigation.ProjectionsBadge);
        sections[4].Items.Should().ContainSingle().Which.Route.Should().Be("fisher/config");
        sections[2].Items[4].BadgeKey.Should().Be(StoreNavigation.DeadLettersBadge);
        sections[0].Items[0].Route.Should().Be("fisher");
    }
}
