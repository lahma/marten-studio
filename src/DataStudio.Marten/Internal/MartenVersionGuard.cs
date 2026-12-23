using System.Runtime.CompilerServices;

using global::Marten;

using DataStudio.Internal;

namespace DataStudio.Marten.Internal;

/// <summary>
/// Refuses to start the Marten module on a Marten later than 10, and says what to do instead (#103).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> Data Studio 3 is built against Marten 10 and its package accepts Marten from 10.0.0 up to, and not including, 11.0.0 (the nuspec says so,
/// <c>Directory.Packages.props</c>), but NU1608 is only a warning and a host can take another Marten major through its own reference, and the studio would
/// then start and fail at an arbitrary call with a <see cref="MissingMethodException" />. One build of the Marten module cannot serve two
/// majors. A Marten below 10 is not a case the guard can meet: NU1605 refuses the restore, and the binder refuses a Marten 9 assembly (its version is below the one this build references) before any method naming a Marten type runs.
/// </para>
/// <para>
/// <b>How it is checked.</b> The loaded Marten assembly's version, read through a type that exists in both majors
/// (<see cref="IDocumentStore" />) and compared by major. The method is <see cref="MethodImplOptions.NoInlining" />, as
/// <see cref="PostgresVersionGuard" /> is, and runs from the public <c>AddMarten</c> and <c>AddMartenDiagnostics</c> right after it.
/// </para>
/// </remarks>
internal static class MartenVersionGuard
{
    /// <summary>The one Marten major this build supports.</summary>
    internal const int SupportedMajor = 10;

    /// <summary>Throws when the Marten this process loaded is later than Marten 10.</summary>
    /// <exception cref="InvalidOperationException">Marten is 11 or later.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Ensure() =>
        Ensure(typeof(IDocumentStore).Assembly.GetName().Version, ModuleVersionGuard.ReleaseVersion(typeof(MartenVersionGuard).Assembly));

    /// <summary>The check with the loaded Marten version and the studio's own supplied - the seam the tests use.</summary>
    /// <param name="marten">The loaded Marten assembly's version; <see langword="null" /> passes.</param>
    /// <param name="ownVersion">The studio's own release version, as the message names it.</param>
    /// <exception cref="InvalidOperationException">Marten is 11 or later.</exception>
    internal static void Ensure(Version? marten, string ownVersion)
    {
        if (marten is null || marten.Major <= SupportedMajor)
        {
            return;
        }

        throw new InvalidOperationException(Refusal(marten, ownVersion));
    }

    /// <summary>The sentence the refusal says.</summary>
    /// <param name="marten">The loaded Marten version.</param>
    /// <param name="ownVersion">The studio's own release version.</param>
    internal static string Refusal(Version marten, string ownVersion) =>
        $"Data Studio {ownVersion} supports Marten {SupportedMajor}, and this application uses Marten {marten.Major}.{marten.Minor}.{Math.Max(marten.Build, 0)}. "
        + "Marten 11 and later need a later Data Studio.";
}
