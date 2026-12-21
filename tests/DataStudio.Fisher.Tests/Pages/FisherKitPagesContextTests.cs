using Microsoft.Extensions.DependencyInjection;

using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Components.Slots;
using DataStudio.StoreKit.Services;
using DataStudio.StoreKit.Services.Projections;
using DataStudio.StoreKit.Services.Settings;
using DataStudio.StoreKit.Services.Shapes;

namespace DataStudio.Fisher.Tests.Pages;

/// <summary>The kit's own services over a Fisher host: the context the later packets render kit pages in resolves what the kit registers, over the module's own settings and no slot.</summary>
public class FisherKitPagesContextTests
{
    [Fact]
    public async Task The_context_registers_the_kit_over_the_modules_settings_and_routes_with_no_slot_filled()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using FisherComponentContext context = FisherKitPagesContext.Create(options => FisherStoreFile.Configure(options, file.FilePath, tenanted: false));

        context.Services.GetRequiredService<IStoreSettings>().Should().BeOfType<FisherSettings>();
        context.Services.GetRequiredService<StoreSlots>().Should().BeSameAs(StoreSlots.None);
        context.Services.GetRequiredService<ProjectionLagHistory>().Should().NotBeNull();
        context.Services.GetRequiredService<ShapeCheckCache>().Should().NotBeNull();
        StoreRoutes.DocumentsRoute.Should().Be("fisher/documents");
        StoreRoutes.QueryRoute.Should().Be("sqlite/query");
    }
}
