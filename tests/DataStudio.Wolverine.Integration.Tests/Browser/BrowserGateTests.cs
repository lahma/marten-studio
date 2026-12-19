namespace DataStudio.Wolverine.Integration.Tests.Browser;

/// <summary>D19 for this suite: what the browser gate does with Chromium or Docker missing, asserted from the facts it is made of so that the CI branch is checked without being on CI.</summary>
public class BrowserGateTests
{
    [Theory]
    [InlineData(true, true, true, BrowserGate.Run)]
    [InlineData(true, true, false, BrowserGate.Run)]
    [InlineData(false, true, false, BrowserGate.Skip)]
    [InlineData(true, false, false, BrowserGate.Skip)]
    [InlineData(false, false, false, BrowserGate.Skip)]
    [InlineData(false, true, true, BrowserGate.Throw)]
    [InlineData(true, false, true, BrowserGate.Throw)]
    public void Chromium_and_Docker_decide_the_gate_and_a_missing_one_throws_on_continuous_integration_only(bool chromium, bool docker, bool onCi, BrowserGate expected) =>
        BrowserAvailability.Decide(chromium, docker, onCi).Should().Be(expected);

    [Fact]
    public void A_missing_browser_on_continuous_integration_is_a_failure_that_names_the_cause()
    {
        Action onCi = () => BrowserAvailability.ThrowIfMissing(chromiumInstalled: false, dockerAvailable: true, onContinuousIntegration: true);
        Action local = () => BrowserAvailability.ThrowIfMissing(chromiumInstalled: false, dockerAvailable: true, onContinuousIntegration: false);
        Action present = () => BrowserAvailability.ThrowIfMissing(chromiumInstalled: true, dockerAvailable: true, onContinuousIntegration: true);

        onCi.Should().Throw<InvalidOperationException>().WithMessage("*Browsers target*");
        local.Should().NotThrow("a developer's machine skips with a reason");
        present.Should().NotThrow();
    }

    [Fact]
    public void The_skip_reason_names_the_install_command()
    {
        BrowserAvailability.SkipReason.Should().Contain(BrowserAvailability.InstallCommand);
        BrowserAvailability.SkipReason.Should().Contain("playwright.ps1").And.Contain("docker info");
    }
}
