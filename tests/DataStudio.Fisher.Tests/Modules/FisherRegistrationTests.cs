using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// <c>AddFisher()</c>: what it registers, that it is refused beside another database module in either order and beside the engine alone, that calling it twice changes nothing, and that
/// the shell composes it with the SQLite pages it brings.
/// </summary>
public class FisherRegistrationTests
{
    [Fact]
    public void The_module_registers_its_descriptor_its_settings_the_kit_and_the_options()
    {
        using ServiceProvider host = FisherHost.Build();
        using IServiceScope scope = host.CreateScope();
        IServiceProvider services = scope.ServiceProvider;

        services.GetRequiredService<StudioDescriptor>().Should().BeSameAs(FisherDescriptor.Instance);
        services.GetRequiredService<IDatabaseSettings>().Should().BeOfType<FisherSettings>();
        services.GetRequiredService<IOptions<FisherOptions>>().Value.Should().NotBeNull();
        services.GetRequiredService<ISqliteOverviewReader>().Should().BeOfType<SqliteOverviewReader>("the SQLite pages' reads are the module's too");
        services.GetRequiredService<StudioCapabilityGuard>().Should().NotBeNull();
        services.GetRequiredService<StudioState>().Should().NotBeNull();
        services.GetServices<IStudioModule>().Should().ContainSingle().Which.Key.Should().Be("fisher");
        host.GetRequiredService<StudioRegistrationMarker>().Should().Be(new StudioRegistrationMarker("fisher", "the Fisher module", "AddFisher()"));
    }

    [Fact]
    public void One_instance_answers_the_kits_settings()
    {
        using ServiceProvider host = FisherHost.Build();

        host.GetRequiredService<IDatabaseSettings>().Should().BeSameAs(host.GetRequiredService<IDatabaseSettings>());
    }

    [Fact]
    public void Calling_it_twice_is_safe_and_registers_one_module()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddDataStudio().AddFisher().AddFisher();

        using ServiceProvider host = services.BuildServiceProvider();

        host.GetServices<IStudioModule>().Should().ContainSingle();
        host.GetServices<StudioRegistrationMarker>().Should().ContainSingle();
        host.GetServices<StudioSourceSeamClaim>().Should().ContainSingle();
    }

    [Fact]
    public void It_is_refused_after_the_SQLite_module_in_the_existing_words()
    {
        ServiceCollection services = new();
        services.AddDataStudio().AddSqlite();

        FluentActions.Invoking(() => services.AddDataStudio().AddFisher())
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain("AddFisher() was called in an application that already registered the SQLite module with AddSqlite()")
            .And.Contain("One database module per application");
        services.Where(static x => x.ServiceType == typeof(StudioRegistrationMarker)).Should().ContainSingle("nothing of the refused module is registered");
    }

    [Fact]
    public void The_SQLite_module_is_refused_after_it_in_the_existing_words()
    {
        ServiceCollection services = new();
        services.AddDataStudio().AddFisher();

        FluentActions.Invoking(() => services.AddDataStudio().AddSqlite())
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain("AddSqlite() was called in an application that already registered the Fisher module with AddFisher()");
    }

    /// <summary>
    /// The Postgres and Marten modules claim the shell's marker with the same call, so the module whose marker is already there is what each meets, in either order. This suite does not
    /// reference them (the Fisher module has none of their stores), so the test builds their markers as their registrations do.
    /// </summary>
    [Theory]
    [InlineData("postgres", "the Postgres module", "AddPostgres()")]
    [InlineData("marten", "the Marten module", "AddMarten()")]
    public void It_is_refused_after_another_database_module(string key, string product, string registeredBy)
    {
        ServiceCollection services = new();
        StudioRegistrationMarker.Claim(services, new StudioRegistrationMarker(key, product, registeredBy));

        FluentActions.Invoking(() => services.AddDataStudio().AddFisher())
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain("AddFisher() was called in an application that already registered " + product + " with " + registeredBy)
            .And.Contain("One database module per application");
    }

    [Theory]
    [InlineData("postgres", "the Postgres module", "AddPostgres()")]
    [InlineData("marten", "the Marten module", "AddMarten()")]
    public void Another_database_module_is_refused_after_it(string key, string product, string registeredBy)
    {
        ServiceCollection services = new();
        services.AddDataStudio().AddFisher();

        FluentActions.Invoking(() => StudioRegistrationMarker.Claim(services, new StudioRegistrationMarker(key, product, registeredBy)))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain(registeredBy + " was called in an application that already registered the Fisher module with AddFisher()");
    }

    /// <summary>The engine alone registers the core's source seam as a module does; the claim on it is the core's, so the engine is refused beside the module in both orders.</summary>
    [Fact]
    public void The_engine_alone_is_refused_beside_the_module_in_both_orders()
    {
        const string Engine = "AddPostgresDiagnostics()";

        ServiceCollection engineFirst = new();
        StudioSourceSeamClaim.Claim(engineFirst, Engine, byModule: false);

        FluentActions.Invoking(() => engineFirst.AddDataStudio().AddFisher())
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().StartWith("AddFisher() was called in an application that already called AddPostgresDiagnostics().");
        engineFirst.Where(static x => x.ServiceType == typeof(StudioRegistrationMarker)).Should().BeEmpty("refused before anything of the module is registered");

        ServiceCollection moduleFirst = new();
        moduleFirst.AddDataStudio().AddFisher();

        FluentActions.Invoking(() => StudioSourceSeamClaim.Claim(moduleFirst, Engine, byModule: false))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().StartWith("AddPostgresDiagnostics() was called in an application that already called AddFisher().");
    }

    [Fact]
    public void An_option_out_of_bounds_is_refused_with_the_Fisher_options_name()
    {
        using ServiceProvider host = FisherHost.Build(options => options.MaxPageSize = 0);

        FluentActions.Invoking(() => host.GetRequiredService<IOptions<FisherOptions>>().Value)
            .Should().Throw<OptionsValidationException>()
            .Which.Message.Should().Contain("FisherOptions").And.NotContain("SqliteOptions");
    }

    [Fact]
    public void The_shell_composes_the_module_with_the_sqlite_pages_it_brings_and_its_own_segment()
    {
        using ServiceProvider host = FisherHost.Build();
        StudioShellDescriptor shell = host.GetRequiredService<StudioShellDescriptor>();

        shell.Modules.Should().ContainSingle().Which.Key.Should().Be("fisher");
        shell.PageAssemblies.Select(static x => x.Segment).Should().Contain(["sqlite", "fisher"]);
        shell.Navigation.Select(static x => x.Title).Should().Equal("Data", "Database", "Studio");
    }
}
