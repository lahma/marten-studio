using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Services;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// The three capabilities the Fisher module does not offer are refused as <c>NotOffered</c> (P402-K, REVIEW-4F F4): no sentence names
/// <c>FisherOptions.Capabilities.ManageDeadLetters</c> or any other property a host cannot set (D4).
/// </summary>
public class FisherCapabilityNotOfferedTests
{
    public static TheoryData<string, bool> Cases()
    {
        TheoryData<string, bool> data = [];

        foreach (string capability in new[] { nameof(StudioCapability.ManageDeadLetters), nameof(StudioCapability.RunLinqQueries), nameof(StudioCapability.ViewDatabaseActivity) })
        {
            data.Add(capability, false);
            data.Add(capability, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void FisherSettings_behind_the_guard_refuses_what_it_does_not_offer_as_not_offered(string name, bool readOnly)
    {
        StudioCapability capability = Enum.Parse<StudioCapability>(name);

        using ServiceProvider host = FisherHost.Build(options =>
        {
            options.Capabilities = FisherCapabilities.All();
            options.ReadOnly = readOnly;
        });
        using IServiceScope scope = host.CreateScope();
        StudioCapabilityGuard guard = scope.ServiceProvider.GetRequiredService<StudioCapabilityGuard>();

        guard.Offered.Should().NotContain(capability);
        guard.IsEnabled(capability).Should().BeFalse();

        StudioCapabilityDeniedException denial = FluentActions.Invoking(() => guard.Require(capability))
            .Should().Throw<StudioCapabilityDeniedException>().Which;

        denial.Reason.Should().Be(CapabilityDenialReason.NotOffered);
        denial.Message.Should().Be($"Data Studio refused '{capability}' because this module does not offer it.");
        denial.Message.Should().NotContain("FisherOptions").And.NotContain("Capabilities.").And.NotContain("ReadOnly");
        denial.CapabilityOption.Should().BeEmpty();
    }
}
