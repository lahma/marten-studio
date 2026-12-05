namespace DataStudio.Fisher.Tests.Browser;

/// <summary>D19 for this suite: what the browser gate does with Chromium missing, asserted from the two facts it is made of so that the CI branch is checked without being on CI.</summary>
public class BrowserGateTests
{
    [Theory]
    [InlineData(true, true, BrowserGate.Run)]
    [InlineData(true, false, BrowserGate.Run)]
    [InlineData(false, false, BrowserGate.Skip)]
    [InlineData(false, true, BrowserGate.Throw)]
    public void Chromium_decides_the_gate_and_a_missing_one_throws_on_continuous_integration_only(bool installed, bool onCi, BrowserGate expected) =>
        BrowserAvailability.Decide(installed, onCi).Should().Be(expected);

    [Fact]
    public void A_missing_browser_on_continuous_integration_is_a_failure_that_names_the_cause()
    {
        Action onCi = () => BrowserAvailability.ThrowIfMissing(chromiumInstalled: false, onContinuousIntegration: true);
        Action local = () => BrowserAvailability.ThrowIfMissing(chromiumInstalled: false, onContinuousIntegration: false);
        Action present = () => BrowserAvailability.ThrowIfMissing(chromiumInstalled: true, onContinuousIntegration: true);

        onCi.Should().Throw<InvalidOperationException>().WithMessage("*Browsers target*");
        local.Should().NotThrow("a developer's machine skips with a reason");
        present.Should().NotThrow();
    }

    [Fact]
    public void The_skip_reason_names_the_install_command()
    {
        BrowserAvailability.SkipReason.Should().Contain(BrowserAvailability.InstallCommand);
        BrowserAvailability.SkipReason.Should().Contain("playwright.ps1");
    }
}
