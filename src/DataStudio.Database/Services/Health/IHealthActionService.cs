namespace DataStudio.Database.Services.Health;

/// <summary>What the Health page asks to offer and to run a finding's actions (1.2).</summary>
/// <remarks>
/// An interface so the page can be rendered in a component test with a fake behind it - the same seam every other area has
/// (D12).
/// </remarks>
internal interface IHealthActionService
{
    /// <summary>
    /// The actions <paramref name="finding" /> offers: the registry filtered by each action's own <c>AppliesTo</c>. Pure - no policy
    /// is asked, nothing is read, and a finding about a gated schema offers none (fail closed).
    /// </summary>
    /// <param name="finding">The finding, as the visitor's report shows it.</param>
    IReadOnlyList<HealthActionOffer> OffersFor(HealthReportFinding finding);

    /// <summary>
    /// Runs one action for this visitor, under at least the finding's own gate, re-asked now. Never throws but for cancellation: a
    /// refusal, a timeout and a failure are values.
    /// </summary>
    /// <param name="scope">The scope the visitor selected.</param>
    /// <param name="finding">The finding the action was pressed on, as the visitor's report shows it.</param>
    /// <param name="actionId">The action's id, as <see cref="OffersFor" /> named it.</param>
    /// <param name="cancellationToken">Cancels the run; the page left.</param>
    Task<HealthActionResult> RunAsync(StudioScope scope, HealthReportFinding finding, string actionId, CancellationToken cancellationToken = default);
}

/// <summary>A module with no on-demand actions: no finding offers one.</summary>
internal sealed class NoHealthActions : IHealthActionService
{
    /// <inheritdoc />
    public IReadOnlyList<HealthActionOffer> OffersFor(HealthReportFinding finding) => [];

    /// <inheritdoc />
    public Task<HealthActionResult> RunAsync(StudioScope scope, HealthReportFinding finding, string actionId, CancellationToken cancellationToken = default) =>
        Task.FromResult(HealthActionResult.Refused("This studio offers no actions on a finding.", TimeProvider.System.GetUtcNow()));
}
