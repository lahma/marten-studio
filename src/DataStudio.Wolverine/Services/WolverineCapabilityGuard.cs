using DataStudio.Services;
using DataStudio.Services.Settings;

using Microsoft.Extensions.Options;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// Whether a Wolverine capability is on (D4, D57): neither the shell's master switch nor the module's own is on, and the host switched the flag on. A service calls <see cref="Require" /> before it writes
/// (hard rule 5): hiding a button is a convenience.
/// </summary>
/// <param name="options">The module's options, read live.</param>
/// <param name="settings">The shell's settings, whose <c>ReadOnly</c> is the master switch of every module.</param>
internal sealed class WolverineCapabilityGuard(IOptions<WolverineModuleOptions> options, IShellSettings settings)
{
    /// <summary>Every capability the module offers.</summary>
    public static IReadOnlyList<WolverineCapability> Offered { get; } = Enum.GetValues<WolverineCapability>();

    /// <summary>Whether the shell's master switch or the module's own is on, which turns every capability off.</summary>
    public bool ReadOnly => settings.ReadOnly || options.Value.ReadOnly;

    /// <summary>The capabilities the host switched on, without the master switches.</summary>
    public IReadOnlyList<WolverineCapability> Configured => ConfiguredIn(options.Value.Capabilities);

    /// <summary>Whether the host switched <paramref name="capability" /> on, without the master switches.</summary>
    /// <param name="capability">The capability.</param>
    public bool IsConfigured(WolverineCapability capability) => IsConfigured(options.Value.Capabilities, capability);

    /// <summary>Whether <paramref name="capability" /> is effectively on: no master switch is on and the flag is set.</summary>
    /// <param name="capability">The capability.</param>
    public bool IsEnabled(WolverineCapability capability) => !ReadOnly && IsConfigured(capability);

    /// <summary>Why <paramref name="capability" /> cannot be used, as the note beside its disabled control says it (D4): the master switch that is on, or the option a host sets; <see langword="null" /> when it can.</summary>
    /// <param name="capability">The capability.</param>
    public string? OffReason(WolverineCapability capability)
    {
        if (settings.ReadOnly)
        {
            return WolverineText.ReadOnlyHint(settings.ReadOnlyOptionName);
        }

        if (options.Value.ReadOnly)
        {
            return WolverineText.ReadOnlyHint(WolverineText.ReadOnlyOption);
        }

        return IsConfigured(capability) ? null : WolverineText.CapabilityOffHint(OptionFor(capability));
    }

    /// <summary>The option that switches <paramref name="capability" /> on, as a host writes it.</summary>
    /// <param name="capability">The capability.</param>
    public static string OptionFor(WolverineCapability capability) => capability switch
    {
        WolverineCapability.ReplayDeadLetters => WolverineText.ReplayDeadLettersOption,
        WolverineCapability.DiscardDeadLetters => WolverineText.DiscardDeadLettersOption,
        _ => nameof(WolverineModuleOptions) + "." + nameof(WolverineModuleOptions.Capabilities) + "." + capability,
    };

    /// <summary>Throws unless <paramref name="capability" /> is on; the refusal names the option a host would have to set.</summary>
    /// <param name="capability">The capability.</param>
    /// <exception cref="WolverineCapabilityDeniedException">A master switch is on, or the capability is off.</exception>
    public void Require(WolverineCapability capability)
    {
        if (settings.ReadOnly)
        {
            throw new WolverineCapabilityDeniedException(capability, CapabilityDenialReason.ReadOnly, settings.ReadOnlyOptionName);
        }

        if (options.Value.ReadOnly)
        {
            throw new WolverineCapabilityDeniedException(capability, CapabilityDenialReason.ReadOnly, WolverineText.ReadOnlyOption);
        }

        if (!IsConfigured(capability))
        {
            throw new WolverineCapabilityDeniedException(capability, CapabilityDenialReason.Disabled, settings.ReadOnlyOptionName);
        }
    }

    /// <summary>The capabilities <paramref name="capabilities" /> switched on.</summary>
    /// <param name="capabilities">The host's capabilities.</param>
    public static IReadOnlyList<WolverineCapability> ConfiguredIn(WolverineCapabilities capabilities)
    {
        List<WolverineCapability> configured = [];

        foreach (WolverineCapability capability in Offered)
        {
            if (IsConfigured(capabilities, capability))
            {
                configured.Add(capability);
            }
        }

        return configured;
    }

    private static bool IsConfigured(WolverineCapabilities capabilities, WolverineCapability capability) => capability switch
    {
        WolverineCapability.ReplayDeadLetters => capabilities.ReplayDeadLetters,
        WolverineCapability.DiscardDeadLetters => capabilities.DiscardDeadLetters,
        _ => false,
    };
}

/// <summary>
/// What a Wolverine service throws when the capability it needs is not enabled. <see cref="VisitorText" /> says only that the action is not available here (D4, #74, #88: the service's refusal is reached without its
/// control, and the option's name belongs to the disabled control's hint, <see cref="WolverineCapabilityGuard.OptionFor" />); <see cref="Exception.Message" /> is for the audit and the log. Thrown by the service, not by the component: hiding a button is a convenience (AGENTS.md hard rule 5).
/// </summary>
internal sealed class WolverineCapabilityDeniedException : InvalidOperationException
{
    /// <summary>Creates the refusal.</summary>
    /// <param name="capability">The capability that was refused.</param>
    /// <param name="reason">Whether a master switch or the individual capability refused it.</param>
    /// <param name="readOnlyOption">The master switch that is on, spelled as its options spell it.</param>
    public WolverineCapabilityDeniedException(WolverineCapability capability, CapabilityDenialReason reason, string readOnlyOption)
        : base(reason == CapabilityDenialReason.ReadOnly
            ? WolverineText.CapabilityRefusedReadOnly(capability.ToString(), readOnlyOption)
            : WolverineText.CapabilityRefusedDisabled(capability.ToString(), WolverineCapabilityGuard.OptionFor(capability)))
    {
        Capability = capability;
        Reason = reason;
        CapabilityOption = WolverineCapabilityGuard.OptionFor(capability);
        VisitorText = WolverineText.CapabilityNotAvailable(Describe(capability));
    }

    /// <summary>What a page shows a visitor: one neutral sentence with no option name.</summary>
    public string VisitorText { get; }

    /// <summary>The capability that was refused.</summary>
    public WolverineCapability Capability { get; }

    /// <summary>Whether a master switch or the individual capability refused it.</summary>
    public CapabilityDenialReason Reason { get; }

    /// <summary>The option a host would have to set, for the log.</summary>
    public string CapabilityOption { get; }

    private static string Describe(WolverineCapability capability) => capability switch
    {
        WolverineCapability.ReplayDeadLetters => WolverineText.ReplayDeadLettersAction,
        WolverineCapability.DiscardDeadLetters => WolverineText.DiscardDeadLettersAction,
        _ => capability.ToString(),
    };
}
