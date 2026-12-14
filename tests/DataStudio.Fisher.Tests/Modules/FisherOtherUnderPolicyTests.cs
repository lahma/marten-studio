using Fisher;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Support;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// Task x8k4 on a Fisher store: under a store policy the tenant box's "Other…" takes a typed id whatever the store listed, and the Fisher
/// provider's own check refuses it at resolution - on a file that lists no tenant, and on a file nothing has created, which is never opened.
/// </summary>
public class FisherOtherUnderPolicyTests
{
    private const string Typed = "typed-tenant";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>One file of conjoined documents and a store policy that admits every scope: only the source can refuse.</summary>
    private static ServiceProvider UnderPolicy(TempFiles files) => FisherHost.Build(
        options => options.StoreAuthorizationPolicy = "admit-all",
        services =>
        {
            services.AddAuthorizationBuilder().AddPolicy("admit-all", static policy => policy.RequireAssertion(static _ => true));
            services.AddFisher(options =>
            {
                options.Connection(files.ConnectionStringFor("main.db"));
                options.Schema.For<Sighting>().MultiTenanted();
            });
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_typed_tenant_of_a_file_with_no_listed_tenant_is_taken_by_the_state_and_refused_at_resolution(bool fileExists)
    {
        using TempFiles files = new();
        using ServiceProvider host = UnderPolicy(files);
        if (fileExists)
        {
            await host.GetRequiredService<IDocumentStore>().ApplyAllConfiguredChangesToDatabaseAsync(Ct);
        }

        using IServiceScope circuit = host.CreateScope();
        IServiceProvider services = circuit.ServiceProvider;
        string[] before = files.Entries();

        var state = services.GetRequiredService<StudioState>();
        await state.EnsureInitializedAsync(Ct);
        state.ShowTenantSelector.Should().BeTrue("the file holds conjoined documents");
        state.AvailableTenants.Ids.Should().BeEmpty();
        state.AvailableTenants.IsTruncated.Should().BeTrue("under a policy an empty list is not claimed to be the whole truth");
        state.AvailableTenants.Source.Should().Be(fileExists ? TenantListSource.Queried : TenantListSource.Unavailable);

        await state.SetScopeAsync("default", "main.db", Typed, Ct);
        state.ActiveScope.Should().Be(new StudioScope("default", "main.db", Typed), "the state takes what is typed");

        KeyNotFoundException refusal = (await FluentActions
            .Awaiting(async () => await services.GetRequiredService<StudioSourceResolver>().ResolveAsync(state.ActiveScope!, null, Ct))
            .Should().ThrowAsync<KeyNotFoundException>("the source refuses what it does not answer for")).Which;

        refusal.Message.Should().Be(fileExists
            ? FisherWords.NotATenant(Typed, "main.db", "default")
            : FisherWords.DatabaseNotCreated("main.db", "main.db", "default"));

        files.Entries().Should().Equal(before, "a refusal opens and creates nothing");
    }
}
