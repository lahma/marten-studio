using DataStudio.Wolverine.Internal;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;


namespace DataStudio.Wolverine.Tests.Modules;

/// <summary>The startup guard (D5, D57): a host with the module and no Wolverine does not start, and neither does one that enabled a capability no policy answers.</summary>
public class WolverineStartupGuardTests
{
    private static Task Start(ServiceProvider host) => new WolverineStartupGuard(host).StartAsync(TestContext.Current.CancellationToken);

    /// <summary>A host that has a Wolverine: what the catalog's parts say is what the registrations say before the host has started, so a fake that says it started stands for it.</summary>
    private static ServiceProvider WithWolverine(Action<WolverineModuleOptions>? configure = null) =>
        WolverineHost.Build(configure, static services => services.AddSingleton<IWolverineStoreParts>(new FakeStoreParts { State = WolverineHostState.NotStarted, Main = FakeMessageStore.Make("wolverinedb://postgresql/localhost/a/wolverine") }));

    [Fact]
    public async Task A_host_with_no_Wolverine_does_not_start_and_is_told_what_to_call()
    {
        using ServiceProvider host = WolverineHost.Build();

        InvalidOperationException refusal = (await FluentActions.Awaiting(() => Start(host)).Should().ThrowAsync<InvalidOperationException>()).Which;

        refusal.Message.Should().Be("The Wolverine module needs Wolverine in the host: call UseWolverine() on the host builder or AddWolverine() on its services (package WolverineFx).");
    }

    [Fact]
    public async Task A_host_with_a_Wolverine_and_no_capability_starts()
    {
        using ServiceProvider host = WithWolverine();

        await FluentActions.Awaiting(() => Start(host)).Should().NotThrowAsync();
    }

    [Fact]
    public async Task A_capability_with_no_policy_does_not_start_and_the_refusal_names_both_policies_and_the_switches()
    {
        using ServiceProvider host = WithWolverine(static o => o.Capabilities = new WolverineCapabilities { ReplayDeadLetters = true });

        InvalidOperationException refusal = (await FluentActions.Awaiting(() => Start(host)).Should().ThrowAsync<InvalidOperationException>()).Which;

        refusal.Message.Should().Contain("ReplayDeadLetters enabled")
            .And.Contain("WolverineModuleOptions.StoreAuthorizationPolicy")
            .And.Contain("WolverineModuleOptions.WriteAuthorizationPolicy")
            .And.Contain("WolverineModuleOptions.ReadOnly")
            .And.Contain("DataStudioOptions.ReadOnly");
    }

    [Theory]
    [InlineData("store")]
    [InlineData("write")]
    [InlineData("module read-only")]
    public async Task A_capability_that_a_policy_or_a_master_switch_answers_starts(string answer)
    {
        using ServiceProvider host = WithWolverine(options =>
        {
            options.Capabilities = WolverineCapabilities.All();

            switch (answer)
            {
                case "store":
                    options.StoreAuthorizationPolicy = "stores";
                    break;
                case "write":
                    options.WriteAuthorizationPolicy = "writes";
                    break;
                default:
                    options.ReadOnly = true;
                    break;
            }
        });

        await FluentActions.Awaiting(() => Start(host)).Should().NotThrowAsync();
    }

    [Fact]
    public async Task The_shells_read_only_switch_answers_it_as_well_and_the_guard_stops_nothing()
    {
        using ServiceProvider host = WithWolverine(static o => o.Capabilities = WolverineCapabilities.All());
        host.GetRequiredService<Microsoft.Extensions.Options.IOptions<DataStudioOptions>>().Value.ReadOnly = true;

        await FluentActions.Awaiting(() => Start(host)).Should().NotThrowAsync();
        await FluentActions.Awaiting(() => new WolverineStartupGuard(host).StopAsync(TestContext.Current.CancellationToken)).Should().NotThrowAsync();
    }
}
