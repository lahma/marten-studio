namespace DataStudio.Wolverine.Services;

/// <summary>
/// The Wolverine module's own sentences (D49, D57): the shell's <c>StudioText</c> does not change, so none of its words are borrowed. One place, so
/// that a rename of the product is one edit, pinned by <c>WolverineWordsTests</c>.
/// </summary>
internal static class WolverineText
{
    /// <summary>The module's key: its audit scope kind, and its segment under the studio's mount.</summary>
    public const string Key = "wolverine";

    /// <summary>The module's name: the rail's credit line, the chip's headings and the front page's tile.</summary>
    public const string ProductName = "Wolverine";

    /// <summary>The title of the module's rail section.</summary>
    public const string RailSection = "Wolverine";

    /// <summary>The label of the rail's first entry, the message stores page.</summary>
    public const string MessageStoresLabel = "Message stores";

    /// <summary>The durable audit events the Wolverine module logs, as the Activity page's footer names them: 9700 to 9704, see D57.</summary>
    public const string AuditEventIds = "9700-9704";

    /// <summary>The capability chip's group name, under the module's: <c>Wolverine: writes</c>.</summary>
    public const string CapabilitiesGroup = "writes";

    /// <summary>What the shell's front page says under the module's name.</summary>
    public const string Summary = "Dead letters, stuck and scheduled messages, and nodes of the application's Wolverine message stores.";

    /// <summary>The sentence the anonymous banner adds after the shell's own.</summary>
    public const string ExposedSentence =
        "The Wolverine pages show the message stores of this application's Wolverine: their counts, dead letters with their headers "
        + "and bodies, stuck and scheduled messages, nodes and agents, and the handlers it knows.";

    /// <summary>What the module says when the host has no Wolverine, in place of its stores.</summary>
    public const string NoWolverine = "This application has no Wolverine, so there are no message stores to show.";

    /// <summary>What the module says before the host has started, in place of its stores: Wolverine has not found them yet.</summary>
    public const string NotStarted = "Wolverine has not started yet, so its message stores are not known. Try again once the application is running.";

    /// <summary>The validation failure of a null <c>WolverineModuleOptions.Capabilities</c>.</summary>
    public const string CapabilitiesNull =
        "WolverineModuleOptions.Capabilities cannot be null: use new WolverineCapabilities() for none, or WolverineCapabilities.All()";

    /// <summary>The validation failure of a <c>WolverineModuleOptions.QueryTimeout</c> out of its bounds.</summary>
    public const string QueryTimeoutOutOfBounds = "WolverineModuleOptions.QueryTimeout must be between one second and ten minutes";

    /// <summary>The master switch's option, as a host writes it: named by the chip while the switch is on.</summary>
    public const string ReadOnlyOption = "WolverineModuleOptions.ReadOnly";

    /// <summary>The one-line opt-in that turns every capability on, as a host writes it.</summary>
    public const string AllCapabilitiesOption = "WolverineCapabilities.All()";

    /// <summary>The option that switches the replay capability on, as a host writes it.</summary>
    public const string ReplayDeadLettersOption = "WolverineModuleOptions.Capabilities.ReplayDeadLetters";

    /// <summary>The option that switches the discard capability on, as a host writes it.</summary>
    public const string DiscardDeadLettersOption = "WolverineModuleOptions.Capabilities.DiscardDeadLetters";

    /// <summary>The refusal of an application deployed without the shell the module needs.</summary>
    /// <param name="version">DataStudio.Wolverine's own release version.</param>
    /// <param name="required">The version of the shell the module needs.</param>
    public static string ShellNotDeployed(string version, string required) =>
        $"DataStudio.Wolverine {version} needs DataStudio {required} exactly, and this application was deployed " +
        $"without DataStudio. The usual cause is a central PackageVersion for DataStudio at another " +
        $"version under CentralPackageTransitivePinningEnabled: NuGet then drops DataStudio from the graph " +
        $"without a warning. The packages are released together: pin DataStudio to {required}, or remove " +
        $"its PackageVersion row and let DataStudio.Wolverine bring it.";

    /// <summary>The refusal of a shell that is not the module's own build.</summary>
    /// <param name="version">DataStudio.Wolverine's own version, as far as it was compared.</param>
    /// <param name="shown">The version of the shell the module needs, as far as it was compared.</param>
    /// <param name="found">The version of the shell that was found.</param>
    /// <param name="required">The release version of the shell the module needs.</param>
    public static string ShellVersionMismatch(string version, string shown, string found, string required) =>
        $"DataStudio.Wolverine {version} needs DataStudio {shown} exactly, and found DataStudio " +
        $"{found}. The packages are released together and must be upgraded together: a central " +
        $"PackageVersion or a PackageReference for DataStudio must say {required}, or be removed and let " +
        $"DataStudio.Wolverine bring it.";

    /// <summary>The refusal of a Wolverine below the module's floor or of another major version, naming the version found and the range accepted.</summary>
    /// <param name="version">DataStudio.Wolverine's own release version.</param>
    /// <param name="found">The version of Wolverine that was found.</param>
    /// <param name="range">The versions accepted, as a NuGet range.</param>
    /// <param name="floor">The lowest version accepted.</param>
    /// <param name="major">The major version accepted.</param>
    public static string WolverineRefusal(string version, string found, string range, string floor, string major) =>
        $"DataStudio.Wolverine {version} reads Wolverine's message stores with WolverineFx {range}, and this application uses Wolverine {found}. " +
        $"Use a WolverineFx {floor} or later of major version {major} for this Data Studio.";

    /// <summary>The startup problem of a build that carries no Wolverine floor: a defect of the package.</summary>
    /// <param name="metadataKey">The key of the assembly metadata the floor is written under.</param>
    /// <param name="shown">What the metadata says, quoted, or <c>missing</c>.</param>
    public static string FloorMissing(string metadataKey, string shown) =>
        $"DataStudio.Wolverine was built without its Wolverine floor ({metadataKey} is {shown}); this is a defect of the package.";
}
