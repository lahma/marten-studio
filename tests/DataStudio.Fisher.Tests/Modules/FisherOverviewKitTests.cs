using Fisher;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Sources;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Configuration;
using DataStudio.Fisher.Services.Shapes;
using DataStudio.Fisher.Services.Tenants;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Services;
using DataStudio.StoreKit.Services.Configuration;
using DataStudio.StoreKit.Services.Shapes;
using DataStudio.StoreKit.Services.Tenants;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>What the module registers for the overview pages of the store kit, and what it leaves to the kit.</summary>
public class FisherOverviewKitTests
{
    [Fact]
    public async Task The_module_registers_the_four_overview_services_scoped_and_resolves_them_with_every_service_validated()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = FisherHost.Build(register: services => services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: false)));
        FisherFileProof before = FisherFileProof.Of(file.Folder);
        using IServiceScope scope = host.CreateScope();

        scope.ServiceProvider.GetRequiredService<IStoreInfoService>().Should().BeOfType<FisherStoreInfoService>();
        scope.ServiceProvider.GetRequiredService<ITenantOverviewService>().Should().BeOfType<FisherTenantOverviewService>();
        scope.ServiceProvider.GetRequiredService<IConfigurationService>().Should().BeOfType<FisherConfigurationService>();
        scope.ServiceProvider.GetRequiredService<IDocumentShapeCheck>().Should().BeOfType<FisherDocumentShapeCheck>();

        FisherFileProof.Of(file.Folder).Should().BeEquivalentTo(before, "resolving them opens nothing");
    }

    [Fact]
    public async Task The_nav_indicators_are_the_kits_own_and_the_module_registers_none_of_its_own()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using FisherComponentContext context = FisherKitPagesContext.Create(options => FisherStoreFile.Configure(options, file.FilePath, tenanted: false));

        Type?[] contributors = [.. context.Services.Where(static x => x.ServiceType == typeof(INavIndicatorContributor)).Select(static x => x.ImplementationType)];

        contributors.Should().ContainSingle().Which.Should().Be<StoreNavIndicatorContributor>("the contributor reads the data services and names no store, so the kit registers it once");
    }
}
