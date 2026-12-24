using Bunit;

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Settings;
using DataStudio.Fisher.Components;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Sqlite.Services.Health;
using DataStudio.StoreKit.Components.Pages;
using DataStudio.StoreKit.Components.Slots;

namespace DataStudio.Fisher.Tests.Pages;

/// <summary>The store kit's Overview in a Fisher host says what Health found: the SQLite module's glance, in the kit's health slot.</summary>
public sealed class FisherOverviewHealthTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    private readonly TaskCompletionSource firstRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int reads;

    /// <summary>A Fisher host over <paramref name="file" /> whose health takes the library to be <paramref name="sqliteVersion" /> and counts the reports asked of it.</summary>
    private async Task<FisherComponentContext> ContextAsync(FisherStoreFile file, string sqliteVersion) =>
        await FisherKitPagesContext.Create(
            options => FisherStoreFile.Configure(options, file.FilePath, tenanted: false),
            register: services =>
            {
                services.AddSingleton<IHealthEngine>(provider => new SqliteHealthEngine(
                    provider.GetRequiredService<SqliteHealthRegistry>(),
                    provider.GetRequiredService<IHealthSettings>(),
                    null,
                    _ => sqliteVersion));
                services.AddScoped<IHealthService>(provider => new CountedHealth(ActivatorUtilities.CreateInstance<HealthService>(provider), () =>
                {
                    Interlocked.Increment(ref reads);
                    firstRead.TrySetResult();
                }));
            }).ReadyAsync();

    [Fact]
    public void The_module_fills_the_health_slot_with_every_parameter_of_its_contract()
    {
        using ServiceProvider host = FisherHost.Build();
        StoreSlots slots = host.GetRequiredService<StoreSlots>();

        slots.Contracts().Where(static x => x.Component is not null).Select(static x => x.Slot).Should().Equal(nameof(StoreSlots.OverviewHealth));
        slots.OverviewHealth.Should().Be<FisherOverviewHealth>();

        Dictionary<string, Type> parameters = typeof(FisherOverviewHealth).GetProperties()
            .Where(static x => x.IsDefined(typeof(ParameterAttribute), true))
            .ToDictionary(static x => x.Name, static x => x.PropertyType, StringComparer.Ordinal);

        parameters.Should().BeEquivalentTo(StoreOverviewHealthSlot.Contract);
    }

    [Fact]
    public async Task What_health_found_is_on_the_overview_with_its_links_and_is_not_a_second_main_content()
    {
        // A library with a listed problem is something that needs attention whatever the file holds.
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file, "3.45.0");

        context.Navigate("studio/fisher");
        IRenderedComponent<Overview> page = context.Render<Overview>();

        page.WaitForAssertion(() => page.FindAll("section.ms-overview-health").Should().ContainSingle(), Wait);
        page.Find("section.ms-overview-health h2").TextContent.Should().Be("Needs attention");
        page.FindAll("section.ms-overview-health a").Should().Contain(static x => x.GetAttribute("href")!.Contains("sqlite/health", StringComparison.Ordinal));
        page.Find("section.ms-overview-health").HasAttribute("data-ms-main").Should().BeFalse("the page's main content is its own (D55)");
        page.FindAll("[data-ms-main]").Count.Should().BeLessThanOrEqualTo(1);
    }

    [Fact]
    public async Task With_nothing_that_needs_attention_the_overview_draws_no_health_section()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file, "3.99.0");

        context.Navigate("studio/fisher");
        IRenderedComponent<Overview> page = context.Render<Overview>();

        await firstRead.Task.WaitAsync(Wait, Token);
        await page.InvokeAsync(static () => { });

        HealthReport report = await context.Services.GetRequiredService<IHealthService>()
            .GetReportAsync(context.State.ActiveScope!, HealthReportRequest.Regular, Token);
        report.Findings.Should().NotContain(static x => x.Severity != HealthSeverity.Info, "or this test is about a page that has something to say");
        page.FindAll("section.ms-overview-health").Should().BeEmpty();
    }

    [Fact]
    public async Task The_glance_reads_again_on_Refresh_and_on_a_tick_only_after_the_health_interval()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file, "3.45.0");
        SteppedClock clock = new();
        StoreSharedRead shared = new(clock);
        StudioScope scope = context.State.ActiveScope!;

        IRenderedComponent<FisherOverviewHealth> glance = context.Render<FisherOverviewHealth>(
            ParameterView(scope, shared, refresh: 0, reload: 0));
        glance.WaitForAssertion(() => glance.FindAll("section.ms-overview-health").Should().ContainSingle(), Wait);
        reads.Should().Be(1, "the glance's own first read is not made a second time");

        glance.Render(ParameterView(scope, shared, refresh: 1, reload: 0));
        reads.Should().Be(1, "a tick within the interval asks nothing");

        clock.Advance(context.Services.GetRequiredService<IHealthSettings>().EffectiveHealthInterval);
        glance.Render(ParameterView(scope, shared, refresh: 2, reload: 0));
        glance.WaitForAssertion(() => reads.Should().Be(2), Wait);

        glance.Render(ParameterView(scope, shared, refresh: 3, reload: 1));
        glance.WaitForAssertion(() => reads.Should().Be(3), Wait);
    }

    [Fact]
    public async Task The_tile_part_draws_nothing_and_reads_nothing()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file, "3.45.0");
        StudioScope scope = context.State.ActiveScope!;

        IRenderedComponent<FisherOverviewHealth> tile = context.Render<FisherOverviewHealth>(parameters => parameters
            .Add(x => x.StoreKey, scope.StoreKey)
            .Add(x => x.DatabaseId, scope.DatabaseId)
            .Add(x => x.Part, StoreOverviewHealthSlot.Tile)
            .Add(x => x.Shared, new StoreSharedRead()));

        tile.Markup.Trim().Should().BeEmpty();
        reads.Should().Be(0);
    }

    private static Action<ComponentParameterCollectionBuilder<FisherOverviewHealth>> ParameterView(StudioScope scope, StoreSharedRead shared, long refresh, long reload) =>
        parameters => parameters
            .Add(x => x.StoreKey, scope.StoreKey)
            .Add(x => x.DatabaseId, scope.DatabaseId)
            .Add(x => x.Part, StoreOverviewHealthSlot.Region)
            .Add(x => x.Refresh, refresh)
            .Add(x => x.Reload, reload)
            .Add(x => x.Shared, shared);

    private sealed class SteppedClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan by) => now += by;
    }

    private sealed class CountedHealth(IHealthService inner, Action reading) : IHealthService
    {
        public Task<HealthReport> GetReportAsync(StudioScope scope, HealthReportRequest request, CancellationToken cancellationToken = default)
        {
            reading();
            return inner.GetReportAsync(scope, request, cancellationToken);
        }

        public Task<HealthGlance?> GlanceAsync(StudioScope scope, CancellationToken cancellationToken = default) => inner.GlanceAsync(scope, cancellationToken);

        public Task<HealthGlance?> CheckAsync(StudioScope scope, CancellationToken cancellationToken = default) => inner.CheckAsync(scope, cancellationToken);

        public Task<IReadOnlyList<HealthReportFinding>> CachedFindingsAsync(StudioScope scope, IReadOnlyCollection<string> codes, CancellationToken cancellationToken = default) =>
            inner.CachedFindingsAsync(scope, codes, cancellationToken);
    }
}
