using DataStudio.Services.Json;

namespace DataStudio.StoreKit.Services.Documents;

/// <summary>What the store's own preview of a save said about an edit, beside the studio's round trip.</summary>
internal enum StorePreviewVerdict
{
    /// <summary>The store does not offer its own preview.</summary>
    Unavailable,

    /// <summary>The store would keep exactly what the studio's round trip keeps.</summary>
    Agrees,

    /// <summary>The store would keep something else; <see cref="StorePreviewCheck.Differences" /> says what.</summary>
    Disagrees,

    /// <summary>The store's preview refused the edit, as its own save would; <see cref="StorePreviewCheck.Reason" /> says why.</summary>
    Refused,
}

/// <summary>
/// The store's own answer to "what would saving this edit keep", laid beside the studio's round trip (D7).
/// </summary>
/// <remarks>
/// Advisory, never the gate: the save is still the studio's (<c>DocumentWriteService.SaveAsync</c>), and its own
/// refusals still decide. What this adds is a second opinion from the code that would run a save through the store's
/// diagnostics writer - so a disagreement is something to read before pressing Save, not a refusal.
/// </remarks>
internal sealed record StorePreviewCheck
{
    /// <summary>What the store's preview said.</summary>
    public required StorePreviewVerdict Verdict { get; init; }

    /// <summary>The JSON the store would keep, when it answered.</summary>
    public string? StoreJson { get; init; }

    /// <summary>The studio's round trip against the store's answer: empty when they agree.</summary>
    public JsonDiffResult Differences { get; init; } = JsonDiffResult.Empty;

    /// <summary>Why the store refused, or why there is no answer, for the dialog.</summary>
    public string? Reason { get; init; }

    /// <summary>Whether the dialog has to warn: the store keeps something else, or would refuse the save.</summary>
    public bool IsDisagreement => Verdict is StorePreviewVerdict.Disagrees or StorePreviewVerdict.Refused;
}
