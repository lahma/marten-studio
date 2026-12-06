using System.Text.Json;

using Fisher;

using JasperFx.Events.Daemon;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Configuration;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Services.Configuration;

using Counter = DataStudio.Fisher.Tests.Sql.Counter;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>The Configuration page's read-only dump over real Fisher stores: what the host configured with the member behind each value, and never a connection string or a path.</summary>
public class FisherConfigurationServiceTests
{
    private const string Secret = "hunter2-not-for-display";

    private static readonly StudioScope Scope = new("default", "store.db", null);

    private static ServiceProvider Host(string file, bool tenanted, Action<FisherOptions>? options = null, Action<IServiceCollection>? register = null, bool secret = false) =>
        FisherHost.Build(options, services =>
        {
            register?.Invoke(services);
            services.AddFisher(o =>
            {
                FisherStoreFile.Configure(o, file, tenanted);

                if (secret)
                {
                    o.Connection(UnpooledSqlite.For(file) + ";Password=" + Secret);
                }
            });
        });

    private static async Task<StudioConfiguration> DescribeAsync(ServiceProvider host, StudioScope? scope = null)
    {
        using IServiceScope serviceScope = host.CreateScope();

        return await serviceScope.ServiceProvider.GetRequiredService<IConfigurationService>().DescribeAsync(scope ?? Scope, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_store_card_says_what_the_host_configured_with_the_member_that_configured_it()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath, tenanted: false);
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        StudioConfiguration configuration = await DescribeAsync(host);

        configuration.Store.StoreKey.Should().Be("default");
        configuration.Store.Values.Should().Contain(static x => x.Name == "Table schema name" && x.Member == "StoreOptions.DatabaseSchemaName");
        configuration.Store.Values.Single(static x => x.Name == "Tenancy").Value.Should().Be(FisherWords.TenancySingle);
        configuration.Store.Connections.Should().Contain(static x => x.Name == "Command timeout" && x.Member == "StoreOptions.CommandTimeout" && x.Note == FisherWords.CommandTimeoutNote);
        configuration.ServerVersion.Should().MatchRegex(@"^\d+\.\d+");
        configuration.Runtime.Select(static x => x.Name).Should().Equal("Fisher", "JasperFx", "JasperFx.Events", "Weasel.Sqlite");
        configuration.Runtime.Should().OnlyContain(static x => x.Version != null, "the informational versions of the loaded assemblies are read");
        configuration.Events.Values.Should().Contain(static x => x.Name == "Stream identity" && x.Value == "AsGuid" && x.Member == "StoreOptions.Events.StreamIdentity");
        configuration.Events.Metadata.Should().HaveCount(4);
        configuration.Events.Daemon.Should().Contain(static x => x.Name == "Async mode");
        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    /// <summary>UI-4 D5: the card counts the projections the Projections page lists, and names the mode the application registered rather than the settings' default.</summary>
    [Theory]
    [InlineData(true, "Solo")]
    [InlineData(false, "Disabled")]
    public async Task The_event_store_card_counts_the_registered_projections_and_names_the_daemon_the_application_registered(bool daemon, string mode)
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon);

        StudioConfiguration configuration = await DescribeAsync(host);

        configuration.Events.ProjectionCount.Should().Be(1, "Booking is the one projection the file's store registers, as the Projections page lists it");
        configuration.Events.Daemon.Single(static x => x.Name == "Async mode").Value.Should().Be(mode);
        configuration.Events.Daemon.Single(static x => x.Name == "Slow polling time").Member.Should().Be("StoreOptions.Projections.SlowPollingTime");
    }

    [Fact]
    public async Task Each_document_type_is_a_card_with_its_options_its_duplicated_fields_its_metadata_and_its_indexes()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath, tenanted: false);

        StudioConfiguration configuration = await DescribeAsync(host);

        configuration.DocumentTypes.Select(static x => x.Alias).Should().Equal(configuration.DocumentTypes.Select(static x => x.Alias).Order(StringComparer.OrdinalIgnoreCase), "ordered by alias");

        DocumentTypeConfiguration customer = configuration.DocumentTypes.Single(static x => x.TypeName == nameof(Customer));
        customer.Table.Should().Be("fi_doc_customer");
        customer.Values.Single(static x => x.Name == "Delete style").Value.Should().Be("SoftDelete");
        customer.Values.Single(static x => x.Name == "Identity").Value.Should().Be("Guid");
        customer.DuplicatedFields.Should().ContainSingle().Which.Column.Should().Be("name");
        customer.MetadataColumns.Should().Contain(["created_at", "last_modified_by"]);

        configuration.DocumentTypes.Single(static x => x.TypeName == nameof(Part)).Values.Single(static x => x.Name == "Optimistic concurrency").Value.Should().Be("yes");
        configuration.DocumentTypes.Single(static x => x.TypeName == nameof(Animal)).Values.Should().Contain(static x => x.Name == "Hierarchy");
        configuration.DocumentTypes.Single(static x => x.TypeName == nameof(Counter)).Values.Single(static x => x.Name == "Identity").Value.Should().Be("Int32");
        customer.Indexes.Should().OnlyContain(static x => x.Name.Length > 0 && x.Definition.Length > 0);
    }

    [Fact]
    public async Task A_conjoined_store_says_which_collections_are_tenanted()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath, tenanted: true);

        StudioConfiguration configuration = await DescribeAsync(host);

        configuration.DocumentTypes.Single(static x => x.TypeName == nameof(Invoice)).Values.Single(static x => x.Name == "Tenancy").Value.Should().Be("Conjoined");
        configuration.DocumentTypes.Single(static x => x.TypeName == nameof(Part)).Values.Single(static x => x.Name == "Tenancy").Value.Should().Be("Single");
        configuration.Events.Values.Single(static x => x.Name == "Tenancy").Value.Should().Be("Conjoined");
        configuration.Store.Values.Single(static x => x.Name == "Table schema name").Value.Should().Be("app");
    }

    [Fact]
    public async Task No_value_of_the_page_carries_a_connection_string_or_a_path()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath, tenanted: false, secret: true);

        StudioConfiguration configuration = await DescribeAsync(host);
        // The string values themselves, not their JSON text: JSON escapes a backslash, so on Windows a path would never be found in it.
        List<string> values = [];
        StringsOf(configuration, values);

        // The walk finds a path where there is one, so that finding none means something.
        List<string> probe = [];
        StringsOf(new ConfiguredDatabase("x", "SQLite", file.Folder, null, file.FilePath, "main", []), probe);
        probe.Should().Contain(file.FilePath).And.Contain(file.Folder);
        values.Should().Contain("store.db", "the walk reaches the database's own fields");

        values.Should().NotContain(static x => x.Contains(Secret, StringComparison.Ordinal))
            .And.NotContain(static x => x.Contains("Password", StringComparison.OrdinalIgnoreCase))
            .And.NotContain(static x => x.Contains("Data Source", StringComparison.OrdinalIgnoreCase))
            .And.NotContain(x => x.Contains(file.FilePath, StringComparison.OrdinalIgnoreCase))
            .And.NotContain(x => x.Contains(file.Folder, StringComparison.OrdinalIgnoreCase));
        ConfiguredDatabase database = configuration.Store.Databases.Should().ContainSingle().Subject;
        database.Engine.Should().Be("SQLite");
        database.DatabaseName.Should().Be("store.db");
        database.Server.Should().BeNull("a file is on no server, and its folder is not shown as one");
        database.Port.Should().BeNull();
    }

    /// <summary>Every string reachable through the public properties and the collections of a model, however deep.</summary>
    private static void StringsOf(object? value, List<string> into)
    {
        switch (value)
        {
            case null:
                return;
            case string text:
                into.Add(text);
                return;
            case System.Collections.IEnumerable items:
                foreach (object? item in items)
                {
                    StringsOf(item, into);
                }

                return;
        }

        Type type = value.GetType();

        if (type.IsPrimitive || type.IsEnum || type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true)
        {
            return;
        }

        foreach (System.Reflection.PropertyInfo property in type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).Where(static x => x.GetIndexParameters().Length == 0))
        {
            StringsOf(property.GetValue(value), into);
        }
    }

    [Fact]
    public async Task A_policy_that_refuses_a_file_leaves_it_out_and_a_refused_scope_throws_as_it_does_everywhere()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(
            file.FilePath,
            tenanted: false,
            options => options.StoreAuthorizationPolicy = "no",
            static services => services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false)));
        using IServiceScope scope = host.CreateScope();

        await FluentActions.Awaiting(() => scope.ServiceProvider.GetRequiredService<IConfigurationService>().DescribeAsync(Scope, TestContext.Current.CancellationToken))
            .Should().ThrowAsync<StudioNotAuthorizedException>();
    }

    [Fact]
    public async Task A_file_that_was_never_created_is_refused_as_the_scope_resolver_always_refuses_it_and_nothing_is_made()
    {
        using TempFiles files = new();
        using ServiceProvider host = FisherHost.Build(register: services => services.AddFisher(o => o.Connection(files.ConnectionStringFor("later.db"))));
        string[] before = files.Entries();
        using IServiceScope scope = host.CreateScope();

        await FluentActions.Awaiting(() => scope.ServiceProvider.GetRequiredService<IConfigurationService>().DescribeAsync(new StudioScope("default", "later.db", null), TestContext.Current.CancellationToken))
            .Should().ThrowAsync<KeyNotFoundException>();

        files.Entries().Should().Equal(before);
    }

    [Fact]
    public void The_describer_is_pure_over_a_store_that_was_never_opened_and_a_database_is_five_safe_fields()
    {
        using TempFiles files = new();
        using DocumentStore store = DocumentStore.For(o =>
        {
            o.Connection(files.ConnectionStringFor("never.db") + ";Password=" + Secret);
            o.Schema.For<Customer>().SoftDeleted();
        });

        StoreConfiguration card = FisherConfigurationDescriber.DescribeStore("default", "Default", store, [], null);
        IReadOnlyList<DocumentTypeConfiguration> types = FisherConfigurationDescriber.DescribeDocumentTypes(store);
        FisherFile described = new("never.db", files.ConnectionStringFor("never.db") + ";Password=" + Secret, [], isShared: false, isDisabled: false, tenantListComplete: true);

        JsonSerializer.Serialize(new object[] { card, types, FisherConfigurationDescriber.DescribeEvents(store, DaemonMode.Disabled), FisherConfigurationDescriber.DescribeDatabase(described) })
            .Should().NotContain(Secret).And.NotContain(files.Path);
        types.Should().ContainSingle().Which.Table.Should().Be("fi_doc_customer");
        files.Entries().Should().BeEmpty("describing opens nothing");
    }
}
