using DataStudio.Wolverine.Integration.Tests.Support;

using Microsoft.Extensions.Hosting;


namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>The startup guard (D5, D57) on a real host: a host with the module and no Wolverine does not start, and neither does one that enabled a capability no policy answers. Neither needs a database.</summary>
public class WolverineStartupGuardLiveTests
{
    [Fact]
    public async Task A_host_with_the_module_and_no_Wolverine_fails_to_start_with_the_sentence()
    {
        using IHost host = Host.CreateDefaultBuilder()
            .UseEnvironment(Environments.Production)
            .ConfigureServices(static services => LiveWolverine.RemoveTheShellsStartupGuard(services.AddDataStudio().AddWolverine().Services))
            .Build();

        InvalidOperationException failure = (await FluentActions.Awaiting(() => host.StartAsync(TestContext.Current.CancellationToken)).Should().ThrowAsync<InvalidOperationException>()).Which;

        failure.Message.Should().Be("The Wolverine module needs Wolverine in the host: call UseWolverine() on the host builder or AddWolverine() on its services (package WolverineFx).");
    }

    [Fact]
    public async Task A_host_with_a_capability_and_no_policy_fails_to_start()
    {
        InvalidOperationException failure = (await FluentActions.Awaiting(() => LiveWolverine.StartAsync(static _ => { }, static studio => studio.Capabilities = WolverineCapabilities.All())).Should().ThrowAsync<InvalidOperationException>()).Which;

        failure.Message.Should().Contain("WolverineModuleOptions.StoreAuthorizationPolicy").And.Contain("WolverineModuleOptions.WriteAuthorizationPolicy").And.Contain("ReplayDeadLetters, DiscardDeadLetters");
    }

    [Fact]
    public async Task A_host_with_a_capability_and_a_policy_starts_and_so_does_one_that_is_read_only()
    {
        using IHost answered = await LiveWolverine.StartAsync(static _ => { }, static studio =>
        {
            studio.Capabilities = WolverineCapabilities.All();
            studio.WriteAuthorizationPolicy = "writes";
        });
        using IHost readOnly = await LiveWolverine.StartAsync(static _ => { }, static studio =>
        {
            studio.Capabilities = WolverineCapabilities.All();
            studio.ReadOnly = true;
        });

        await answered.StopAsync(TestContext.Current.CancellationToken);
        await readOnly.StopAsync(TestContext.Current.CancellationToken);
    }
}
