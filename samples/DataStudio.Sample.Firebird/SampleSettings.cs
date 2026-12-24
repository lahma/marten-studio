namespace DataStudio.Sample.Firebird;

/// <summary>What the command line and the environment asked of the sample.</summary>
/// <param name="ConnectionString"><c>SAMPLE_FIREBIRD</c>: a server that exists, or <see langword="null" /> to start a throwaway one.</param>
/// <param name="AllowDataGeneration"><c>--allow-data-generation</c> (or <c>Sample:AllowDataGeneration</c>): the sample may write to a configured server.</param>
/// <param name="DatabaseFile"><c>--file</c> (or <c>SAMPLE_FIREBIRD_FILE</c>): a database file whose copy the throwaway server opens, or <see langword="null" />.</param>
/// <param name="Image"><c>DATASTUDIO_FIREBIRD_IMAGE</c>: the image of the throwaway server, or <see langword="null" /> when none is named.</param>
/// <param name="Traffic"><c>Sample:Traffic</c>: whether the sample keeps its database busy while it runs.</param>
/// <param name="ConsoleLogin"><c>Sample:ConsoleLogin</c>: whether the SQL console runs as a login that may only select.</param>
/// <param name="Rows"><c>Sample:Rows</c>: the rows of the largest table.</param>
internal sealed record SampleSettings(
    string? ConnectionString,
    bool AllowDataGeneration,
    string? DatabaseFile,
    string? Image,
    bool Traffic,
    bool ConsoleLogin,
    int Rows)
{
    /// <summary>The bare switch that lets the sample write to a configured server.</summary>
    public const string AllowDataGenerationArgument = "--allow-data-generation";

    /// <summary>The switch that names a database file to look into.</summary>
    public const string FileArgument = "--file";

    private const string AllowDataGenerationKey = "Sample:AllowDataGeneration";

    // Not "file": the environment is read as configuration too, and a variable of that name is somebody else's.
    private const string FileKey = "Sample:File";

    /// <summary>The rows of the largest table when nothing says another number.</summary>
    public const int DefaultRows = 200_000;

    /// <summary>
    /// The command line the host builder is handed: the sample's own switches under their keys, and the bare one written as a pair. .NET's command-line configuration reads a <c>--key</c> with no <c>=</c> as the first half
    /// of a pair and takes the argument after it as its value, so a bare switch would silently swallow, say, <c>--Sample:Traffic=false</c>.
    /// </summary>
    /// <param name="args">The process's command line.</param>
    public static string[] HostArguments(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        return [.. args.Select(static x =>
            string.Equals(x, AllowDataGenerationArgument, StringComparison.OrdinalIgnoreCase) ? "--" + AllowDataGenerationKey + "=true"
            : string.Equals(x, FileArgument, StringComparison.OrdinalIgnoreCase) ? "--" + FileKey
            : x.StartsWith(FileArgument + "=", StringComparison.OrdinalIgnoreCase) ? "--" + FileKey + x[FileArgument.Length..]
            : x)];
    }

    /// <summary>Reads the settings.</summary>
    /// <param name="configuration">The host's configuration: environment variables and command line, the latter through <see cref="HostArguments" />.</param>
    /// <exception cref="InvalidOperationException">Both a server's database and a file were named.</exception>
    public static SampleSettings Read(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        string? connectionString = configuration["SAMPLE_FIREBIRD"];
        string? file = configuration[FileKey] is { Length: > 0 } named ? named : configuration["SAMPLE_FIREBIRD_FILE"];
        string? image = configuration["DATASTUDIO_FIREBIRD_IMAGE"];

        if (!string.IsNullOrWhiteSpace(connectionString) && !string.IsNullOrWhiteSpace(file))
        {
            throw new InvalidOperationException("SAMPLE_FIREBIRD names a database of a server and --file (SAMPLE_FIREBIRD_FILE) names a file: give the sample one of them.");
        }

        return new SampleSettings(
            string.IsNullOrWhiteSpace(connectionString) ? null : connectionString,
            configuration.GetValue<bool>(AllowDataGenerationKey),
            string.IsNullOrWhiteSpace(file) ? null : file,
            string.IsNullOrWhiteSpace(image) ? null : image,
            configuration.GetValue("Sample:Traffic", true),
            configuration.GetValue("Sample:ConsoleLogin", true),
            Math.Max(1, configuration.GetValue("Sample:Rows", DefaultRows)));
    }
}
