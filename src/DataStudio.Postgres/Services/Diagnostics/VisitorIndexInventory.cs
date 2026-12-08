using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Services.Sources;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataStudio.Postgres.Services.Diagnostics;

/// <summary>The indexes section as one visitor may be given it, or the sentence that says why not.</summary>
/// <param name="Section">The section, or <see langword="null" /> when it is withheld or the database is not one this visitor is shown.</param>
/// <param name="Withheld">Why the whole section is withheld (the Health page's database-wide gate), or <see langword="null" />.</param>
/// <param name="GatedSchemas">Why the indexes of some tables are left out (the database browser's schema gate), or <see langword="null" />.</param>
internal sealed record VisitorIndexesView(PostgresIndexesSection? Section, string? Withheld, string? GatedSchemas)
{
    /// <summary>A visitor shown nothing: the page's refusal or a database that is not there says it already.</summary>
    public static VisitorIndexesView None { get; } = new(null, null, null);
}

/// <summary>The indexes section for one visitor: an interface so the snapshot download can be built over a fake in a component test (D12).</summary>
internal interface IVisitorIndexInventory
{
    /// <summary>The indexes of the scope's database as this visitor may be given them.</summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<VisitorIndexesView> GetAsync(StudioScope scope, CancellationToken cancellationToken = default);
}

/// <summary>
/// The indexes section of the studio's snapshot download, through the pages' gates and never the diagnostics API's (packet 760-IX).
/// </summary>
/// <remarks>
/// <para>
/// <b>The Health page's gate for the whole database</b> (<see cref="HealthGate.Database" />, D29): the section is the regular sweep's
/// own index read, so it is shown where the sweep's report is shown for the database as a whole - the store policy asked with
/// <c>TenantId = null</c> - and a visitor short of it is a <c>withheld</c> entry carrying the page's sentence.
/// </para>
/// <para>
/// <b>Names follow D27, as the Storage page's do.</b> A table in a schema the database browser withholds from this visitor
/// (<see cref="DatabaseAccess.GateAsync" />, never <c>ObjectGateAsync</c>: every screen but the browser takes the gate where only
/// <c>BrowseDatabase</c> opens anything) has its indexes left out and counted; a hidden document type's table is absent.
/// </para>
/// <para>
/// <b>A definition is structure</b>, as the database browser shows it: no capability of its own, and each definition and column text
/// goes through the gate's mask so a withheld schema's name in it is blanked. When the gate cannot be read, every table in a schema
/// beyond the source's own is left out and every definition is replaced by a sentence (fail closed).
/// </para>
/// <para>
/// <b>It starts nothing.</b> It asks the regular sweep the Health report has just been given from the same cache
/// (<see cref="HealthSweepCache.GetAsync" />), reads no statement, and records no audit entry: a list of indexes is the Schema screen's
/// kind of structure, not another session's activity.
/// </para>
/// </remarks>
internal sealed class VisitorIndexInventory : IVisitorIndexInventory
{
    /// <summary>What a definition says when the schema gate could not be read for this visitor, so no name in it could be masked.</summary>
    public const string DefinitionNotShown = "(not shown: the schema gate could not be read for you)";

    private readonly IStudioSettings settings;
    private readonly StudioSourceResolver resolver;
    private readonly StudioAuthorization authorization;
    private readonly StudioCapabilityGuard capabilities;
    private readonly HealthSweepCache cache;
    private readonly IServiceProvider services;
    private readonly ILogger<VisitorIndexInventory> logger;

    public VisitorIndexInventory(
        IStudioSettings settings,
        StudioSourceResolver resolver,
        StudioAuthorization authorization,
        StudioCapabilityGuard capabilities,
        HealthSweepCache cache,
        IServiceProvider services,
        ILogger<VisitorIndexInventory> logger)
    {
        this.settings = settings;
        this.resolver = resolver;
        this.authorization = authorization;
        this.capabilities = capabilities;
        this.cache = cache;
        this.services = services;
        this.logger = logger;
    }

    /// <inheritdoc />
    public async Task<VisitorIndexesView> GetAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        ResolvedSource resolved;

        try
        {
            resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is StudioNotAuthorizedException or KeyNotFoundException or StudioStoreUnavailableException)
        {
            // The Health report refused the same scope first, and the snapshot is then nothing but that refusal.
            return VisitorIndexesView.None;
        }

        // The store by its registered key and the database by its identity, as the Health report asks (D29).
        ResolvedSource whole = resolved with { Scope = new StudioScope(resolved.Source.Key, resolved.Target.Identity, null) };
        HealthVisitorGate gate = new(settings, authorization, capabilities, whole.Scope);

        if (!await gate.PassesAsync(HealthGate.Database).ConfigureAwait(false))
        {
            return new VisitorIndexesView(null, gate.WhyNot(HealthGate.Database), null);
        }

        // The regular sweep the Health report was just given: cached, so no second sweep (never one the visitor did not start).
        HealthSweep regular = await cache.GetAsync(whole, HealthSweepKind.Regular, scope.DatabaseId, cancellationToken).ConfigureAwait(false);

        DatabaseGate? browser = await BrowserGateAsync(whole, cancellationToken).ConfigureAwait(false);

        return ViewOf(regular, browser);
    }

    /// <summary>
    /// What this visitor is given of the regular sweep, once the Health page's gate has passed and the database browser's gate was
    /// asked: the section through <see cref="For" />, and the sentence that says tables were left out. Everything
    /// <see cref="GetAsync" /> decides about the content is here, so a test that calls it sees it.
    /// </summary>
    /// <param name="sweep">The regular sweep.</param>
    /// <param name="browser">The database browser's gate for this visitor, or <see langword="null" /> when it could not be read.</param>
    internal VisitorIndexesView ViewOf(HealthSweep sweep, DatabaseGate? browser)
    {
        IndexInventoryResult result = For(sweep, browser, settings.IsDocumentTypeVisible);

        return new VisitorIndexesView(result.Section, null, result.TablesWithheld == 0 ? null : GatedReason(result.TablesWithheld, browser is not null));
    }

    /// <summary>
    /// The section of <paramref name="sweep" /> as the visitor whose database browser gate is <paramref name="browser" /> may be given
    /// it: the one method the download and its tests share. A table whose schema the gate withholds is left out and counted; a
    /// definition and each column pass through the gate's mask; the judged set's coverage sentence is the whole one only past the
    /// gate (D27, G1M F6, H1b); with no gate to ask, every one of them fails closed.
    /// </summary>
    /// <param name="sweep">The regular sweep.</param>
    /// <param name="browser">The database browser's gate for this visitor, or <see langword="null" /> when it could not be read.</param>
    /// <param name="visibleType">The host's document-type filter, or <see langword="null" />: a hidden type's table is absent.</param>
    internal static IndexInventoryResult For(HealthSweep sweep, DatabaseGate? browser, Func<Type, bool>? visibleType)
    {
        (Func<StudioTable, bool> mayName, Func<string, string> redact) = Screen(browser);

        return IndexInventory.FromSweep(sweep, mayName, redact, visibleType, CoverageFor(browser));
    }

    /// <summary>
    /// What this visitor's schema gate lets through (D27, as the Storage page applies it): whether a table may be named - one whose
    /// <see cref="StudioTable.GatedSchemas" /> the gate withholds may not, and with no gate to ask neither may any table beyond the
    /// source's own schemas - and how a definition's or a column's text is masked: a withheld schema's name blanked by the gate, and
    /// with no gate to ask the whole text replaced (<see cref="DefinitionNotShown" />).
    /// </summary>
    /// <param name="browser">The database browser's gate for this visitor, or <see langword="null" /> when it could not be read.</param>
    private static (Func<StudioTable, bool> MayName, Func<string, string> Redact) Screen(DatabaseGate? browser)
    {
        if (browser is not { } gate)
        {
            return (static table => table.GatedSchemas.Count == 0, static _ => DefinitionNotShown);
        }

        return (table => !table.GatedSchemas.Any(gate.IsWithheld), text => gate.Redact(text) ?? text);
    }

    /// <summary>
    /// Which of the judged set's coverage sentences this visitor is told, as the Storage page tells it (G1M F6, H1b): how many tables
    /// the set leaves out counts the tables in schemas only <c>BrowsableSchemas</c> admits, which is the database browser's to show, so
    /// the whole sentence goes to a visitor past the browser's gate (<see cref="DatabaseGate.IsOpen" />) and the own schemas' alone to
    /// anyone else - a gate that is shut, or one that could not be read (fail closed).
    /// </summary>
    /// <param name="browser">The database browser's gate for this visitor, or <see langword="null" /> when it could not be read.</param>
    private static Func<IStudioTableSet, string?> CoverageFor(DatabaseGate? browser)
    {
        if (browser is { IsOpen: true })
        {
            return static set => set.Coverage;
        }

        return static set => set.OwnSchemasCoverage;
    }

    /// <summary>
    /// Why <paramref name="count" /> tables' indexes are left out - the database browser's gate, naming what it needs, or a gate that
    /// could not be read for this visitor: the Storage page's sentence (<c>StorageService.WithheldReason</c>), said for indexes.
    /// </summary>
    /// <param name="count">How many tables.</param>
    /// <param name="gateRead">Whether the gate was read, and said no.</param>
    internal string GatedReason(int count, bool gateRead)
    {
        string which = count == 1
            ? "The indexes of 1 table are left out: it sits"
            : "The indexes of " + SessionText.Number(count) + " tables are left out: they sit";

        return gateRead
            ? which + " in a schema the database browser does not show you (it needs " + settings.CapabilityOption(StudioCapability.BrowseDatabase)
              + ", the write policy and a BrowsableSchemas entry for that schema)."
            : which + " in a schema outside " + settings.Text.SourcePossessive + " own, which could not be checked against the database "
              + "browser's gate for you.";
    }

    /// <summary>The database browser's gate for this visitor and the database as a whole, or <see langword="null" /> when it cannot be read.</summary>
    private async Task<DatabaseGate?> BrowserGateAsync(ResolvedSource whole, CancellationToken cancellationToken)
    {
        if (services.GetService<DatabaseAccess>() is not { } access)
        {
            return null;
        }

        try
        {
            DatabaseGateRead read = await access.GateAsync(whole.Scope, whole, cancellationToken).ConfigureAwait(false);
            return read.Succeeded ? read.Gate : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(exception, "Data Studio could not read the schema gate to name the indexes of {DatabaseId}", whole.Target.Identity);
            }

            return null;
        }
    }
}
