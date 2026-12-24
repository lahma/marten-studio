using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Settings;

namespace DataStudio.Firebird.Services.Health;

/// <summary>The one area of the Firebird module's checks: letter <c>F</c>, described in <c>docs/health/firebird.md</c>.</summary>
internal static class FirebirdHealthAreas
{
    /// <summary>The area.</summary>
    public static HealthAreaInfo Firebird { get; } = new('F', "Firebird", "firebird.md", 0)
    {
        Name = "Firebird",
        DocsRoot = HealthDocs.RootOf(typeof(FirebirdHealthAreas)),
    };

    /// <summary>The table the registry reads its code letters, areas and docs addresses from.</summary>
    public static HealthAreaTable Table { get; } = new(Firebird);
}

/// <summary>The metadata of a Firebird health check.</summary>
/// <param name="code">The code: <c>F</c> and two digits.</param>
/// <param name="tier">What it costs.</param>
/// <param name="title">What it looks for, which is also its docs heading.</param>
[AttributeUsage(AttributeTargets.Class)]
internal sealed class FirebirdHealthCheckAttribute(string code, HealthCostTier tier, string title) : HealthCheckAttributeBase(code, tier, title)
{
    /// <inheritdoc />
    public override HealthAreaInfo AreaInfo => FirebirdHealthAreas.Firebird;
}

/// <summary>The Firebird module's checks, found in the assemblies its descriptor names.</summary>
internal sealed class FirebirdHealthRegistry : HealthRegistry
{
    /// <summary>The registry of the module <paramref name="descriptor" /> describes.</summary>
    /// <param name="descriptor">The module's descriptor.</param>
    public FirebirdHealthRegistry(DiagnosticsDescriptor descriptor)
        : base(FirebirdHealthAreas.Table, DiscoverAll(Entries(descriptor)), NoStudioRuntime.Instance)
    {
    }

    private static IEnumerable<StudioHealthCheckAssembly> Entries(DiagnosticsDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return descriptor.HealthCheckAssemblies;
    }
}

/// <summary>
/// The pages of Firebird's own documentation a finding links to, beside the studio's page about the check. They are the 5.0 reference and the tools' manuals,
/// which cover 3.0 and 4.0 for what these checks ask.
/// </summary>
internal static class FirebirdReferences
{
    private const string Gfix = "https://firebirdsql.org/file/documentation/html/en/firebirddocs/gfix/firebird-gfix.html";
    private const string Tables = "https://firebirdsql.org/file/documentation/chunk/en/refdocs/fblangref50/fblangref50-ddl-table.html";
    private const string Indexes = "https://firebirdsql.org/file/documentation/chunk/en/refdocs/fblangref50/fblangref50-ddl-index.html";
    private const string Language = "https://firebirdsql.org/file/documentation/html/en/refdocs/fblangref50/firebird-50-language-reference.html";

    /// <summary>Sweeping by hand, which moves the oldest transaction on.</summary>
    public static HealthReference Sweep { get; } = new("Firebird: sweeping with gfix", Gfix + "#gfix-housekeeping-manual-sweep");

    /// <summary>The sweep interval.</summary>
    public static HealthReference SweepInterval { get; } = new("Firebird: the sweep interval", Gfix + "#gfix-housekeeping-sweep");

    /// <summary>The limit on a table's versions.</summary>
    public static HealthReference RecordFormats { get; } = new("Firebird: ALTER TABLE and its 255 changes", Tables + "#fblangref50-ddl-tbl-alter");

    /// <summary>Locking a database for a file backup.</summary>
    public static HealthReference BackupState { get; } = new(
        "Firebird: locking and unlocking with nbackup", "https://firebirdsql.org/file/documentation/html/en/firebirddocs/nbackup/firebird-nbackup.html#nbackup-lock-unlock");

    /// <summary>Forced writes.</summary>
    public static HealthReference ForcedWrites { get; } = new("Firebird: the database's write mode", Gfix + "#gfix-sync");

    /// <summary>Switching an index on.</summary>
    public static HealthReference AlterIndex { get; } = new("Firebird: ALTER INDEX", Indexes + "#fblangref50-ddl-idx-altridx");

    /// <summary>Indexes.</summary>
    public static HealthReference Index { get; } = new("Firebird: indexes", Indexes);

    /// <summary>An index's selectivity.</summary>
    public static HealthReference Statistics { get; } = new("Firebird: SET STATISTICS", Indexes + "#fblangref50-ddl-idx-setsttstcs");

    /// <summary>Constraints of a table.</summary>
    public static HealthReference Constraints { get; } = new("Firebird: tables and their constraints", Tables);

    /// <summary>Switching a trigger on.</summary>
    public static HealthReference AlterTrigger { get; } = new("Firebird: ALTER TRIGGER", Language + "#fblangref50-ddl-trgr-alter");

    /// <summary>Logins and what they may do.</summary>
    public static HealthReference Security { get; } = new("Firebird: security and privileges", Language + "#fblangref50-security");

    /// <summary>Wire encryption.</summary>
    public static HealthReference WireCrypt { get; } = new(
        "Firebird: WireCrypt", "https://firebirdsql.org/docs/html/en/refdocs/fbconf/firebird-configuration-reference.html#fbconf-wire-crypt");
}
