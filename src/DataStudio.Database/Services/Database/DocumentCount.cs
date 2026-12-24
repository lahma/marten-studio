namespace DataStudio.Database.Services.Database;

/// <summary>
/// How many documents a collection holds — or the honest admission that the studio could not find out.
/// </summary>
/// <remarks>
/// <para>
/// "Cannot report" is a value, not an error (plan §4.8): a table that has been dropped under the studio,
/// or a database that refused the read, must be drawn differently from a collection that genuinely holds
/// nothing. <see cref="IsEstimate"/> is what the UI prefixes with <c>~</c> (D8).
/// </para>
/// <para>
/// <see cref="Unknown"/> is the third answer, and it is why <see cref="IsUnknown"/> exists beside
/// <see cref="IsUnavailable"/>. Postgres reports <c>reltuples = -1</c> for a table it has never analysed,
/// which is every freshly seeded collection; rendering that as <c>~0</c> beside a collection that visibly
/// has rows in it is the studio telling a lie it could have avoided by asking. So a never-analysed table
/// reports "unknown" — a table that is certainly there and whose size nobody has measured — and the caller
/// decides whether an exact <c>count(*)</c> is worth paying for.
/// </para>
/// <para>
/// <see cref="IsExactRefused"/> is the fourth answer, and it is the one
/// studio's <c>ExactCountThreshold</c> option produces: the collection is too big for the
/// studio to pay for <c>count(*)</c>, so the estimate stands and says so. It is a <em>value</em> and not
/// an error — the number beside it is still true, it is simply the cheap one.
/// </para>
/// </remarks>
/// <param name="Value">The number of rows, or zero when <paramref name="IsUnavailable"/>.</param>
/// <param name="IsEstimate">Whether this came from <c>pg_class.reltuples</c> rather than <c>count(*)</c>.</param>
/// <param name="IsUnavailable">Whether the count could not be established at all.</param>
internal readonly record struct DocumentCount(long Value, bool IsEstimate, bool IsUnavailable)
{
    /// <summary>The count could not be established — the table is gone, or the read was refused.</summary>
    public static DocumentCount Unavailable { get; } = new(0, false, true);

    /// <summary>
    /// The table is there and Postgres has never analysed it, so there is no estimate to report.
    /// </summary>
    /// <remarks>
    /// A kind of <see cref="IsUnavailable"/> on purpose: every caller that already draws "no number" draws
    /// this correctly without being changed, and the ones that can do something about it —
    /// the collections rail, and the list header — branch on <see cref="IsUnknown"/>.
    /// </remarks>
    public static DocumentCount Unknown { get; } = new(0, false, true) { IsUnknown = true };

    /// <summary>Whether the table has simply never been analysed, rather than having refused the read.</summary>
    public bool IsUnknown { get; init; }

    /// <summary>
    /// Whether an exact <c>count(*)</c> was wanted here and was declined because the collection is bigger
    /// than the studio's <c>ExactCountThreshold</c> option.
    /// </summary>
    /// <remarks>
    /// Not a failure and not a refusal to answer: the estimate beside it is the answer, and this says why
    /// it is the only one on offer. It is what makes the option's documented behaviour visible instead of
    /// the studio quietly showing a <c>~</c> the user pressed a button to get rid of.
    /// </remarks>
    public bool IsExactRefused { get; init; }

    /// <summary>The threshold that declined it, when <see cref="IsExactRefused"/>.</summary>
    public long ExactRefusedAbove { get; init; }

    /// <summary>
    /// The sentence a refused count carries, from its caller: the threshold's, naming the caller's own option, or one for a count
    /// declined on some other ground.
    /// </summary>
    /// <remarks>
    /// The rail declines a count for a second reason — a never-analysed table whose heap already occupies
    /// more pages than the rail will speculatively read — and "refused above 100,000 rows" would be a
    /// false account of that, because such a table may hold five hundred very large documents.
    /// </remarks>
    public string? ExactRefusedNote { get; init; }

    /// <summary>
    /// The sentence the UI puts beside the number when there is one to say, or <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// The wording lives here rather than in a component because the rail and the list header both show
    /// it, and two hand-written versions of the same sentence drift. It names the option so that the
    /// person reading it knows which knob turns it.
    /// </remarks>
    public string? Reason => IsExactRefused ? ExactRefusedNote : null;

    /// <summary>
    /// The lower bound of a table with no estimate that the bounded probe found too big to count, or <see langword="null" />: there are more rows than
    /// this, and that is all that is known. Such a count is shown as <see cref="MoreThanText" /> rather than as no number at all.
    /// </summary>
    public long? MoreThan { get; init; }

    /// <summary>How a lower bound reads: <c>more than 100,000</c>. The one place it is written.</summary>
    /// <param name="bound">The number there are more rows than.</param>
    public static string MoreThanText(long bound) => "more than " + bound.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The threshold's sentence, naming the option as the module's own registration spells it. Every caller that refuses a count says
    /// which option it is, because only the caller knows its module's options type; this project holds no default.
    /// </summary>
    /// <param name="cheap">The count the refusal stands beside: with an estimate the sentence says the number is only that.</param>
    /// <param name="threshold">The threshold that declined the upgrade.</param>
    /// <param name="option">The option that sets it: <c>PostgresOptions.ExactCountThreshold</c>.</param>
    public static string RefusedAboveNote(DocumentCount cheap, long threshold, string option) =>
        (cheap.IsEstimate ? "Estimate only: an" : "An") + " exact count is refused above " +
        threshold.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) +
        " rows (" + option + ").";

    /// <summary>A <c>reltuples</c> estimate.</summary>
    public static DocumentCount Estimate(long value) => new(value, true, false);

    /// <summary>An exact <c>count(*)</c>.</summary>
    public static DocumentCount Exact(long value) => new(value, false, false);

    /// <summary>
    /// The count refused by the threshold: <paramref name="cheap" />, with the threshold's sentence, and - where there was no estimate, so that only the
    /// bounded probe can have found the table too big - the lower bound it established (<see cref="MoreThan" />).
    /// </summary>
    /// <param name="cheap">The estimate, or <see cref="Unknown" />.</param>
    /// <param name="threshold">The threshold that declined the upgrade.</param>
    /// <param name="option">The option that sets it.</param>
    public static DocumentCount RefusedAbove(DocumentCount cheap, long threshold, string option) =>
        RefusedExact(cheap, threshold, RefusedAboveNote(cheap, threshold, option)) with { MoreThan = cheap.IsUnknown ? threshold : null };

    /// <summary>
    /// The same count, marked as one the studio would not upgrade to an exact <c>count(*)</c>.
    /// </summary>
    /// <remarks>
    /// Applied to whatever the cheap answer was — an estimate, or <see cref="Unknown"/> for a table
    /// Postgres has never analysed — so that one rule covers both and neither loses the number it had.
    /// </remarks>
    /// <param name="cheap">The estimate, or <see cref="Unknown"/>.</param>
    /// <param name="threshold">The threshold that declined the upgrade.</param>
    /// <param name="note">What the screen says of it: a sentence of its own, for a ground other than the threshold's (<see cref="RefusedAbove" />).</param>
    public static DocumentCount RefusedExact(DocumentCount cheap, long threshold, string note) =>
        cheap with { IsExactRefused = true, ExactRefusedAbove = threshold, ExactRefusedNote = note };
}
