using System.Globalization;
using System.Text;

namespace DataStudio.Database.Services.Health;

/// <summary>
/// The part of a health check's static metadata that is the same for every module; a module derives its own <c>[HealthCheck]</c>
/// attribute from it, which names the area in the module's own type.
/// </summary>
/// <remarks>
/// <para>
/// The registry finds every concrete <see cref="IHealthCheck" /> in a module's assemblies and reads this off it, so a check is added by
/// adding its class: no list to append to, no switch to extend, no registration. The conventions tests read the same attribute to hold
/// each check to its docs heading, its live tests and the probe table.
/// </para>
/// <para>
/// Named arguments are plain settable properties because that is what C# allows in an attribute.
/// </para>
/// </remarks>
/// <param name="code">The code: the area's letter and two digits. Unique across the module.</param>
/// <param name="tier">What it costs, and so when it runs.</param>
/// <param name="title">
/// What it looks for, as a short phrase. It is also the docs heading: <c>## {code} {title}</c> in the area's
/// file under <c>docs/health/</c>.
/// </param>
internal abstract class HealthCheckAttributeBase(string code, HealthCostTier tier, string title) : Attribute
{
    /// <summary>The code.</summary>
    public string Code { get; } = code;

    /// <summary>The area the module says the check is in, which must be the one the code's letter names.</summary>
    public abstract HealthAreaInfo AreaInfo { get; }

    /// <summary>The cost tier.</summary>
    public HealthCostTier Tier { get; } = tier;

    /// <summary>What it looks for.</summary>
    public string Title { get; } = title;

    /// <summary>
    /// Who may see its findings. <see cref="HealthGate.Database" /> unless the check says otherwise: most
    /// checks read database-wide numbers, and the conservative default is the one a check that forgot to
    /// think about it gets.
    /// </summary>
    public HealthGate Gate { get; set; } = HealthGate.Database;

    /// <summary>
    /// The feature of the studio's runtime (<see cref="IStudioRuntime.FindFeature" />) the check needs to run at all, by
    /// its name - in a store module a field of its probe table, <c>nameof(RuntimeFeature.X)</c> - or <see langword="null" />
    /// for one that runs on the floor. On a host without it the check is listed as not applicable, with the version it
    /// needs, and never run.
    /// </summary>
    public string? RequiresFeature { get; set; }

    /// <summary>The <see cref="Reads" /> word of a check whose numbers are what the server's sessions are doing now, or a history of it.</summary>
    public const string ReadsActivity = "activity";

    /// <summary>The <see cref="Reads" /> word of a check that judges how the application connects: the settings of its connection, and what the server sees of it.</summary>
    public const string ReadsConnection = "connection";

    /// <summary>
    /// What the check reads, where the word of its <see cref="Tier" /> would not be true: the tier says what a check may cost, and a check that costs what a
    /// catalog read does may read something else. <see langword="null" /> (the default) shows the tier's word.
    /// </summary>
    public string? Reads { get; set; }

    /// <summary>
    /// The fixed kinds of finding the check makes - <c>deadlocks</c>, <c>temp-files</c> - each a lower-case word or words
    /// joined by hyphens, or empty (the default) for a check with one kind of finding.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Frozen per code</b> (API design §1.10, D31): a variant, like a code, is never reused for another meaning, never
    /// renamed, and keeps its meaning within its code - a host keys its own wording on <c>Code</c> and
    /// <see cref="HealthFinding.Variant" />, so a renamed variant is a host's wording silently gone. A check may only set
    /// <see cref="HealthFinding.Variant" /> to a value listed here (<see cref="HealthRegistry.FindingProblems" />),
    /// and the registry refuses a list that is malformed or repeats itself.
    /// </para>
    /// <para>
    /// <b>Not the subject.</b> <see cref="HealthFinding.Subject" /> names the object a finding is about - a table, an
    /// index, a setting, a slot - and never the kind of finding; a check with fixed kinds lists them here instead. The five
    /// checks whose subject carried a kind until 0.5 (C08, R01, S02, D02, T03) were split by the API packet, in the release
    /// whose HMAC mute keys reset every mute once.
    /// </para>
    /// <para>
    /// <b>All or nothing.</b> A check that lists variants names one on every finding it makes
    /// (<see cref="HealthRegistry.FindingProblems" />), so a finding's variant is <see langword="null" /> exactly when
    /// its check has one kind of finding.
    /// </para>
    /// </remarks>
    public string[] Variants { get; set; } = [];
}

/// <summary>A check's metadata, read once from its <see cref="HealthCheckAttributeBase" />.</summary>
/// <param name="Code">The code.</param>
/// <param name="AreaInfo">The area.</param>
/// <param name="Tier">The cost tier.</param>
/// <param name="Gate">Who may see its findings.</param>
/// <param name="Title">
/// What it looks for, as this studio says it - its status row's and its findings' title. The attribute's, unless the studio's
/// words have one of their own.
/// </param>
/// <param name="Requires">The feature it needs to run, or <see langword="null" />.</param>
/// <param name="CheckType">The class.</param>
internal sealed record HealthCheckInfo(
    string Code,
    HealthAreaInfo AreaInfo,
    HealthCostTier Tier,
    HealthGate Gate,
    string Title,
    StudioFeatureRequirement? Requires,
    Type CheckType)
{
    /// <summary>The fixed kinds of finding it makes, frozen per code (<see cref="HealthCheckAttributeBase.Variants" />); empty for one kind.</summary>
    public IReadOnlyList<string> Variants { get; init; } = [];

    /// <summary>What it reads, where the tier's word would not be true (<see cref="HealthCheckAttributeBase.Reads" />).</summary>
    public string? Reads { get; init; }

    /// <summary>
    /// The attribute's title, which is the docs heading in every studio: what <see cref="DocsHeading" />,
    /// <see cref="DocsAnchor" /> and <see cref="DocsUrl" /> are built from, so a studio that words a title its own way still
    /// links to the one heading the docs carry.
    /// </summary>
    public string DocsTitle { get; init; } = Title;

    /// <summary>The area's docs file, relative to the repository root.</summary>
    public string DocsFile => "docs/health/" + AreaInfo.DocsFile;

    /// <summary>The heading the docs file must carry for this check.</summary>
    public string DocsHeading => "## " + Code + " " + DocsTitle;

    /// <summary>The heading's anchor, as GitHub derives it.</summary>
    public string DocsAnchor => Anchor(Code + " " + DocsTitle);

    /// <summary>The published page and anchor, for the finding's "Docs" link.</summary>
    public string DocsUrl => AreaInfo.DocsRoot + AreaInfo.DocsFile + "#" + DocsAnchor;

    /// <summary>
    /// A heading's anchor as GitHub derives it: lower case, every character that is not a letter, a digit, a
    /// space, a hyphen or an underscore dropped, and each space a hyphen.
    /// </summary>
    internal static string Anchor(string heading)
    {
        ArgumentNullException.ThrowIfNull(heading);

        StringBuilder anchor = new(heading.Length);

        foreach (char c in heading.Trim().ToLower(CultureInfo.InvariantCulture))
        {
            if (char.IsLetterOrDigit(c) || c is '-' or '_')
            {
                anchor.Append(c);
            }
            else if (c == ' ')
            {
                anchor.Append('-');
            }
        }

        return anchor.ToString();
    }
}

/// <summary>
/// What the sweep holds a check by: three steps, the first the only one with I/O.
/// </summary>
/// <remarks>
/// Implemented by <see cref="HealthCheck{TFacts,TContext,TEvaluation}" /> and nothing else; a check derives from that, which is
/// what keeps its gatherer and its evaluator two separate methods over one typed facts record.
/// </remarks>
internal interface IHealthCheck
{
    /// <summary>Reads the facts. All of the check's I/O, and nothing else.</summary>
    Task<object> GatherAsync(HealthCheckContextBase context, CancellationToken cancellationToken);

    /// <summary>What the facts contribute to the history, keyed by series.</summary>
    IEnumerable<HealthSamplePart> Sample(object facts);

    /// <summary>Judges the facts. Pure.</summary>
    HealthVerdict Evaluate(object facts, HealthEvaluationBase evaluation);
}

/// <summary>
/// The base every health check derives from: an async fact gatherer and a pure evaluator over a facts
/// record of the check's own.
/// </summary>
/// <remarks>
/// <para>
/// <b>The split is the design.</b> <see cref="GatherAsync" /> does every bit of I/O the check needs - through what the module's
/// context gives it, whose statements come from the module's SQL builders and run read-only and bounded - and returns plain data. <see cref="Evaluate" /> turns that data into findings and
/// touches nothing: not the clock (the time is <see cref="HealthEvaluationBase.Now" />), not the store, not a
/// service. That is the <c>IndexAdvice.Join</c> precedent, and it is what lets every threshold and every
/// sentence be unit-tested against stated facts with no database.
/// </para>
/// <para>
/// <b>Stateless.</b> One instance serves every sweep of every database, so a check holds no fields; the
/// conventions test refuses one that does. Anything a check wants to remember between sweeps goes through
/// <see cref="Sample" /> into <see cref="HealthHistory" />, and comes back as
/// <see cref="HealthEvaluationBase.History" />.
/// </para>
/// <para>
/// <b>Expected states are values.</b> A gatherer that finds the thing it needs missing for a reason that is
/// the host's choice - no extension, no privilege, an old server, an externally managed daemon - throws
/// <see cref="HealthCheckUnavailableException" />; the check is listed as not checked, with that reason,
/// and the log hears about it at Debug. Anything else it throws is a "could not check" row and, at most once
/// per database and kind of failure in ten minutes, a Warning.
/// </para>
/// </remarks>
/// <typeparam name="TFacts">What the gatherer reads and the evaluator judges.</typeparam>
/// <typeparam name="TContext">The module's context of a check.</typeparam>
/// <typeparam name="TEvaluation">The module's evaluation.</typeparam>
internal abstract class HealthCheck<TFacts, TContext, TEvaluation> : IHealthCheck
    where TFacts : notnull
    where TContext : HealthCheckContextBase
    where TEvaluation : HealthEvaluationBase
{
    /// <summary>Reads the facts. All of the check's I/O.</summary>
    /// <param name="context">The database being swept, and the only way to query it.</param>
    /// <param name="cancellationToken">The check's own budget.</param>
    public abstract Task<TFacts> GatherAsync(TContext context, CancellationToken cancellationToken);

    /// <summary>Judges the facts. Pure: everything it may use is in its two arguments.</summary>
    /// <param name="facts">What <see cref="GatherAsync" /> read.</param>
    /// <param name="evaluation">The time, the runtime and the history.</param>
    public abstract HealthVerdict Evaluate(TFacts facts, TEvaluation evaluation);

    /// <summary>
    /// What these facts add to <see cref="HealthHistory" />, for a rate the next sweep can compute. Nothing,
    /// unless a check says otherwise.
    /// </summary>
    public virtual IEnumerable<HealthSamplePart> Sample(TFacts facts) => [];

    /// <inheritdoc />
    async Task<object> IHealthCheck.GatherAsync(HealthCheckContextBase context, CancellationToken cancellationToken) =>
        await GatherAsync((TContext) context, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    IEnumerable<HealthSamplePart> IHealthCheck.Sample(object facts) => Sample((TFacts) facts);

    /// <inheritdoc />
    HealthVerdict IHealthCheck.Evaluate(object facts, HealthEvaluationBase evaluation) => Evaluate((TFacts) facts, (TEvaluation) evaluation);
}

/// <summary>
/// What a gatherer throws for an expected state: the check cannot run here, for a reason that is the host's
/// choice rather than a fault.
/// </summary>
/// <remarks>
/// "<c>pg_stat_statements</c> is not installed", "this role cannot read other roles' sessions", "the event
/// store has no tables yet". The status row prints <see cref="Exception.Message" /> as it is, so it is written
/// for the person reading the page and names nothing a gate would hide.
/// </remarks>
internal sealed class HealthCheckUnavailableException : Exception, IStudioSentence
{
    /// <param name="reason">Why, for the status row.</param>
    public HealthCheckUnavailableException(string reason) : base(reason)
    {
    }

    /// <param name="reason">Why, for the status row.</param>
    /// <param name="innerException">What said so.</param>
    public HealthCheckUnavailableException(string reason, Exception innerException) : base(reason, innerException)
    {
    }
}

/// <summary>
/// What a gatherer throws when what it judges does not exist on this server's platform: the check is listed as not
/// applicable, with the reason, and never run (issue #8 A2).
/// </summary>
/// <remarks>
/// <para>
/// <b>Not "not checked".</b> <see cref="HealthCheckUnavailableException" /> is a state the host chose and could change - a
/// grant, an extension; this one is the platform's design - a managed storage layer that checkpoints and archives by itself - so the row says "not applicable" (<see cref="HealthCheckOutcome.NotApplicable" />), as it does for a
/// feature the host's runtime lacks, and the health export counts it with the checks that ran clean.
/// </para>
/// <para>
/// <b>Thrown before the check's own reads.</b> A gatherer asks the sweep's shared platform read and nothing else first, so a
/// not-applicable check runs no statement of its own. The message names the platform and why, written for the status row, and is
/// the platform's to give, so two checks never word one platform two ways.
/// </para>
/// </remarks>
internal sealed class HealthCheckNotApplicableException : Exception, IStudioSentence
{
    /// <param name="reason">Why, for the status row.</param>
    public HealthCheckNotApplicableException(string reason) : base(reason)
    {
    }

    /// <param name="reason">Why, for the status row.</param>
    /// <param name="innerException">What said so.</param>
    public HealthCheckNotApplicableException(string reason, Exception innerException) : base(reason, innerException)
    {
    }
}
