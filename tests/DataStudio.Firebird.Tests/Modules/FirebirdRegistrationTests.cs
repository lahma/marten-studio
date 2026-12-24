using System.Data.Common;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Live;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Services.Database;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Health;
using DataStudio.Firebird.Services.Sources;
using DataStudio.Firebird.Tests.Support;
using DataStudio.Services.Settings;

namespace DataStudio.Firebird.Tests.Modules;

/// <summary>
/// <c>AddFirebird()</c>: what it registers, that it is refused beside another database module in either order, that it changes nothing and connects to nothing until the shell
/// is mapped and somebody opens a page, and that the shell composes it.
/// </summary>
public class FirebirdRegistrationTests
{
    private const string Host = "Data Source=nowhere.invalid;Database=alias;User=u;Password=p";

    [Fact]
    public void The_module_registers_its_descriptor_its_settings_the_kit_the_sources_the_seams_and_the_options()
    {
        using ServiceProvider host = FirebirdHost.Build();
        using IServiceScope scope = host.CreateScope();
        IServiceProvider services = scope.ServiceProvider;

        services.GetRequiredService<StudioDescriptor>().Should().BeSameAs(FirebirdDescriptor.Instance);
        services.GetRequiredService<IDatabaseSettings>().Should().BeOfType<FirebirdSettings>();
        services.GetRequiredService<IOptions<FirebirdOptions>>().Value.Should().NotBeNull();
        services.GetRequiredService<IStudioSourceProvider>().Should().BeOfType<FirebirdSourceProvider>();
        services.GetRequiredService<IStudioLinks>().Should().BeSameAs(FirebirdLinks.Instance);
        services.GetRequiredService<IFirebirdOverviewReader>().Should().BeOfType<FirebirdOverviewReader>();
        services.GetRequiredService<IDatabaseCatalogSource>().Should().BeOfType<FirebirdCatalogSource>();
        services.GetRequiredService<IDatabaseRowSource>().Should().BeOfType<FirebirdRowSource>();
        services.GetRequiredService<IDatabaseConsoleEngine>().Should().BeOfType<FirebirdConsoleEngine>();

        services.GetRequiredService<StudioCapabilityGuard>().Should().NotBeNull();
        services.GetRequiredService<StudioSourceResolver>().Should().NotBeNull();
        services.GetServices<IStudioModule>().Should().ContainSingle().Which.Key.Should().Be("firebird");
        // Health brings the rail: one rail, the one that reads the badge too.
        services.GetServices<IStudioModuleRail>().Should().ContainSingle().Which.Should().BeOfType<DatabaseModuleRail>();
        services.GetRequiredService<IHealthSettings>().Should().BeOfType<FirebirdSettings>();
        services.GetRequiredService<IHealthEngine>().Should().BeOfType<FirebirdHealthEngine>();
        services.GetRequiredService<IHealthVisitorModule>().Should().BeOfType<FirebirdHealthVisitor>();
        services.GetRequiredService<IHealthService>().Should().NotBeNull();
        services.GetServices<IHealthStatementMask>().Should().BeEmpty("no finding shows another program's statement");
    }

    [Fact]
    public void Calling_it_twice_is_safe_and_registers_one_module()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddDataStudio().AddFirebird().AddFirebird();

        using ServiceProvider host = services.BuildServiceProvider();

        host.GetServices<IStudioModule>().Should().ContainSingle();
        host.GetServices<StudioRegistrationMarker>().Should().ContainSingle();
        host.GetRequiredService<StudioRegistrationMarker>().Should().Be(new StudioRegistrationMarker("firebird", "the Firebird module", "AddFirebird()"));
    }

    [Theory]
    [InlineData("postgres", "the Postgres module", "AddPostgres()")]
    [InlineData("marten", "the Marten module", "AddMarten()")]
    [InlineData("sqlite", "the SQLite module", "AddSqlite()")]
    public void It_is_refused_beside_another_database_module_in_either_order_and_leaves_the_registrations_as_it_found_them(string key, string product, string registeredBy)
    {
        ServiceCollection services = new();
        DataStudioBuilder builder = services.AddDataStudio();
        StudioRegistrationMarker.Claim(services, new StudioRegistrationMarker(key, product, registeredBy));
        ServiceDescriptor[] before = [.. services];

        FluentActions.Invoking(() => builder.AddFirebird())
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain("AddFirebird() was called in an application that already registered " + product + " with " + registeredBy);

        services.Should().Equal(before);

        ServiceCollection after = new();
        after.AddDataStudio().AddFirebird();

        FluentActions.Invoking(() => StudioRegistrationMarker.Claim(after, new StudioRegistrationMarker(key, product, registeredBy)))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain(registeredBy + " was called in an application that already registered the Firebird module with AddFirebird()");
    }

    [Fact]
    public void The_engine_alone_is_refused_beside_it_in_either_order()
    {
        ServiceCollection first = new();
        StudioSourceSeamClaim.Claim(first, "AddPostgresDiagnostics()", byModule: false, FirebirdWords.EngineBesideModule);

        FluentActions.Invoking(() => first.AddDataStudio().AddFirebird())
            .Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("AddFirebird()").And.Contain("AddPostgresDiagnostics()");

        ServiceCollection second = new();
        second.AddDataStudio().AddFirebird();

        FluentActions.Invoking(() => StudioSourceSeamClaim.Claim(second, "AddPostgresDiagnostics()", byModule: false, FirebirdWords.EngineBesideModule))
            .Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("AddPostgresDiagnostics()").And.Contain("AddFirebird()");
    }

    [Fact]
    public void Registering_and_resolving_the_module_connects_to_nothing_and_calls_no_factory()
    {
        int factoryCalls = 0;

        using ServiceProvider host = FirebirdHost.Build(options =>
        {
            options.AddDataSource("listed", _ =>
            {
                Interlocked.Increment(ref factoryCalls);
                return new CountingFirebirdDataSource(Host);
            });
            options.ConsoleDataSource = _ =>
            {
                Interlocked.Increment(ref factoryCalls);
                return new CountingFirebirdDataSource(Host);
            };
        });

        using IServiceScope scope = host.CreateScope();

        scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
        scope.ServiceProvider.GetRequiredService<IFirebirdOverviewReader>();
        scope.ServiceProvider.GetRequiredService<StudioState>();
        scope.ServiceProvider.GetServices<IStudioModule>();
        _ = scope.ServiceProvider.GetRequiredService<IDatabaseSettings>().BrowsableSchemas;

        factoryCalls.Should().Be(0, "a factory is called when its source is first used, not when the module is registered or resolved");
    }

    [Fact]
    public void The_shell_composes_the_module_with_its_descriptors_page_assemblies_and_navigation()
    {
        using ServiceProvider host = FirebirdHost.Build();
        StudioShellDescriptor shell = host.GetRequiredService<StudioShellDescriptor>();

        shell.Modules.Should().ContainSingle().Which.Key.Should().Be("firebird");
        shell.PageAssemblies.Select(static x => x.Segment).Should().Contain("firebird");
        shell.Navigation.Select(static x => x.Title).Should().Equal("Data", "Database", "Operations", "Studio");
        shell.Navigation.Single(static x => x.Title == "Database").Items.Select(static x => x.Label).Should().Equal("Tables", "Connection", "Relationships");

        // The shell's own page is Activity, so the page of connections and transactions is Monitoring; it is drawn only with its capability.
        shell.Navigation.Single(static x => x.Title == "Operations").Items.Select(static x => x.Label).Should().Equal("Health", "Monitoring", "Storage");

        // The entry carries the number of open warnings.
        shell.Navigation.Single(static x => x.Title == "Operations").Items[0].BadgeKey.Should().Be(StudioNavBadgeKeys.Health);
    }

    [Fact]
    public void The_registration_keeps_the_hosts_own_data_source_registrations()
    {
        CountingFirebirdDataSource mine = new(Host);

        using ServiceProvider host = FirebirdHost.Build(register: services => services.AddSingleton<DbDataSource>(mine));

        host.GetRequiredService<DbDataSource>().Should().BeSameAs(mine);
        mine.Created.Should().Be(0);
    }
}
