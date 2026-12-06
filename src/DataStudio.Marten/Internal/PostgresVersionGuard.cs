using System.Reflection;
using System.Runtime.CompilerServices;

namespace DataStudio.Marten.Internal;

/// <summary>
/// Refuses to start the Marten module beside any DataStudio.Postgres, DataStudio.Postgres.Diagnostics, DataStudio (the shell), DataStudio.Database.Core, DataStudio.Database (the database kit) or DataStudio.JasperFx (the store kit) but its own build - including none at all.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> DataStudio.Marten and DataStudio.Postgres are one program split in two files: DataStudio.Postgres grants
/// DataStudio.Marten its internals, so DataStudio.Marten 2.0.0 beside DataStudio.Postgres 2.0.1 is a
/// <see cref="MissingMethodException" /> on the first internal signature that moved. The nuspec pins
/// <c>DataStudio.Postgres [&lt;version&gt;]</c> exactly (<c>DataStudio.Marten.csproj</c>), and NuGet enforces that pin
/// everywhere but one place: with <c>CentralPackageTransitivePinningEnabled</c> and a central
/// <c>PackageVersion</c> for DataStudio.Postgres at another version, SDK 10.0.402's resolver drops DataStudio.Postgres
/// from the graph without a diagnostic - a green build and a <see cref="FileNotFoundException" /> at startup
/// (measured by PS-0, 2026-10-20; closest upstream report NuGet/Home#14698). A host that silences NU1608 and
/// references another DataStudio.Postgres directly gets the other half: the wrong assembly, loaded.
/// </para>
/// <para>
/// <b>How it can run at all when DataStudio.Postgres is missing.</b> This type names no DataStudio.Postgres type, and
/// neither does the public <c>AddMarten</c> that calls it first: everything that does is behind a
/// <see cref="MethodImplOptions.NoInlining" /> method, so the JIT resolves none of it until this guard has
/// passed. The assembly is loaded by name, from a <see cref="MethodImplOptions.NoInlining" /> method of its own.
/// <c>PostgresVersionGuardTests</c> scans the IL of both to keep it that way, because in every test
/// host DataStudio.Postgres is present and a reference that crept in would break nothing there.
/// </para>
/// <para>
/// <b>What it compares.</b> The informational versions. The two packages are packed from one commit at one CHANGELOG
/// version, in Release, and SourceLink appends that commit after a <c>+</c>: when both assemblies are Release builds and
/// both carry one, the whole strings must match, so the same version packed from two commits is refused too. Otherwise -
/// a Debug build, where an IDE's incremental build after a commit legitimately leaves the two on different commits, or a
/// build from a tree with no git - only the part before the <c>+</c> is compared.
/// </para>
/// </remarks>
internal static class PostgresVersionGuard
{
    /// <summary>The Postgres module's assembly name: a string, never a type, for the reason in the remarks.</summary>
    internal const string PostgresAssemblyName = "DataStudio.Postgres";

    /// <summary>The engine's assembly name, checked the same way: a string, never a type.</summary>
    internal const string DiagnosticsAssemblyName = "DataStudio.Postgres.Diagnostics";

    /// <summary>The shell's assembly name (v2 step 3), checked the same way: a string, never a type.</summary>
    internal const string ShellAssemblyName = "DataStudio";

    /// <summary>The database core's assembly name, checked the same way: a string, never a type.</summary>
    internal const string DatabaseCoreAssemblyName = "DataStudio.Database.Core";

    /// <summary>The database kit's assembly name, checked the same way: a string, never a type.</summary>
    internal const string DatabaseKitAssemblyName = "DataStudio.Database";

    /// <summary>The store kit's assembly name, checked the same way: a string, never a type.</summary>
    internal const string StoreKitAssemblyName = "DataStudio.JasperFx";

    /// <summary>
    /// Throws unless the DataStudio.Postgres, DataStudio.Postgres.Diagnostics, DataStudio, DataStudio.Database.Core, DataStudio.Database and DataStudio.JasperFx this process loads are the builds this
    /// DataStudio.Marten was packed with.
    /// </summary>
    /// <exception cref="InvalidOperationException">Either is missing, or is another version.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Ensure() =>
        Ensure(typeof(PostgresVersionGuard).Assembly, LoadPostgres, LoadDiagnostics, LoadShell, LoadDatabaseCore, LoadDatabaseKit, LoadStoreKit);

    /// <summary>The check for DataStudio.Postgres alone, with the two assemblies supplied - a seam the tests use.</summary>
    /// <param name="martenAssembly">DataStudio.Marten's own assembly, whose version is the one required.</param>
    /// <param name="loadPostgres">Loads the Postgres module's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">DataStudio.Postgres is missing, or is another version.</exception>
    internal static void Ensure(Assembly martenAssembly, Func<Assembly> loadPostgres) =>
        EnsureAssembly(PostgresAssemblyName, "DataStudio.Marten", martenAssembly, loadPostgres);

    /// <summary>
    /// The whole check, with the three assemblies supplied - the seam the tests use: DataStudio.Postgres first, then the
    /// DataStudio.Postgres.Diagnostics it is built on, which DataStudio.Marten reaches through DataStudio.Postgres and names directly
    /// (the health export), and which a deployment can lack or skew in the same way.
    /// </summary>
    /// <param name="martenAssembly">DataStudio.Marten's own assembly, whose version is the one required.</param>
    /// <param name="loadPostgres">Loads the Postgres module's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDiagnostics">Loads the engine's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Either is missing, or is another version.</exception>
    internal static void Ensure(Assembly martenAssembly, Func<Assembly> loadPostgres, Func<Assembly> loadDiagnostics)
    {
        EnsureAssembly(PostgresAssemblyName, "DataStudio.Marten", martenAssembly, loadPostgres);
        EnsureAssembly(DiagnosticsAssemblyName, "DataStudio.Postgres", martenAssembly, loadDiagnostics);
    }

    /// <summary>
    /// The whole check, with the four assemblies supplied - the seam the tests use: DataStudio.Postgres, the engine, then the shell
    /// (<c>DataStudio</c>), which DataStudio.Marten reaches through DataStudio.Postgres and names directly (the layout, the rail and the JSON viewer are its).
    /// </summary>
    /// <param name="martenAssembly">DataStudio.Marten's own assembly, whose version is the one required.</param>
    /// <param name="loadPostgres">Loads the Postgres module's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDiagnostics">Loads the engine's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadShell">Loads the shell's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    internal static void Ensure(
        Assembly martenAssembly,
        Func<Assembly> loadPostgres,
        Func<Assembly> loadDiagnostics,
        Func<Assembly> loadShell)
    {
        Ensure(martenAssembly, loadPostgres, loadDiagnostics);
        EnsureAssembly(ShellAssemblyName, "DataStudio.Postgres", martenAssembly, loadShell);
    }

    /// <summary>
    /// The whole check, with the five assemblies supplied - the seam the tests use: DataStudio.Postgres, the engine, the shell, then the database core
    /// (<c>DataStudio.Database.Core</c>), which DataStudio.Marten names directly (the scope, the source seam and the log values are its) and a deployment can lack or skew in the same way.
    /// </summary>
    /// <param name="martenAssembly">DataStudio.Marten's own assembly, whose version is the one required.</param>
    /// <param name="loadPostgres">Loads the Postgres module's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDiagnostics">Loads the engine's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadShell">Loads the shell's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDatabaseCore">Loads the database core's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    internal static void Ensure(
        Assembly martenAssembly,
        Func<Assembly> loadPostgres,
        Func<Assembly> loadDiagnostics,
        Func<Assembly> loadShell,
        Func<Assembly> loadDatabaseCore)
    {
        Ensure(martenAssembly, loadPostgres, loadDiagnostics, loadShell);
        EnsureAssembly(DatabaseCoreAssemblyName, "DataStudio.Postgres", martenAssembly, loadDatabaseCore);
    }

    /// <summary>
    /// The whole check, with the six assemblies supplied - the seam the tests use: DataStudio.Postgres, the engine, the shell, the database core, then the database kit
    /// (<c>DataStudio.Database</c>), which DataStudio.Marten names directly (the scope selector, the browser and the rail are its) and a deployment can lack or skew in the same way.
    /// </summary>
    /// <param name="martenAssembly">DataStudio.Marten's own assembly, whose version is the one required.</param>
    /// <param name="loadPostgres">Loads the Postgres module's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDiagnostics">Loads the engine's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadShell">Loads the shell's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDatabaseCore">Loads the database core's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDatabaseKit">Loads the database kit's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    internal static void Ensure(
        Assembly martenAssembly,
        Func<Assembly> loadPostgres,
        Func<Assembly> loadDiagnostics,
        Func<Assembly> loadShell,
        Func<Assembly> loadDatabaseCore,
        Func<Assembly> loadDatabaseKit)
    {
        Ensure(martenAssembly, loadPostgres, loadDiagnostics, loadShell, loadDatabaseCore);
        EnsureAssembly(DatabaseKitAssemblyName, "DataStudio.Postgres", martenAssembly, loadDatabaseKit);
    }

    /// <summary>
    /// The whole check, with the seven assemblies supplied - the seam the tests use: DataStudio.Postgres, the engine, the shell, the database core, the database kit, then the store kit
    /// (<c>DataStudio.JasperFx</c>), which DataStudio.Marten names directly (the documents, streams, projections and tenants it shows are its) and a deployment can lack or skew in the same way.
    /// </summary>
    /// <param name="martenAssembly">DataStudio.Marten's own assembly, whose version is the one required.</param>
    /// <param name="loadPostgres">Loads the Postgres module's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDiagnostics">Loads the engine's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadShell">Loads the shell's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDatabaseCore">Loads the database core's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDatabaseKit">Loads the database kit's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadStoreKit">Loads the store kit's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    internal static void Ensure(
        Assembly martenAssembly,
        Func<Assembly> loadPostgres,
        Func<Assembly> loadDiagnostics,
        Func<Assembly> loadShell,
        Func<Assembly> loadDatabaseCore,
        Func<Assembly> loadDatabaseKit,
        Func<Assembly> loadStoreKit)
    {
        Ensure(martenAssembly, loadPostgres, loadDiagnostics, loadShell, loadDatabaseCore, loadDatabaseKit);
        EnsureAssembly(StoreKitAssemblyName, "DataStudio.Marten", martenAssembly, loadStoreKit);
    }

    /// <summary>One required assembly: loaded, and the same build as DataStudio.Marten's own.</summary>
    /// <param name="name">The required package, <c>DataStudio.Postgres</c>, <c>DataStudio.Postgres.Diagnostics</c>, <c>DataStudio</c>, <c>DataStudio.Database.Core</c>, <c>DataStudio.Database</c> or <c>DataStudio.JasperFx</c>.</param>
    /// <param name="bringer">The package whose reference brings it, which a host that removes its pin lets do so.</param>
    /// <param name="martenAssembly">DataStudio.Marten's own assembly, whose version is the one required.</param>
    /// <param name="load">Loads the required assembly; may throw <see cref="FileNotFoundException" />.</param>
    private static void EnsureAssembly(string name, string bringer, Assembly martenAssembly, Func<Assembly> load)
    {
        string? martenVersion = InformationalVersion(martenAssembly);
        string required = ReleaseVersion(martenVersion);
        Assembly loaded;

        try
        {
            loaded = load();
        }
        catch (FileNotFoundException e)
        {
            throw new InvalidOperationException(
                $"DataStudio.Marten {required} needs {name} {required} exactly, and this application was deployed " +
                $"without {name}. The usual cause is a central PackageVersion for {name} at another " +
                $"version under CentralPackageTransitivePinningEnabled: NuGet then drops {name} from the graph " +
                $"without a warning. The packages are released together: pin {name} to {required}, or remove " +
                $"its PackageVersion row and let {bringer} bring it.",
                e);
        }

        string? loadedVersion = InformationalVersion(loaded);
        bool bothRelease = IsReleaseBuild(martenAssembly) && IsReleaseBuild(loaded);

        if (SameBuild(martenVersion, loadedVersion, bothRelease))
        {
            return;
        }

        // The commits were compared: name them, since the release version may well be the same on both sides.
        bool commits = bothRelease && HasBuildMetadata(martenVersion) && HasBuildMetadata(loadedVersion);
        string shownRequired = commits ? martenVersion! : required;
        string shownFound = commits ? loadedVersion! : ReleaseVersion(loadedVersion);

        throw new InvalidOperationException(
            $"DataStudio.Marten {shownRequired} needs {name} {shownRequired} exactly, and found {name} " +
            $"{shownFound}. The packages are released together and must be upgraded together: a central " +
            $"PackageVersion or a PackageReference for {name} must say {required}, or be removed and let " +
            $"{bringer} bring it.");
    }

    /// <summary>
    /// Whether two informational versions name the same build. When both assemblies are Release builds and both carry
    /// build metadata - the <c>+&lt;commit&gt;</c> SourceLink appends - the whole strings must match, so two packed builds of
    /// one version from different commits are told apart. Otherwise the release versions (the part before the <c>+</c>)
    /// must match: a Debug build is a development tree, where an IDE's incremental build after a commit recompiles
    /// DataStudio.Marten with the new commit and leaves an unchanged DataStudio.Postgres with the old one, and that is not a skew.
    /// </summary>
    /// <param name="martenVersion">DataStudio.Marten's informational version.</param>
    /// <param name="loadedVersion">The loaded assembly's informational version.</param>
    /// <param name="bothRelease">Whether both assemblies say <c>[AssemblyConfiguration("Release")]</c>, as every pack does.</param>
    internal static bool SameBuild(string? martenVersion, string? loadedVersion, bool bothRelease) =>
        bothRelease && HasBuildMetadata(martenVersion) && HasBuildMetadata(loadedVersion)
            ? string.Equals(martenVersion, loadedVersion, StringComparison.Ordinal)
            : string.Equals(ReleaseVersion(martenVersion), ReleaseVersion(loadedVersion), StringComparison.Ordinal);

    /// <summary>Whether an assembly was built in the Release configuration, as every pack of the packages is.</summary>
    /// <param name="assembly">The assembly.</param>
    internal static bool IsReleaseBuild(Assembly assembly) =>
        string.Equals(
            assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration,
            "Release",
            StringComparison.OrdinalIgnoreCase);

    /// <summary>An assembly's informational version up to the <c>+</c>, or its assembly version without one.</summary>
    /// <param name="assembly">The assembly.</param>
    internal static string ReleaseVersion(Assembly assembly) => ReleaseVersion(InformationalVersion(assembly));

    /// <summary>An assembly's informational version as it carries it, or its assembly version when it has none.</summary>
    /// <param name="assembly">The assembly.</param>
    internal static string? InformationalVersion(Assembly assembly) =>
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? assembly.GetName().Version?.ToString();

    private static bool HasBuildMetadata(string? informationalVersion) =>
        informationalVersion?.Contains('+', StringComparison.Ordinal) == true;

    /// <summary>The part of an informational version before the <c>+</c> build metadata, or <c>?</c> for none.</summary>
    /// <param name="informationalVersion">The version as the assembly carries it.</param>
    internal static string ReleaseVersion(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion))
        {
            return "?";
        }

        int plus = informationalVersion.IndexOf('+', StringComparison.Ordinal);

        return plus < 0 ? informationalVersion : informationalVersion[..plus];
    }

    /// <summary>Loads the Postgres module by name - the one place its name meets the loader.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadPostgres() => Assembly.Load(new AssemblyName(PostgresAssemblyName));

    /// <summary>Loads the engine by name, for the same reason and from a method of its own.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadDiagnostics() => Assembly.Load(new AssemblyName(DiagnosticsAssemblyName));

    /// <summary>Loads the shell by name, for the same reason and from a method of its own.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadShell() => Assembly.Load(new AssemblyName(ShellAssemblyName));

    /// <summary>Loads the database core by name, for the same reason and from a method of its own.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadDatabaseCore() => Assembly.Load(new AssemblyName(DatabaseCoreAssemblyName));

    /// <summary>Loads the database kit by name, for the same reason and from a method of its own.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadDatabaseKit() => Assembly.Load(new AssemblyName(DatabaseKitAssemblyName));

    /// <summary>Loads the store kit by name, for the same reason and from a method of its own.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadStoreKit() => Assembly.Load(new AssemblyName(StoreKitAssemblyName));
}
