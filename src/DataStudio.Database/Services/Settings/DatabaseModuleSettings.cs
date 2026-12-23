using Microsoft.Extensions.Options;

using DataStudio.Services.Settings;

namespace DataStudio.Database.Services.Settings;

/// <summary>What a module's options hold that every database module means the same way, under the names <see cref="IDatabaseSettings" /> gives them.</summary>
/// <remarks>
/// <para>
/// <b>Data handed over, not an interface on the options class.</b> A module's options class is public and named in the signature of its <c>Add…()</c>, so an interface of this assembly on it
/// would have the runtime load the kit to compile that method, before the module's version guard could run: a deployment without the kit would fail with a bare
/// <see cref="FileNotFoundException" /> instead of the guard's sentence. The settings class, which nothing loads before the guard, reads the options and hands the values over here.
/// </para>
/// <para>Every member is read again for every answer, so a write onto the resolved options after startup is seen.</para>
/// </remarks>
internal readonly record struct DatabaseModuleValues
{
    /// <summary><see cref="IDatabaseSettings.ScopePolicy" />.</summary>
    public required string? ScopePolicy { get; init; }

    /// <summary><see cref="IDatabaseSettings.WritePolicy" />.</summary>
    public required string? WritePolicy { get; init; }

    /// <summary>The module's own <c>ReadOnly</c> switch; the shell's is read from the shell's settings.</summary>
    public required bool ReadOnly { get; init; }

    /// <summary><see cref="IDatabaseSettings.DefaultPageSize" />.</summary>
    public required int DefaultPageSize { get; init; }

    /// <summary><see cref="IDatabaseSettings.MaxPageSize" />.</summary>
    public required int MaxPageSize { get; init; }

    /// <summary><see cref="IDatabaseSettings.MaxSqlConsoleRows" />.</summary>
    public required int MaxSqlConsoleRows { get; init; }

    /// <summary><see cref="IDatabaseSettings.MaxInlineValueBytes" />.</summary>
    public required int MaxInlineValueBytes { get; init; }

    /// <summary><see cref="IDatabaseSettings.ExactCountThreshold" />.</summary>
    public required long ExactCountThreshold { get; init; }

    /// <summary>The module's statement timeout.</summary>
    public required TimeSpan QueryTimeout { get; init; }

    /// <summary>
    /// How many sources the host named with the module's own calls. A module with a source picker says how many it has, and "Source" then labels it
    /// (<see cref="DatabaseModuleSettings{TOptions}.SourceLabel" />); a module with no such calls leaves it at zero, and the descriptor's nouns are used.
    /// </summary>
    public int NamedSources { get; init; }
}

/// <summary>
/// The <see cref="IDatabaseSettings" /> of a database module: a live adapter over its <typeparamref name="TOptions" /> and the shell's settings. What belongs to the shell is answered
/// from the shell's, what every module reads from its own options comes from the <see cref="DatabaseModuleValues" /> the module reads out of them, and what makes a module itself is its
/// own members.
/// </summary>
/// <remarks>
/// Every member reads its options again, so <c>MapDataStudio(pattern)</c>'s write of <c>DataStudioOptions.Path</c> onto the resolved instance after startup is seen by every
/// shared component. <see cref="ReadOnly" /> is either switch's: the shell's turns every module's capabilities off, a module's only its own.
/// </remarks>
/// <typeparam name="TOptions">The module's public options.</typeparam>
internal abstract class DatabaseModuleSettings<TOptions> : IDatabaseSettings
    where TOptions : class
{
    private readonly IOptions<TOptions> options;
    private readonly IShellSettings shell;
    private readonly Func<TOptions, DatabaseModuleValues> read;

    /// <summary>The settings over <paramref name="options" />, answering the shell's members from <paramref name="shell" />, the container's own.</summary>
    /// <param name="options">The module's options.</param>
    /// <param name="shell">The shell's settings.</param>
    /// <param name="read">Reads out of the options what every module means the same way.</param>
    protected DatabaseModuleSettings(IOptions<TOptions> options, IShellSettings shell, Func<TOptions, DatabaseModuleValues> read)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(read);
        this.options = options;
        this.shell = shell;
        this.read = read;
    }

    /// <summary>The module's options, as they are now.</summary>
    protected TOptions Value => options.Value;

    private DatabaseModuleValues Values => read(options.Value);

    /// <inheritdoc />
    public string ProductName => shell.ProductName;

    /// <inheritdoc />
    public abstract string OptionsTypeName { get; }

    /// <inheritdoc />
    public abstract string CapabilitiesTypeName { get; }

    /// <inheritdoc />
    public abstract DatabaseText Text { get; }

    /// <inheritdoc />
    public string Title => shell.Title;

    /// <inheritdoc />
    public string TrimmedPath => shell.TrimmedPath;

    /// <inheritdoc />
    public string EscapedPath => shell.EscapedPath;

    /// <inheritdoc />
    public bool HasCustomPath => shell.HasCustomPath;

    /// <inheritdoc />
    public string? ApplicationPath => shell.ApplicationPath;

    /// <inheritdoc />
    public string? AuthorizationPolicy => shell.AuthorizationPolicy;

    /// <inheritdoc />
    public string? ScopePolicy => Values.ScopePolicy;

    /// <inheritdoc />
    public string? WritePolicy => Values.WritePolicy;

    /// <inheritdoc />
    public bool ReadOnly => shell.ReadOnly || Values.ReadOnly;

    /// <inheritdoc />
    /// <remarks>The switch that is on: the shell's when it is, else the module's - which is also the one a host reads to learn which switch exists.</remarks>
    public string ReadOnlyOptionName => shell.ReadOnly ? shell.ReadOnlyOptionName : ((IDatabaseCoreSettings) this).OptionName("ReadOnly");

    /// <inheritdoc />
    public TimeSpan RefreshInterval => shell.RefreshInterval;

    /// <inheritdoc />
    public abstract IReadOnlyList<StudioCapability> Capabilities { get; }

    /// <inheritdoc />
    public abstract bool IsConfigured(StudioCapability capability);

    /// <inheritdoc />
    public int DefaultPageSize => Values.DefaultPageSize;

    /// <inheritdoc />
    public int MaxPageSize => Values.MaxPageSize;

    /// <inheritdoc />
    public int MaxSqlConsoleRows => Values.MaxSqlConsoleRows;

    /// <inheritdoc />
    public int MaxInlineValueBytes => Values.MaxInlineValueBytes;

    /// <inheritdoc />
    public long ExactCountThreshold => Values.ExactCountThreshold;

    /// <inheritdoc />
    public TimeSpan QueryTimeout => Values.QueryTimeout;

    /// <inheritdoc />
    public abstract IReadOnlyList<string> BrowsableSchemas { get; }

    /// <inheritdoc />
    /// <remarks><see langword="null" />, no type hidden, unless a module with document types says otherwise.</remarks>
    public virtual Func<Type, bool>? IsDocumentTypeVisible => null;

    /// <inheritdoc />
    public abstract string DatabaseHomeRoute { get; }

    /// <inheritdoc />
    public abstract JsonCopyDialect JsonCopyDialect { get; }

    /// <inheritdoc />
    /// <remarks>
    /// "Source" once the host named a source - the only configurations with a source picker, and the ones where a host source's database picker, "Database", sits beside it - and otherwise
    /// <see langword="null" />, so that the descriptor's "Database" names the one data source in the unavailable and refusal sentences.
    /// </remarks>
    public string? SourceLabel => Values.NamedSources > 0 ? "Source" : null;
}
