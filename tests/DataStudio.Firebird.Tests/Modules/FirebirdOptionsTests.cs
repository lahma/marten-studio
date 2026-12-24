using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services.Settings;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Tests.Support;

namespace DataStudio.Firebird.Tests.Modules;

/// <summary>The options' defaults, their validation - the bounds every database module shares, in the module's own names, and the source names - and what the settings offer.</summary>
public class FirebirdOptionsTests
{
    private static FirebirdOptions Resolve(Action<FirebirdOptions> configure)
    {
        using ServiceProvider provider = FirebirdHost.Build(configure);
        return provider.GetRequiredService<IOptions<FirebirdOptions>>().Value;
    }

    private static Action ResolveAction(Action<FirebirdOptions> configure) => () => Resolve(configure);

    [Fact]
    public void The_defaults_are_a_read_only_browser_with_every_capability_off()
    {
        FirebirdOptions options = new();

        options.SourceAuthorizationPolicy.Should().BeNull();
        options.WriteAuthorizationPolicy.Should().BeNull();
        options.ConsoleDataSource.Should().BeNull();
        options.ReadOnly.Should().BeFalse();
        options.Capabilities.RunSql.Should().BeFalse();
        options.Capabilities.BrowseDatabase.Should().BeFalse();
        options.Capabilities.ViewDefinitions.Should().BeFalse();
        options.Capabilities.ViewDatabaseActivity.Should().BeFalse();
        options.DefaultPageSize.Should().Be(50);
        options.MaxPageSize.Should().Be(500);
        options.QueryTimeout.Should().Be(TimeSpan.FromSeconds(30));
        options.MaxSqlConsoleRows.Should().Be(500);
        options.IncludeDefaultDataSource.Should().BeTrue();
    }

    [Fact]
    public void All_turns_every_capability_on_and_returns_a_new_instance()
    {
        FirebirdCapabilities all = FirebirdCapabilities.All();

        all.RunSql.Should().BeTrue();
        all.BrowseDatabase.Should().BeTrue();
        all.ViewDefinitions.Should().BeTrue();
        all.ViewDatabaseActivity.Should().BeTrue();
        FirebirdCapabilities.All().Should().NotBeSameAs(all);
    }

    [Fact]
    public void No_json_expression_is_offered_since_firebird_has_none()
    {
        using ServiceProvider provider = FirebirdHost.Build();

        provider.GetRequiredService<IDatabaseSettings>().JsonCopyDialect.Should().Be(JsonCopyDialect.None);
    }

    [Fact]
    public void The_one_pseudo_schema_is_the_only_one()
    {
        using ServiceProvider provider = FirebirdHost.Build();

        provider.GetRequiredService<IDatabaseSettings>().BrowsableSchemas.Should().Equal(FirebirdSettings.Schema);
    }

    [Theory]
    [InlineData(0, 500, "*FirebirdOptions.DefaultPageSize must be between 1 and MaxPageSize*")]
    [InlineData(50, 5001, "*FirebirdOptions.MaxPageSize must be between 1 and 5000*")]
    public void Page_sizes_are_bounded(int defaultSize, int maxSize, string message) =>
        ResolveAction(o =>
        {
            o.DefaultPageSize = defaultSize;
            o.MaxPageSize = maxSize;
        }).Should().Throw<OptionsValidationException>().WithMessage(message);

    [Theory]
    [InlineData(999)]
    [InlineData(601_000)]
    public void The_query_timeout_is_between_one_second_and_ten_minutes(int milliseconds) =>
        ResolveAction(o => o.QueryTimeout = TimeSpan.FromMilliseconds(milliseconds))
            .Should().Throw<OptionsValidationException>().WithMessage("*FirebirdOptions.QueryTimeout must be between one second and ten minutes*");

    [Theory]
    [InlineData("a b")]
    [InlineData("-a")]
    [InlineData("")]
    public void A_source_name_is_a_key(string name)
    {
        FluentActions.Invoking(() => Resolve(o => o.AddDataSource(name, static _ => new OtherDataSource())))
            .Should().Throw<Exception>();
    }

    [Fact]
    public void A_source_cannot_be_named_default_or_twice()
    {
        ResolveAction(o => o.AddDataSource("Default", static _ => new OtherDataSource()))
            .Should().Throw<OptionsValidationException>().WithMessage("*cannot name a source 'default'*");

        ResolveAction(o =>
        {
            o.AddDataSource("a", static _ => new OtherDataSource());
            o.AddDatabaseSource("A", static _ => throw new InvalidOperationException("not called"));
        }).Should().Throw<OptionsValidationException>().WithMessage("*must be unique*");
    }
}
