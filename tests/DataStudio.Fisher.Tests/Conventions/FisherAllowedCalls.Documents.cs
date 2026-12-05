namespace DataStudio.Fisher.Tests.Conventions;

/// <summary>
/// The calls each area's gated writes may make, one file an area (the packet that owns the area owns the file), composed into <see cref="FisherStorageEnsuringCallTests" />'s allow-list so that
/// no two packets edit one file.
/// </summary>
internal static partial class FisherAllowedCalls
{
    /// <summary>
    /// The Documents area's gated writes: the outermost type that makes each call (full name), the member it calls, the type that declares it (its name) and what gates it, as
    /// <see cref="FisherStorageEnsuringCallTests" />'s own list is written. Empty until the area's packet adds its entries; the area's packet owns this file and no other.
    /// </summary>
    public static (string Type, string Member, string Target, string Needs)[] Documents => [];
}
