using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Postgres.Tests.Modules;

/// <summary>
/// The health report and the sidebar's badges are the database kit's classes and log under the names they had in this module, which a
/// host's log filters may hold. The module says those names, so they are pinned as literals, against the registered module.
/// </summary>
public class HealthLogCategoryTests
{
    [Fact]
    public void The_registered_module_names_the_categories_a_hosts_filters_hold()
    {
        ServiceCollection services = new();
        services.AddDataStudio().AddPostgres();

        using ServiceProvider host = services.BuildServiceProvider();
        IHealthVisitorModule module = host.GetRequiredService<IHealthVisitorModule>();

        module.LogCategory.Should().Be("DataStudio.Postgres.Services.Health.HealthService");
        module.BadgeLogCategory.Should().Be("DataStudio.Postgres.Services.Live.NavIndicatorService");
    }
}
