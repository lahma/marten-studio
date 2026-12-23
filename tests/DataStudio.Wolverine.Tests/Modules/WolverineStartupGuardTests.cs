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

    /// <summary>The module takes one write hook (#313) and one replay confirmation (#314): a second is refused at start, counted in the registrations, so none of the host's is constructed.</summary>
    [Theory]
    [InlineData(typeof(IWolverineWriteHook))]
    [InlineData(typeof(IWolverineReplayConfirmation))]
    public async Task A_second_write_hook_or_confirmation_does_not_start_and_one_does(Type service)
    {
        using ServiceProvider one = WithSeams(service, 1);
        await FluentActions.Awaiting(() => Start(one)).Should().NotThrowAsync();

        using ServiceProvider two = WithSeams(service, 2);
        (await FluentActions.Awaiting(() => Start(two)).Should().ThrowAsync<InvalidOperationException>()).Which.Message
            .Should().Be($"More than one {service.Name} is registered. Data Studio's Wolverine module takes one: register one that does the work of both.");
    }

    private static ServiceProvider WithSeams(Type service, int count) => WolverineHost.Build(null, services =>
    {
        services.AddSingleton<IWolverineStoreParts>(new FakeStoreParts { State = WolverineHostState.NotStarted, Main = FakeMessageStore.Make("wolverinedb://postgresql/localhost/a/wolverine") });

        for (int i = 0; i < count; i++)
        {
            services.AddScoped(service, static _ => throw new InvalidOperationException("the guard constructs nothing of the host's"));
        }
    });

    [Fact]
    public async Task The_shells_read_only_switch_answers_it_as_well_and_the_guard_stops_nothing()
    {
        using ServiceProvider host = WithWolverine(static o => o.Capabilities = WolverineCapabilities.All());
        host.GetRequiredService<Microsoft.Extensions.Options.IOptions<DataStudioOptions>>().Value.ReadOnly = true;

        await FluentActions.Awaiting(() => Start(host)).Should().NotThrowAsync();
        await FluentActions.Awaiting(() => new WolverineStartupGuard(host).StopAsync(TestContext.Current.CancellationToken)).Should().NotThrowAsync();
    }
}
