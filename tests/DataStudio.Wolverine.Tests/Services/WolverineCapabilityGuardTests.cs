using DataStudio.Services;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>The capability guard (D4, hard rule 5), the audit log and the audit gate (D34, D57): a capability is on only when no master switch is, and the entries of the module are shown to a visitor who may make the read.</summary>
public class WolverineCapabilityGuardTests
{
    private const string A = "wolverinedb://postgresql/localhost/a/wolverine";

    private static WolverineCapabilityGuard Guard(WolverineModuleOptions options, FakeShellSettings? settings = null) =>
        new(Options.Create(options), settings ?? new FakeShellSettings());

    [Fact]
    public void Every_capability_is_off_by_default_and_the_guard_refuses_each_in_words_that_name_no_option_and_logs_the_option()
    {
        WolverineCapabilityGuard guard = Guard(new WolverineModuleOptions());

        guard.Configured.Should().BeEmpty();
        guard.ReadOnly.Should().BeFalse();

        WolverineCapabilityDeniedException replay = FluentActions.Invoking(() => guard.Require(WolverineCapability.ReplayDeadLetters)).Should().Throw<WolverineCapabilityDeniedException>().Which;
        WolverineCapabilityDeniedException discard = FluentActions.Invoking(() => guard.Require(WolverineCapability.DiscardDeadLetters)).Should().Throw<WolverineCapabilityDeniedException>().Which;

        replay.Reason.Should().Be(CapabilityDenialReason.Disabled);
        replay.VisitorText.Should().Be("Replaying dead letters is not available here.", "the service's refusal is reached without its control: it names no option (D4, #74, #88)");
        replay.Message.Should().Contain("WolverineModuleOptions.Capabilities.ReplayDeadLetters is false");
        discard.VisitorText.Should().Be("Discarding dead letters is not available here.");
        replay.VisitorText.Should().NotContain("WolverineModuleOptions");
        WolverineCapabilityGuard.OptionFor(WolverineCapability.ReplayDeadLetters).Should().Be("WolverineModuleOptions.Capabilities.ReplayDeadLetters", "the option's name is the disabled control's hint's");
        discard.CapabilityOption.Should().Be("WolverineModuleOptions.Capabilities.DiscardDeadLetters");
    }

    [Fact]
    public void A_capability_the_host_switched_on_passes_and_the_other_stays_off()
    {
        WolverineCapabilityGuard guard = Guard(new WolverineModuleOptions { Capabilities = new WolverineCapabilities { ReplayDeadLetters = true } });

        FluentActions.Invoking(() => guard.Require(WolverineCapability.ReplayDeadLetters)).Should().NotThrow();
        FluentActions.Invoking(() => guard.Require(WolverineCapability.DiscardDeadLetters)).Should().Throw<WolverineCapabilityDeniedException>();
        guard.Configured.Should().Equal(WolverineCapability.ReplayDeadLetters);
        guard.IsEnabled(WolverineCapability.ReplayDeadLetters).Should().BeTrue();
        guard.IsEnabled(WolverineCapability.DiscardDeadLetters).Should().BeFalse();
    }

    [Fact]
    public void The_shells_master_switch_and_the_modules_own_each_turn_every_capability_off_and_say_which()
    {
        WolverineModuleOptions all = new() { Capabilities = WolverineCapabilities.All() };

        FluentActions.Invoking(() => Guard(all, new FakeShellSettings { ReadOnly = true }).Require(WolverineCapability.ReplayDeadLetters))
            .Should().Throw<WolverineCapabilityDeniedException>().Which.Message.Should().Contain("DataStudioOptions.ReadOnly is true");

        all.ReadOnly = true;
        WolverineCapabilityGuard moduleReadOnly = Guard(all);

        FluentActions.Invoking(() => moduleReadOnly.Require(WolverineCapability.DiscardDeadLetters))
            .Should().Throw<WolverineCapabilityDeniedException>().Which.Should().Match<WolverineCapabilityDeniedException>(static x => x.Reason == CapabilityDenialReason.ReadOnly && x.Message.Contains("WolverineModuleOptions.ReadOnly is true", StringComparison.Ordinal));
        moduleReadOnly.IsEnabled(WolverineCapability.DiscardDeadLetters).Should().BeFalse();
        moduleReadOnly.Configured.Should().HaveCount(2, "configured is what the host switched on, without the master switches");
    }

    [Fact]
    public async Task The_audit_log_records_under_the_modules_scope_with_the_store_and_tenant_and_bounds_the_target()
    {
        using WolverineShellContext context = new(new FakeStoreParts());
        WolverineActionLog log = context.Services.GetRequiredService<WolverineActionLog>();

        log.Record(A, "red", "ReplayDeadLetters", new string('x', 500), StudioActionOutcome.Succeeded, "done", WolverineCapability.ReplayDeadLetters);

        StudioActionLogEntry entry = context.Services.GetRequiredService<StudioActionLogService>().GetLatest().Should().ContainSingle().Which;

        entry.Scope.Kind.Should().Be("wolverine");
        entry.Scope.Value.Should().Be(new WolverineAuditScope(A, "red"));
        entry.Scope.Title.Should().Be("a/wolverine / red");
        entry.Target.Length.Should().Be(WolverineActionLog.MaxTargetLength + 1);
        entry.Capability.Should().Be("ReplayDeadLetters");
        entry.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        await Task.CompletedTask;
    }

    private static async Task<bool> VisibleAsync(WolverineShellContext context, string? capability, string? tenant)
    {
        WolverineActionLog log = context.Services.GetRequiredService<WolverineActionLog>();
        log.Record(A, tenant, "Action", "target", StudioActionOutcome.Failed, capability: capability is null ? null : Enum.Parse<WolverineCapability>(capability));

        List<StudioActionLogEntry> visible = await context.Services.GetRequiredService<StudioActivity>().GetVisibleAsync(cancellationToken: TestContext.Current.CancellationToken);

        return visible.Count == 1;
    }

    [Fact]
    public async Task An_entry_is_visible_when_the_store_policy_allows_its_store_and_tenant()
    {
        using WolverineShellContext context = new(new FakeStoreParts(), static o => o.StoreAuthorizationPolicy = "stores");

        (await VisibleAsync(context, null, null)).Should().BeTrue();
    }

    [Fact]
    public async Task An_entry_the_store_policy_refuses_is_hidden_and_so_is_one_whose_handler_throws()
    {
        using WolverineShellContext refused = new(new FakeStoreParts(), static o => o.StoreAuthorizationPolicy = "stores");
        refused.Authorization.Allow(static _ => false);

        (await VisibleAsync(refused, null, "red")).Should().BeFalse();

        using WolverineShellContext throwing = new(new FakeStoreParts(), static o => o.StoreAuthorizationPolicy = "stores");
        throwing.Authorization.Allow(static _ => throw new InvalidOperationException("boom"));

        (await VisibleAsync(throwing, null, null)).Should().BeFalse();
    }

    [Fact]
    public async Task An_entry_with_a_capability_is_visible_only_where_the_capability_is_on_and_the_write_policy_allows_it()
    {
        using WolverineShellContext off = new(new FakeStoreParts(), static o => o.StoreAuthorizationPolicy = "stores");
        (await VisibleAsync(off, "ReplayDeadLetters", null)).Should().BeFalse("the capability is off");

        using WolverineShellContext on = new(
            new FakeStoreParts(),
            static o => (o.StoreAuthorizationPolicy, o.WriteAuthorizationPolicy, o.Capabilities) = ("stores", "writes", new WolverineCapabilities { ReplayDeadLetters = true }));
        on.Authorization.Allow(static (policy, resource) => policy == "stores" || resource.Capability == "ReplayDeadLetters");
        (await VisibleAsync(on, "ReplayDeadLetters", null)).Should().BeTrue();

        using WolverineShellContext refusedWrite = new(
            new FakeStoreParts(),
            static o => (o.StoreAuthorizationPolicy, o.WriteAuthorizationPolicy, o.Capabilities) = ("stores", "writes", new WolverineCapabilities { ReplayDeadLetters = true }));
        refusedWrite.Authorization.Allow(static (policy, _) => policy == "stores");
        (await VisibleAsync(refusedWrite, "ReplayDeadLetters", null)).Should().BeFalse("the write policy refuses it");
    }

    [Fact]
    public async Task An_entry_whose_scope_is_not_the_modules_own_is_hidden()
    {
        using WolverineShellContext context = new(new FakeStoreParts());
        context.Services.GetRequiredService<StudioActivity>().Record(new StudioAuditScope("wolverine", ["x"], "x", new object()), "Action", "target", StudioActionOutcome.Succeeded);

        (await context.Services.GetRequiredService<StudioActivity>().GetVisibleAsync(cancellationToken: TestContext.Current.CancellationToken)).Should().BeEmpty("fail closed");
    }

    [Fact]
    public void A_store_label_is_its_kind_and_database_and_schema_and_an_address_of_another_shape_is_shown_whole()
    {
        WolverineDisplay.StoreName("wolverinedb://postgresql/localhost/orders/wolverine").Should().Be("orders/wolverine");
        WolverineDisplay.StoreName("wolverinedb://postgresql/localhost/orders/my%20schema").Should().Be("orders/my schema");
        WolverineDisplay.StoreName("wolverinedb://postgresql/localhost").Should().Be("wolverinedb://postgresql/localhost");
        WolverineDisplay.StoreName("something else").Should().Be("something else");
        WolverineDisplay.Kind(WolverineStoreKind.Main).Should().Be("main");
        WolverineDisplay.Kind(WolverineStoreKind.TenantDatabase).Should().Be("tenant database");
        WolverineDisplay.Kind(WolverineStoreKind.Ancillary).Should().Be("ancillary");
        WolverineDisplay.Number(1_234_567).Should().Be("1,234,567", "the invariant rules, whatever the suite's culture");
        WolverineDisplay.Number((long?) null).Should().Be("n/a");
        _ = MessageStoreRole.Main;
    }
}
