using Microsoft.Extensions.Options;

namespace DataStudio.Database.Services.Settings;

/// <summary>
/// The options every database module has, as one module's options type spells them - what the kit's validation reads. (The mount path, the application path
/// and the refresh interval are the shell's, validated with its options; what only one module has, such as the Postgres console's role, is that module's own
/// check. The health interval, which every module with a Health page has, is <see cref="DatabaseOptionsValidation.ValidateHealthInterval{TOptions}" />'s.)
/// </summary>
/// <param name="DefaultPageSize">The page size a grid opens with.</param>
/// <param name="MaxPageSize">The largest page size.</param>
/// <param name="QueryTimeout">The statement timeout.</param>
/// <param name="MaxInlineBytes">The inline-value cap: <c>MaxInlineValueBytes</c>, whichever module's options hold it.</param>
/// <param name="MaxSqlConsoleRows">The console's row cap.</param>
/// <param name="ExactCountThreshold">The exact-count threshold.</param>
/// <param name="HasCapabilities">Whether the capabilities object is set.</param>
internal sealed record DatabaseOptionsShape(
    int DefaultPageSize,
    int MaxPageSize,
    TimeSpan QueryTimeout,
    int MaxInlineBytes,
    int MaxSqlConsoleRows,
    long ExactCountThreshold,
    bool HasCapabilities);

/// <summary>
/// The bounds every database module's options share - page sizes, the query timeout, the inline cap, the console's rows, the exact-count threshold and a
/// capabilities object that is not null - as one chain, with sentences that differ only in the options type's and members' names a host's own registration spells.
/// </summary>
/// <remarks>
/// In parts, because a module interleaves checks of its own between them and the failures an <c>OptionsValidationException</c> lists are in registration
/// order: the Postgres module's console role sits between <see cref="ValidateBounds{TOptions}" /> and <see cref="ValidateExactCountThreshold{TOptions}" />. The
/// statement timeout's bound is the core's (<see cref="DatabaseOptionsBounds" />), which the diagnostics engine, which has no kit, refuses in the same words.
/// </remarks>
internal static class DatabaseOptionsValidation
{
    /// <summary>The page sizes, the query timeout, the inline cap and the console's rows.</summary>
    /// <param name="builder">The module's options builder.</param>
    /// <param name="optionsType">The options type's name: <c>SqliteOptions</c>.</param>
    /// <param name="inlineMember">The inline cap's member name: <c>MaxInlineValueBytes</c>.</param>
    /// <param name="shape">The shared options of one instance.</param>
    public static OptionsBuilder<TOptions> ValidateBounds<TOptions>(
        this OptionsBuilder<TOptions> builder,
        string optionsType,
        string inlineMember,
        Func<TOptions, DatabaseOptionsShape> shape)
        where TOptions : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(shape);

        return builder
            .Validate(
                options => shape(options) is { } x && x.DefaultPageSize >= 1 && x.DefaultPageSize <= x.MaxPageSize,
                optionsType + ".DefaultPageSize must be between 1 and MaxPageSize")
            .Validate(
                options => shape(options).MaxPageSize is >= 1 and <= 5000,
                optionsType + ".MaxPageSize must be between 1 and 5000: a larger page reads and renders more than a browser should")
            .Validate(
                options => DatabaseOptionsBounds.IsQueryTimeout(shape(options).QueryTimeout),
                DatabaseOptionsBounds.QueryTimeoutMessage(optionsType))
            .Validate(
                options => shape(options).MaxInlineBytes is > 0 and <= 64 * 1024 * 1024,
                optionsType + "." + inlineMember + " must be between 1 and 64 MiB")
            .Validate(
                options => shape(options).MaxSqlConsoleRows is >= 1 and <= 10_000,
                optionsType + ".MaxSqlConsoleRows must be between 1 and 10000");
    }

    /// <summary>The health interval of a module with a Health page (<see cref="DatabaseOptionsBounds.IsHealthInterval" />).</summary>
    /// <param name="builder">The module's options builder.</param>
    /// <param name="optionsType">The options type's name.</param>
    /// <param name="why">What a shorter interval would cost on this engine, in the module's own words.</param>
    /// <param name="interval">The module's interval.</param>
    public static OptionsBuilder<TOptions> ValidateHealthInterval<TOptions>(
        this OptionsBuilder<TOptions> builder,
        string optionsType,
        string why,
        Func<TOptions, TimeSpan> interval)
        where TOptions : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(interval);

        return builder.Validate(
            options => DatabaseOptionsBounds.IsHealthInterval(interval(options)),
            DatabaseOptionsBounds.HealthIntervalMessage(optionsType, why));
    }

    /// <summary>The exact-count threshold, which is never negative.</summary>
    /// <param name="builder">The module's options builder.</param>
    /// <param name="optionsType">The options type's name.</param>
    /// <param name="shape">The shared options of one instance.</param>
    public static OptionsBuilder<TOptions> ValidateExactCountThreshold<TOptions>(
        this OptionsBuilder<TOptions> builder,
        string optionsType,
        Func<TOptions, DatabaseOptionsShape> shape)
        where TOptions : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(shape);

        return builder.Validate(
            options => shape(options).ExactCountThreshold >= 0,
            optionsType + ".ExactCountThreshold cannot be negative");
    }

    /// <summary>The capabilities object, which a host may set to <see langword="null" /> by mistake.</summary>
    /// <param name="builder">The module's options builder.</param>
    /// <param name="optionsType">The options type's name.</param>
    /// <param name="capabilitiesType">The capabilities type's name: <c>SqliteCapabilities</c>.</param>
    /// <param name="shape">The shared options of one instance.</param>
    public static OptionsBuilder<TOptions> ValidateCapabilities<TOptions>(
        this OptionsBuilder<TOptions> builder,
        string optionsType,
        string capabilitiesType,
        Func<TOptions, DatabaseOptionsShape> shape)
        where TOptions : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(shape);

        return builder.Validate(
            options => shape(options).HasCapabilities,
            optionsType + ".Capabilities cannot be null: use new " + capabilitiesType + "() for none, or " + capabilitiesType + ".All()");
    }
}
