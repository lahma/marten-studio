using System.Data.Common;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Tests.Sources;

/// <summary>
/// What the console's login does with the host's factory (D58), where no server is needed: only a singleton is taken from the container, as the registry takes one,
/// and nothing the application's code says reaches what the studio shows or keeps.
/// </summary>
public class FirebirdConsoleLoginTests
{
    private const string Connection = "DataSource=db.example;Database=/data/a.fdb;User=APP;Password=apppw";
    private const string Secret = "Password=hunter2";

    private static readonly FirebirdDatabase Database = new("a", Connection, null);

    [Theory]
    [InlineData(ServiceLifetime.Scoped)]
    [InlineData(ServiceLifetime.Transient)]
    public void A_data_source_the_container_does_not_register_as_a_singleton_is_refused_as_the_registry_refuses_it(ServiceLifetime lifetime)
    {
        IServiceCollection services = new ServiceCollection();
        services.Add(new ServiceDescriptor(typeof(DbDataSource), static _ => FirebirdClientFactory.Instance.CreateDataSource(Connection), lifetime));

        Action apply = () => Apply(services, static provider => provider.GetRequiredService<DbDataSource>());

        apply.Should().Throw<FirebirdConsoleLoginException>()
            .WithMessage(StudioSourceWords.SingletonRequired(nameof(DbDataSource), string.Empty, lifetime.ToString()));
    }

    [Fact]
    public void A_singleton_of_the_containers_is_taken()
    {
        ServiceCollection services = new();
        services.AddSingleton<DbDataSource>(static _ => FirebirdClientFactory.Instance.CreateDataSource(Connection.Replace("APP", "READER", StringComparison.Ordinal)));

        FirebirdDatabase own = Apply(services, static provider => provider.GetRequiredService<DbDataSource>());

        own.Settings.User.Should().Be("READER");
    }

    [Fact]
    public void Of_what_the_factory_throws_the_type_is_said_and_the_message_is_neither_shown_nor_kept() =>
        Refused(
            static _ => throw new InvalidOperationException("could not use " + Secret),
            FirebirdWords.ConsoleDataSourceFailed("System.InvalidOperationException"));

    [Fact]
    public void So_of_what_it_cancels_with() =>
        Refused(
            static _ => throw new OperationCanceledException("could not use " + Secret),
            FirebirdWords.ConsoleDataSourceFailed("System.OperationCanceledException"));

    [Fact]
    public void And_of_what_the_data_source_it_gave_throws() =>
        Refused(static _ => new ThrowingDataSource(), FirebirdWords.ConsoleDataSourceFailed("System.InvalidOperationException"));

    [Fact]
    public void A_factory_that_gives_none_is_said_to() => Refused(static _ => null!, FirebirdWords.ConsoleDataSourceNotBuilt);

    private static void Refused(Func<IServiceProvider, DbDataSource> factory, string expected)
    {
        Action apply = () => Apply(new ServiceCollection(), factory);

        FirebirdConsoleLoginException refusal = apply.Should().Throw<FirebirdConsoleLoginException>().Which;

        refusal.Message.Should().Be(expected);
        refusal.InnerException.Should().BeNull("whatever logs the refusal would log it with it");
        refusal.ToString().Should().NotContain("hunter2");
    }

    private static FirebirdDatabase Apply(IServiceCollection services, Func<IServiceProvider, DbDataSource> factory)
    {
        using ServiceProvider provider = services.BuildServiceProvider();
        FirebirdOptions options = new() { ConsoleDataSource = factory };

        return new FirebirdConsoleLogin(Options.Create(options), new FirebirdSourceRegistry(services, provider)).Apply(Database);
    }

    private sealed class ThrowingDataSource : DbDataSource
    {
        public override string ConnectionString => throw new InvalidOperationException("could not use " + Secret);

        protected override DbConnection CreateDbConnection() => throw new InvalidOperationException("could not use " + Secret);
    }
}
