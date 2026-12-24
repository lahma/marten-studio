namespace DataStudio.Tests.Browser;

/// <summary>What a sample's pages do that differs between the samples, with the defaults most share.</summary>
/// <remarks>Data a suite's sample says and <see cref="StudioPage" /> reads: the harness never asks which suite is running.</remarks>
internal sealed record SampleConventions
{
    /// <summary>
    /// Whether the pages a walk opens carry the studio's scope (<c>store=</c>) in their address, which <see cref="StudioPage.GoAsync" /> then waits for as the proof that the circuit
    /// attached and rewrote it.
    /// </summary>
    public bool ScopeInUrl { get; init; } = true;

    /// <summary>
    /// Whether the landing page goes on after the user's name with the scopes they have (<c>Signed in as admin with ...</c>). A sample that does not ends the sentence with the name.
    /// </summary>
    public bool LandingNamesScopes { get; init; } = true;
}

/// <summary>
/// A sample a browser drives: where it listens, where it mounts the studio and what it has logged. Each suite's own class derives from this one and keeps what is its own, how the
/// process is started.
/// </summary>
internal abstract class SampleSiteBase
{
    /// <summary>Where the host is listening, as an absolute URI with a trailing slash.</summary>
    public abstract Uri BaseAddress { get; }

    /// <summary>Everything the host has written to stdout and stderr, for a failure message.</summary>
    public abstract string Log { get; }

    /// <summary>The path the studio is mounted at, with a leading slash and no trailing one.</summary>
    public virtual string StudioPath => "/studio";

    /// <summary>The host's process id, so a failure can say which process it was talking about, or <see langword="null" /> when the suite's process does not say.</summary>
    public virtual int? ProcessId => null;

    /// <summary><see cref="ProcessId" /> as a failure message adds it after "sample host", or nothing.</summary>
    public string ProcessNote => ProcessId is int id ? " (pid " + id + ")" : string.Empty;

    /// <summary>What this sample's pages do differently.</summary>
    public virtual SampleConventions Conventions { get; } = new();

    /// <summary>The module's segment under the mount, for a suite whose walks are about one module, or <see langword="null" />.</summary>
    protected virtual string? Module => null;

    /// <summary>
    /// The tail of <see cref="Log" />, which is the part a failure is about.
    /// </summary>
    /// <param name="lines">How many lines to keep.</param>
    /// <remarks>
    /// The whole log of a host that has served a Blazor page is thousands of lines of request logging,
    /// and a test failure that prints all of it buries the assertion that failed.
    /// </remarks>
    public string LogTail(int lines = 60)
    {
        string[] all = Log.Split('\n');

        return string.Join('\n', all.Skip(Math.Max(0, all.Length - lines)));
    }

    /// <summary>An absolute URL under this host.</summary>
    /// <param name="relative">A root-relative path, with or without a leading slash.</param>
    public string Url(string relative) => new Uri(BaseAddress, relative.TrimStart('/')).AbsoluteUri;

    /// <summary>An absolute URL under the studio's mount path.</summary>
    /// <param name="relative">A studio-relative path such as <c>activity</c>, or empty for the front page.</param>
    public string StudioUrl(string relative = "") =>
        Url(relative.Length == 0 ? StudioPath : StudioPath + "/" + relative.TrimStart('/'));

    /// <summary>An absolute URL under the suite's one module: <c>studio/{module}/</c> and <paramref name="relative" />.</summary>
    /// <param name="relative">A module-relative path such as <c>database</c>; empty for the module's overview.</param>
    public string ModuleUrl(string relative = "") =>
        Under(Module ?? throw new InvalidOperationException("This suite's sample has no one module; address the page with StudioUrl."), relative);

    /// <summary>An absolute URL under <paramref name="module" />'s segment of the studio.</summary>
    /// <param name="module">The module's segment.</param>
    /// <param name="relative">A module-relative path, or empty for the module's overview.</param>
    protected string Under(string module, string relative) =>
        StudioUrl(relative.Length == 0 ? module : module + "/" + relative.TrimStart('/'));
}
