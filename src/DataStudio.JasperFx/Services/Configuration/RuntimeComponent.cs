namespace DataStudio.StoreKit.Services.Configuration;

/// <summary>
/// A package whose resolved version the studio reports, and that a light-up probe can name: an open name, so a store module lists the packages of its own stack (the kit names only the two every
/// store module brings, JasperFx and JasperFx.Events; a module adds its own as static members of this type).
/// </summary>
/// <param name="Name">The package's own name, as NuGet spells it.</param>
internal readonly record struct RuntimePackage(string Name)
{
    /// <summary><c>JasperFx</c>, which every store library brings.</summary>
    public static RuntimePackage JasperFx { get; } = new("JasperFx");

    /// <summary><c>JasperFx.Events</c>, which every store library brings - the async daemon lives here.</summary>
    public static RuntimePackage JasperFxEvents { get; } = new("JasperFx.Events");

    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>One package as this process resolved it.</summary>
/// <param name="Package">Which package.</param>
/// <param name="Name">The package's own name, as NuGet spells it.</param>
/// <param name="Version">
/// The version it was built as, read from the assembly's informational version and cut at its first
/// <c>+</c> or <c>-</c>; <see langword="null" /> when the assembly carries none the studio can read.
/// </param>
/// <param name="InformationalVersion">The informational version exactly as the assembly carries it.</param>
internal sealed record RuntimeComponent(RuntimePackage Package, string Name, Version? Version, string? InformationalVersion)
{
    /// <summary>The version for a person: three parts, or "unknown".</summary>
    public string DisplayVersion => Version is null ? "unknown" : RuntimeVersions.Format(Version);
}

/// <summary>How the kit writes a package's version.</summary>
internal static class RuntimeVersions
{
    /// <summary>A version in the three parts NuGet prints.</summary>
    internal static string Format(Version version) =>
        version.Build >= 0
            ? version.ToString(3)
            : version.ToString(2);
}
