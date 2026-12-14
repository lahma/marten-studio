using System.Diagnostics.Metrics;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Marten;

using Npgsql;

using DataStudio.Postgres;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Connection;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Health;

namespace DataStudio.Marten.Tests.Health;

/// <summary>
/// 1.1-NP2: the six connection-settings checks (C16, C17, C18, S11, S12, S13) as both studios carry them - registered with the
/// area, tier, gate, variants and source kinds the design fixes; accepted by a host in either studio like any check; and muted by
/// keys that are pinned, because a key that moves loses every browser's mute of it.
/// </summary>
public class ConnectionChecksSeamTests
{
    private static readonly (string Code, HealthArea Area, string[] Variants)[] Checks =
    [
        ("C16", HealthArea.Connections, ["idle-session-timeout", "proxy-idle-timeout"]),
        ("C17", HealthArea.Connections, []),
        ("C18", HealthArea.Connections, []),
        ("S11", HealthArea.Server, ["prefer", "require"]),
        ("S12", HealthArea.Server, ["persist-security-info", "ssl-password", "pgpassword-env"]),
        ("S13", HealthArea.Server, ["log-parameters", "include-error-detail", "include-failed-batched-command"]),
    ];

    [Fact]
    public void Each_check_is_registered_in_both_studios_at_the_database_gate_in_the_regular_sweep_with_its_variants()
    {
        foreach (HealthCheckRegistry registry in (HealthCheckRegistry[]) [StudioHealthChecks.Registry, new(DataStudio.Postgres.Services.Postgres.PostgresDescriptor.Instance)])
        {
            foreach ((string code, HealthArea area, string[] variants) in Checks)
            {
                HealthCheckDescriptor? found = registry.Find(code);
                found.Should().NotBeNull(code + " is registered");
                HealthCheckDescriptor check = found!;

                check.Info.Area.Should().Be(area);
                check.Info.Gate.Should().Be(HealthGate.Database, code + " reads whole-database numbers");
                check.Info.Tier.Should().Be(HealthCostTier.Catalog);
                check.Info.Variants.Should().Equal(variants);
                check.RunsAgainst(StudioSourceKind.DataSource).Should().BeTrue(code + " runs on a plain data source");
            }
        }
    }

    [Fact]
    public void A_host_accepts_each_check_in_Marten_Studio_and_in_Postgres_Studio()
    {
        ServiceCollection marten = new();
        marten.AddDataStudio().AddMarten(options =>
        {
            foreach ((string code, _, _) in Checks)
            {
                options.AcceptedChecks[code] = "judged elsewhere";
            }
        });

        using ServiceProvider martenProvider = marten.BuildServiceProvider();
        martenProvider.GetRequiredService<IOptions<MartenOptions>>().Value.AcceptedChecks.Keys.Should().BeEquivalentTo(Checks.Select(static x => x.Code));

        ServiceCollection postgres = new();
        postgres.AddDataStudio().AddPostgres(options =>
        {
            foreach ((string code, _, _) in Checks)
            {
                options.AcceptedChecks[code] = "judged elsewhere";
            }
        });

        using ServiceProvider postgresProvider = postgres.BuildServiceProvider();
        postgresProvider.GetRequiredService<IOptions<PostgresOptions>>().Value.AcceptedChecks.Keys.Should().BeEquivalentTo(Checks.Select(static x => x.Code));
    }

    [Theory]
    [InlineData("C16", "idle-session-timeout", "default|db|C16|idle-session-timeout")]
    [InlineData("C16", "proxy-idle-timeout", "default|db|C16|proxy-idle-timeout")]
    [InlineData("C17", null, "default|db|C17")]
    [InlineData("C18", null, "default|db|C18")]
    [InlineData("S11", "prefer", "default|db|S11|prefer")]
    [InlineData("S11", "require", "default|db|S11|require")]
    [InlineData("S12", "persist-security-info", "default|db|S12|persist-security-info")]
    [InlineData("S12", "ssl-password", "default|db|S12|ssl-password")]
    [InlineData("S12", "pgpassword-env", "default|db|S12|pgpassword-env")]
    [InlineData("S13", "log-parameters", "default|db|S13|log-parameters")]
    [InlineData("S13", "include-error-detail", "default|db|S13|include-error-detail")]
    [InlineData("S13", "include-failed-batched-command", "default|db|S13|include-failed-batched-command")]
    public void The_mute_key_of_each_finding_is_pinned(string code, string? variant, string muteKey)
    {
        HealthFinding finding = new()
        {
            Code = code,
            Variant = variant,
            Severity = HealthSeverity.Info,
            Title = "A finding",
            WhyItMatters = "Because.",
        };

        HealthService.MuteKeyOf("default", "db", finding).Should().Be(muteKey);
    }

    /// <summary>
    /// Issue #209: the engine asks the host's <see cref="IPostgresPoolIdentitySource" /> under <c>AddMarten()</c> as under
    /// <c>AddPostgres()</c>: a named pool the Marten store never held is identified through it and counted by C18, and
    /// <c>MartenOptions</c> gained no member for it.
    /// </summary>
    [Fact]
    public async Task A_named_pool_known_only_through_an_identity_source_is_counted_under_AddMarten()
    {
        const string Own = "Host=127.0.0.1;Port=1;Database=orders;Username=app;Timeout=1";

        await using NpgsqlDataSource swept = new NpgsqlDataSourceBuilder(Own).Build();
        await using NpgsqlDataSource scheduler = new NpgsqlDataSourceBuilder(Own + ";Application Name=scheduler") { Name = "scheduler-pool" }.Build();

        string meterName = "DataStudio.Marten.Tests.Identity." + Guid.NewGuid().ToString("N");
        using Meter meter = new(meterName);
        NpgsqlPoolInstruments names = NpgsqlPoolInstruments.UpToNpgsql9;
        string[] reported = [NamedPoolIdentities.NameOf(swept)!, "scheduler-pool"];
        meter.CreateObservableUpDownCounter(names.Usage, () => reported.SelectMany(pool => new[]
        {
            new Measurement<int>(0, new KeyValuePair<string, object?>(names.PoolNameTag, pool), new KeyValuePair<string, object?>(names.StateTag, "idle")),
            new Measurement<int>(0, new KeyValuePair<string, object?>(names.PoolNameTag, pool), new KeyValuePair<string, object?>(names.StateTag, "used")),
        }));
        meter.CreateObservableUpDownCounter(names.Max, () => reported.Select(pool => new Measurement<int>(100, new KeyValuePair<string, object?>(names.PoolNameTag, pool))));

        ServiceCollection collection = new();
        collection.AddLogging();
        collection.AddMarten(options =>
        {
            options.Connection("Host=marten-209.invalid;Port=5432;Database=np209;Username=svc");
            options.DatabaseSchemaName = "np209_unit";
        });
        collection.AddSingleton(new SessionPoolObserver(meterName));
        collection.AddSingleton<IPostgresPoolIdentitySource>(new HeldSources(scheduler));
        collection.AddDataStudio().AddMarten();

        await using ServiceProvider root = collection.BuildServiceProvider();

        StudioSourceRegistration registration = new("default", "Default", StudioSourceKind.DataSource);
        ResolvedSource resolved = new(new StudioScope("default", "default", null), registration, new DataSourceOnly(swept));

        ConnectionFacts facts = await root.GetRequiredService<IConnectionFactsSource>().GetAsync(resolved, TestContext.Current.CancellationToken);

        facts.Siblings.Should().Be(new ConnectionPoolSiblings(2, 200, 0), "the named pool is identified through the host's identity source, which the Marten store never held");
    }

    private sealed class HeldSources(params NpgsqlDataSource[] dataSources) : IPostgresPoolIdentitySource
    {
        public IEnumerable<NpgsqlDataSource> GetDataSources() => dataSources;
    }

    private sealed class DataSourceOnly(NpgsqlDataSource dataSource) : IStudioDatabase
    {
        public string Identity => "default";

        public string Name => "orders";

        public string Server => "127.0.0.1:1";

        public System.Data.Common.DbDataSource? DataSource => dataSource;

        public System.Data.Common.DbConnection CreateConnection(StudioConnectionUsage usage) => dataSource.CreateConnection();
    }
}
