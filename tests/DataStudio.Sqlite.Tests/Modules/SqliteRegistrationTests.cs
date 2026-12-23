using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Live;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Services.Sources;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Modules;

/// <summary>
/// <c>AddSqlite()</c>: what it registers, that it is refused beside another database module in either order, that it changes nothing and connects to nothing until the shell is mapped and
/// somebody opens a page, and that the shell composes it.
/// </summary>
public class SqliteRegistrationTests
{
    [Fact]
    public void The_module_registers_its_descriptor_its_settings_the_kit_the_sources_the_health_rail_and_the_options()
    {
        using ServiceProvider host = SqliteHost.Build();
        using IServiceScope scope = host.CreateScope();
        IServiceProvider services = scope.ServiceProvider;

        services.GetRequiredService<StudioDescriptor>().Should().BeSameAs(SqliteDescriptor.Instance);
        services.GetRequiredService<IDatabaseSettings>().Should().BeOfType<SqliteSettings>();
        services.GetRequiredService<IOptions<SqliteOptions>>().Value.Should().NotBeNull();
        services.GetRequiredService<IStudioSourceProvider>().Should().BeOfType<SqliteSourceProvider>();
        services.GetRequiredService<IStudioLinks>().Should().BeSameAs(SqliteLinks.Instance);
        services.GetRequiredService<ISqliteOverviewReader>().Should().BeOfType<SqliteOverviewReader>();

        // The kit's own: the scope, authorization, capability and audit services, and the module as the shell's.
        services.GetRequiredService<StudioCapabilityGuard>().Should().NotBeNull();
        services.GetRequiredService<StudioState>().Should().NotBeNull();
        services.GetRequiredService<StudioAuthorization>().Should().NotBeNull();
        services.GetRequiredService<StudioSourceResolver>().Should().NotBeNull();
        services.GetServices<IStudioModule>().Should().ContainSingle().Which.Key.Should().Be("sqlite");
        services.GetServices<IStudioModuleRail>().Should().ContainSingle().Which.Should().BeOfType<DatabaseModuleRail>();
    }

    [Fact]
    public void One_instance_answers_the_kits_settings_and_the_marker_names_the_module()
    {
        using ServiceProvider host = SqliteHost.Build();

        host.GetRequiredService<IDatabaseSettings>().Should().BeSameAs(host.GetRequiredService<IDatabaseSettings>());
        host.GetRequiredService<StudioRegistrationMarker>().Should().Be(new StudioRegistrationMarker("sqlite", "the SQLite module", "AddSqlite()"));
    }

    [Fact]
    public void Calling_it_twice_is_safe_and_registers_one_module()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddDataStudio().AddSqlite().AddSqlite();

        using ServiceProvider host = services.BuildServiceProvider();

        host.GetServices<IStudioModule>().Should().ContainSingle();
        host.GetServices<StudioRegistrationMarker>().Should().ContainSingle();
    }

    /// <summary>
    /// The refusal is the shared marker's: the other database modules claim it with the same call (<c>StudioRegistrationMarker.Claim</c>), so a module whose marker is already there is
    /// what each of them meets, in either order. The test builds the other module's marker as that module's registration does.
    /// </summary>
    [Theory]
    [InlineData("postgres", "the Postgres module", "AddPostgres()")]
    [InlineData("marten", "the Marten module", "AddMarten()")]
    public void It_is_refused_after_another_database_module(string key, string product, string registeredBy)
    {
        ServiceCollection services = new();
        StudioRegistrationMarker.Claim(services, new StudioRegistrationMarker(key, product, registeredBy));

        FluentActions.Invoking(() => services.AddDataStudio().AddSqlite())
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain("AddSqlite() was called in an application that already registered " + product + " with " + registeredBy)
            .And.Contain("One database module per application");
    }

    /// <summary>A refused <c>AddSqlite</c> registers nothing: the claim on the source seam, made before the marker's, is rolled back with the refusal.</summary>
    [Fact]
    public void A_refused_AddSqlite_leaves_the_registrations_as_it_found_them()
    {
        ServiceCollection services = new();
        DataStudioBuilder builder = services.AddDataStudio();
        StudioRegistrationMarker.Claim(services, new StudioRegistrationMarker("postgres", "the Postgres module", "AddPostgres()"));
        ServiceDescriptor[] before = [.. services];

        FluentActions.Invoking(() => builder.AddSqlite()).Should().Throw<InvalidOperationException>();

        services.Should().Equal(before);
    }

    [Theory]
    [InlineData("postgres", "the Postgres module", "AddPostgres()")]
    [InlineData("marten", "the Marten module", "AddMarten()")]
    public void Another_database_module_is_refused_after_it(string key, string product, string registeredBy)
    {
        ServiceCollection services = new();
        services.AddDataStudio().AddSqlite();

        FluentActions.Invoking(() => StudioRegistrationMarker.Claim(services, new StudioRegistrationMarker(key, product, registeredBy)))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain(registeredBy + " was called in an application that already registered the SQLite module with AddSqlite()");
    }

    /// <summary>A host that adds the module and never maps the shell, or never opens a page, is the application it was: no source is built, no factory called, no file opened.</summary>
    [Fact]
    public void Registering_and_resolving_the_module_connects_to_nothing()
    {
        using TempFolder folder = new();
        string path = folder.File("never-opened.db");
        int factoryCalls = 0;

        using ServiceProvider host = SqliteHost.Build(options =>
            options.AddDataSource("listed", _ =>
            {
                Interlocked.Increment(ref factoryCalls);
                return new SqliteTestDataSource(TestDatabase.HostString(path));
            }));

        using IServiceScope scope = host.CreateScope();

        // Everything the module registered that a page resolves, resolved: the settings, the kit's services, the provider, the reader, the module and its rail.
        scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
        scope.ServiceProvider.GetRequiredService<ISqliteOverviewReader>();
        scope.ServiceProvider.GetRequiredService<StudioState>();
        scope.ServiceProvider.GetServices<IStudioModule>();
        scope.ServiceProvider.GetServices<IStudioModuleRail>();
        _ = scope.ServiceProvider.GetRequiredService<IDatabaseSettings>().BrowsableSchemas;

        factoryCalls.Should().Be(0, "the factory is called when a source is first used, not when the module is registered or resolved");
        File.Exists(path).Should().BeFalse("nothing opened the database, so nothing created its file");
    }

    [Fact]
    public void The_shell_composes_the_module_with_its_descriptors_page_assembly_and_navigation()
    {
        using ServiceProvider host = SqliteHost.Build();
        StudioShellDescriptor shell = host.GetRequiredService<StudioShellDescriptor>();

        shell.Modules.Should().ContainSingle().Which.Key.Should().Be("sqlite");
        shell.PageAssemblies.Select(static x => x.Segment).Should().Contain("sqlite");
        shell.Navigation.Select(static x => x.Title).Should().Equal("Data", "Database", "Operations", "Studio");
    }
}
