using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Modules;

/// <summary>The SQLite module's <c>IDatabaseSettings</c>: live over its options and the shell's, and honest about what it offers.</summary>
public class SqliteSettingsTests
{
    private static IDatabaseSettings Settings(ServiceProvider host) => host.GetRequiredService<IDatabaseSettings>();

    [Fact]
    public void It_names_the_module_its_options_its_capabilities_and_its_home()
    {
        using ServiceProvider host = SqliteHost.Build();
        IDatabaseSettings settings = Settings(host);

        settings.OptionsTypeName.Should().Be("SqliteOptions");
        settings.CapabilitiesTypeName.Should().Be("SqliteCapabilities");
        settings.Text.Should().BeSameAs(SqliteText.Instance);
        settings.DatabaseHomeRoute.Should().Be("sqlite");
        settings.IsDocumentTypeVisible.Should().BeNull();
        settings.BrowsableSchemas.Should().Equal("main");
        settings.AllCapabilities().Should().Be("SqliteCapabilities.All()");
        settings.OptionName("Capabilities.RunSql").Should().Be("SqliteOptions.Capabilities.RunSql");
    }

    [Fact]
    public void It_offers_the_three_reads_authorized_like_writes_and_nothing_that_mutates()
    {
        using ServiceProvider host = SqliteHost.Build();

        Settings(host).Capabilities.Should().Equal(StudioCapability.RunSql, StudioCapability.BrowseDatabase, StudioCapability.ViewDefinitions);
        host.GetRequiredService<StudioCapabilityGuard>().OfferedMutating.Should().BeEmpty();
    }

    [Fact]
    public void Each_capability_is_the_options_flag_of_its_name()
    {
        using ServiceProvider host = SqliteHost.Build(o => o.Capabilities = new SqliteCapabilities { BrowseDatabase = true });
        IDatabaseSettings settings = Settings(host);

        settings.IsConfigured(StudioCapability.RunSql).Should().BeFalse();
        settings.IsConfigured(StudioCapability.BrowseDatabase).Should().BeTrue();
        settings.IsConfigured(StudioCapability.ViewDefinitions).Should().BeFalse();
    }

    [Theory]
    [InlineData("EditDocuments")]
    [InlineData("ApplySchemaChanges")]
    [InlineData("ViewDatabaseActivity")]
    [InlineData("RunLinqQueries")]
    public void A_capability_the_module_does_not_have_is_asked_about_loudly(string name)
    {
        StudioCapability capability = Enum.Parse<StudioCapability>(name);

        using ServiceProvider host = SqliteHost.Build();

        FluentActions.Invoking(() => Settings(host).IsConfigured(capability))
            .Should().Throw<ArgumentOutOfRangeException>().WithMessage("*SqliteCapabilities has no property for this capability*");
    }

    [Fact]
    public void Read_only_is_either_switch_and_names_the_one_that_is_on()
    {
        using (ServiceProvider off = SqliteHost.Build())
        {
            Settings(off).ReadOnly.Should().BeFalse();
            Settings(off).ReadOnlyOptionName.Should().Be("SqliteOptions.ReadOnly", "the module's own is the one a host reads to learn which switch exists");
        }

        using (ServiceProvider own = SqliteHost.Build(o => o.ReadOnly = true))
        {
            Settings(own).ReadOnly.Should().BeTrue();
            Settings(own).ReadOnlyOptionName.Should().Be("SqliteOptions.ReadOnly");
        }

        using (ServiceProvider shell = SqliteHost.Build(shell: o => o.ReadOnly = true))
        {
            Settings(shell).ReadOnly.Should().BeTrue();
            Settings(shell).ReadOnlyOptionName.Should().Be("DataStudioOptions.ReadOnly");
        }
    }

    [Fact]
    public void The_policies_the_sizes_and_the_timeout_are_the_options()
    {
        using ServiceProvider host = SqliteHost.Build(o =>
        {
            o.SourceAuthorizationPolicy = "scope";
            o.WriteAuthorizationPolicy = "write";
            o.DefaultPageSize = 10;
            o.MaxPageSize = 20;
            o.MaxInlineValueBytes = 30;
            o.MaxSqlConsoleRows = 40;
            o.ExactCountThreshold = 50;
            o.QueryTimeout = TimeSpan.FromSeconds(7);
        });
        IDatabaseSettings settings = Settings(host);

        (settings.ScopePolicy, settings.WritePolicy).Should().Be(("scope", "write"));
        (settings.DefaultPageSize, settings.MaxPageSize, settings.MaxInlineValueBytes, settings.MaxSqlConsoleRows, settings.ExactCountThreshold)
            .Should().Be((10, 20, 30, 40, 50L));
        settings.QueryTimeout.Should().Be(TimeSpan.FromSeconds(7));
    }

    [Fact]
    public void It_reads_its_options_again_every_time()
    {
        using ServiceProvider host = SqliteHost.Build();
        IDatabaseSettings settings = Settings(host);

        settings.ReadOnly.Should().BeFalse();
        host.GetRequiredService<Microsoft.Extensions.Options.IOptions<SqliteOptions>>().Value.ReadOnly = true;
        settings.ReadOnly.Should().BeTrue("a write onto the options after the container is built is seen, as MapDataStudio's is");
    }

    [Fact]
    public void The_source_picker_says_source_only_where_a_host_named_one()
    {
        using (ServiceProvider none = SqliteHost.Build())
        {
            Settings(none).SourceLabel.Should().BeNull();
        }

        using ServiceProvider named = SqliteHost.Build(o => o.AddDataSource("one", _ => throw new InvalidOperationException("not called")));
        Settings(named).SourceLabel.Should().Be("Source");
    }

    [Fact]
    public void The_shells_members_are_the_shells()
    {
        using ServiceProvider host = SqliteHost.Build(shell: o =>
        {
            o.Title = "Admin";
            o.AuthorizationPolicy = "admins";
        });
        IDatabaseSettings settings = Settings(host);

        settings.Title.Should().Be("Admin");
        settings.AuthorizationPolicy.Should().Be("admins");
        settings.ProductName.Should().NotBeNullOrWhiteSpace();
    }
}
