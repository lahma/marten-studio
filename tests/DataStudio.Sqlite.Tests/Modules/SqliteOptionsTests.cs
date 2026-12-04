using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Modules;

/// <summary>
/// The options' defaults and their validation - the bounds every database module shares, in the module's own names, and the source names <c>AddDataSource</c> and
/// <c>AddDatabaseSource</c> may carry.
/// </summary>
public class SqliteOptionsTests
{
    private static SqliteOptions Resolve(Action<SqliteOptions> configure)
    {
        using ServiceProvider provider = SqliteHost.Build(configure);
        return provider.GetRequiredService<IOptions<SqliteOptions>>().Value;
    }

    private static Action ResolveAction(Action<SqliteOptions> configure) => () => Resolve(configure);

    [Fact]
    public void The_defaults_are_a_read_only_browser_with_every_capability_off()
    {
        SqliteOptions options = new();

        options.SourceAuthorizationPolicy.Should().BeNull();
        options.WriteAuthorizationPolicy.Should().BeNull();
        options.ReadOnly.Should().BeFalse();
        options.Capabilities.RunSql.Should().BeFalse();
        options.Capabilities.BrowseDatabase.Should().BeFalse();
        options.Capabilities.ViewDefinitions.Should().BeFalse();
        options.DefaultPageSize.Should().Be(50);
        options.MaxPageSize.Should().Be(500);
        options.QueryTimeout.Should().Be(TimeSpan.FromSeconds(30));
        options.MaxInlineValueBytes.Should().Be(512 * 1024);
        options.MaxSqlConsoleRows.Should().Be(500);
        options.ExactCountThreshold.Should().Be(100_000);
        options.IncludeDefaultDataSource.Should().BeTrue();
    }

    [Fact]
    public void All_turns_every_capability_on_and_returns_a_new_instance()
    {
        SqliteCapabilities all = SqliteCapabilities.All();

        all.RunSql.Should().BeTrue();
        all.BrowseDatabase.Should().BeTrue();
        all.ViewDefinitions.Should().BeTrue();
        SqliteCapabilities.All().Should().NotBeSameAs(all);
    }

    [Fact]
    public void A_configured_value_is_kept()
    {
        SqliteOptions options = Resolve(static o =>
        {
            o.ReadOnly = true;
            o.Capabilities = SqliteCapabilities.All();
            o.MaxPageSize = 1000;
            o.AddDataSource("one", _ => throw new InvalidOperationException("not called"));
        });

        options.ReadOnly.Should().BeTrue();
        options.Capabilities.RunSql.Should().BeTrue();
        options.MaxPageSize.Should().Be(1000);
    }

    [Fact]
    public void Options_bind_from_configuration()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DefaultPageSize"] = "20",
                ["Capabilities:RunSql"] = "true",
            })
            .Build();

        SqliteOptions options = Resolve(o => configuration.Bind(o));

        options.DefaultPageSize.Should().Be(20);
        options.Capabilities.RunSql.Should().BeTrue();
    }

    [Theory]
    [InlineData(0, 500, "*SqliteOptions.DefaultPageSize must be between 1 and MaxPageSize*")]
    [InlineData(501, 500, "*SqliteOptions.DefaultPageSize must be between 1 and MaxPageSize*")]
    [InlineData(50, 0, "*SqliteOptions.MaxPageSize must be between 1 and 5000: a larger page is a sequential scan rendered into a browser*")]
    [InlineData(50, 5001, "*SqliteOptions.MaxPageSize must be between 1 and 5000*")]
    public void Page_sizes_are_bounded(int defaultSize, int maxSize, string message)
    {
        ResolveAction(o =>
        {
            o.DefaultPageSize = defaultSize;
            o.MaxPageSize = maxSize;
        }).Should().Throw<OptionsValidationException>().WithMessage(message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(999)]
    [InlineData(601_000)]
    public void The_query_timeout_is_between_one_second_and_ten_minutes(int milliseconds)
    {
        ResolveAction(o => o.QueryTimeout = TimeSpan.FromMilliseconds(milliseconds))
            .Should().Throw<OptionsValidationException>().WithMessage("*SqliteOptions.QueryTimeout must be between one second and ten minutes*");
    }

    [Theory]
    [InlineData(1_000)]
    [InlineData(600_000)]
    public void The_query_timeouts_edges_are_accepted(int milliseconds)
    {
        Resolve(o => o.QueryTimeout = TimeSpan.FromMilliseconds(milliseconds)).QueryTimeout.Should().Be(TimeSpan.FromMilliseconds(milliseconds));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(64 * 1024 * 1024 + 1)]
    public void The_inline_cap_is_between_one_byte_and_64_MiB(int bytes)
    {
        ResolveAction(o => o.MaxInlineValueBytes = bytes)
            .Should().Throw<OptionsValidationException>().WithMessage("*SqliteOptions.MaxInlineValueBytes must be between 1 and 64 MiB*");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10_001)]
    public void The_consoles_rows_are_between_one_and_ten_thousand(int rows)
    {
        ResolveAction(o => o.MaxSqlConsoleRows = rows)
            .Should().Throw<OptionsValidationException>().WithMessage("*SqliteOptions.MaxSqlConsoleRows must be between 1 and 10000*");
    }

    [Fact]
    public void The_exact_count_threshold_is_never_negative()
    {
        ResolveAction(o => o.ExactCountThreshold = -1)
            .Should().Throw<OptionsValidationException>().WithMessage("*SqliteOptions.ExactCountThreshold cannot be negative*");
        Resolve(o => o.ExactCountThreshold = 0).ExactCountThreshold.Should().Be(0);
    }

    [Fact]
    public void The_capabilities_object_cannot_be_null()
    {
        ResolveAction(o => o.Capabilities = null!)
            .Should().Throw<OptionsValidationException>()
            .WithMessage("*SqliteOptions.Capabilities cannot be null: use new SqliteCapabilities() for none, or SqliteCapabilities.All()*");
    }

    [Theory]
    [InlineData("-leading")]
    [InlineData("has space")]
    [InlineData("has/slash")]
    [InlineData("has|pipe")]
    [InlineData("a-name-that-is-longer-than-sixty-four-characters-is-not-a-key-at-all-ok")]
    public void A_name_that_is_not_a_key_is_refused_at_startup(string name)
    {
        ResolveAction(o => o.AddDataSource(name, _ => throw new InvalidOperationException()))
            .Should().Throw<OptionsValidationException>().WithMessage("*SqliteOptions.AddDataSource and AddDatabaseSource names must each be a letter or digit followed by at most 63*");
    }

    [Fact]
    public void A_source_cannot_be_named_default()
    {
        ResolveAction(o => o.AddDatabaseSource("Default", _ => throw new InvalidOperationException()))
            .Should().Throw<OptionsValidationException>().WithMessage("*cannot name a source 'default'*unkeyed DbDataSource's*");
    }

    [Fact]
    public void Names_are_unique_ignoring_case_across_both_kinds_of_source()
    {
        ResolveAction(o =>
        {
            o.AddDataSource("tenants", _ => throw new InvalidOperationException());
            o.AddDatabaseSource("TENANTS", _ => throw new InvalidOperationException());
        }).Should().Throw<OptionsValidationException>().WithMessage("*must be unique, ignoring case, across both*");
    }

    [Fact]
    public void The_failures_are_listed_in_registration_order()
    {
        ResolveAction(o =>
        {
            o.DefaultPageSize = 0;
            o.ExactCountThreshold = -1;
            o.Capabilities = null!;
            o.AddDataSource("-bad", _ => throw new InvalidOperationException());
        }).Should().Throw<OptionsValidationException>().Which.Failures.Select(static x => x[..x.IndexOf(' ', StringComparison.Ordinal)]).Should().Equal(
            "SqliteOptions.DefaultPageSize",
            "SqliteOptions.ExactCountThreshold",
            "SqliteOptions.Capabilities",
            "SqliteOptions.AddDataSource");
    }

    [Fact]
    public void A_source_with_a_null_name_or_factory_is_refused_at_the_call()
    {
        SqliteOptions options = new();

        FluentActions.Invoking(() => options.AddDataSource(" ", _ => throw new InvalidOperationException())).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => options.AddDataSource("a", null!)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => options.AddDatabaseSource("a", null!)).Should().Throw<ArgumentNullException>();
    }
}
