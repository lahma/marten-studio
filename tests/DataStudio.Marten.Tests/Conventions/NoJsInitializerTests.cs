namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The package ships no Blazor JS initializer, and the shell loads its script itself. Issue #2.
/// </summary>
/// <remarks>
/// <para>
/// A file named <c>*.lib.module.js</c> in an RCL's <c>wwwroot</c> is a JS initializer by convention -
/// nothing declares it, the filename alone is the declaration - and Blazor loads the initializers of
/// every referenced RCL into <em>every</em> Blazor app in the process. So a host that runs a Blazor
/// Server app of its own fetched the studio's initializer from the site root on every page it served,
/// including pages that never mention the studio; where <see cref="DataStudioOptions.AuthorizationPolicy" />
/// is set that path is authorized too, so the fetch redirected to the login page, came back as
/// <c>text/html</c>, and the browser logged a MIME-type error on every page load - the host's own
/// unauthenticated login page included.
/// </para>
/// <para>
/// That is the host's behaviour changed by the act of referencing this package, which is the one thing
/// this project refuses. The remedy is the filename, so the guard is the filename: nothing under
/// <c>wwwroot</c> may match the convention again, and the shell has to keep asking for the script it
/// replaced it with. Neither half is visible in any rendered markup, and the failure is silent - the
/// studio works perfectly while the host's console fills up.
/// </para>
/// <para>
/// <b>Two packages since 0.5.</b> The static web assets moved with the shell into the shared studio
/// (<c>src/DataStudio/wwwroot</c>, served as <c>_content/DataStudio/</c>), and the Marten module ships no
/// <c>wwwroot</c> of its own. Both are Razor Class Libraries a host references - the Marten module directly,
/// The Postgres module through it - so the filename rule and the project-file rule hold for both: a
/// <c>wwwroot</c> the Marten module grew back would be loaded into the host's app just the same.
/// </para>
/// </remarks>
public class NoJsInitializerTests
{
    /// <summary>The shell's web root, where the studio's one stylesheet and script live.</summary>
    private static readonly string WebRoot = RepositoryRoot.Combine("src", StudioProjects.Shell, "wwwroot");

    /// <summary>The script the shell loads instead, as an asset path and as a file.</summary>
    private const string HelperScript = "_content/DataStudio/js/studio.js";

    /// <summary>The script that runs before the first paint, which the shell loads in the head.</summary>
    private const string HeadScript = "_content/DataStudio/js/studio-head.js";

    [Fact]
    public void No_static_web_asset_is_named_like_a_Blazor_JS_initializer()
    {
        Directory.Exists(WebRoot).Should().BeTrue("a vacuous pass here would let the initializer back in");
        Directory.GetFiles(WebRoot, "*.js", SearchOption.AllDirectories).Should().NotBeEmpty(
            "the shared studio's web root holds the shell's script, so a scan that sees no script is scanning nothing");

        // Every project's web root, the one that exists today and any a project grows later.
        string[] initializers =
        [
            .. StudioProjects.Names
                .Select(static name => RepositoryRoot.Combine("src", name, "wwwroot"))
                .Where(Directory.Exists)
                .SelectMany(static root => Directory.GetFiles(root, "*.lib.module.js", SearchOption.AllDirectories))
                .Select(SourceScanner.Relative),
        ];

        initializers.Should().BeEmpty(
            "Blazor loads an RCL's JS initializers into every Blazor app in the host process, so a file " +
            "named this way runs in applications that never open the studio; found: " +
            string.Join(", ", initializers));
    }

    /// <summary>
    /// The other two conventions that would put this package inside the host's own app. Same failure,
    /// different filename.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A <c>*.razor.css</c> anywhere in the RCL is bundled into the <em>host's</em> own
    /// <c>{HostAssembly}.styles.css</c> — a global stylesheet the host injects into every page it serves.
    /// That is hard rule 3's "an embeddable component that injects global styles" exactly, arrived at by
    /// a filename rather than by a decision, and it would be as invisible in review as the JS initializer
    /// was. Hand-rolled <c>ms-</c> rules in the one stylesheet are the only styling this package has.
    /// </para>
    /// <para>
    /// And a <c>&lt;JSModule&gt;</c> item is the way an initializer comes back <em>without</em> a
    /// <c>wwwroot</c> filename to catch it, so the csproj is checked too.
    /// </para>
    /// </remarks>
    [Fact]
    public void Nothing_else_in_the_package_is_loaded_into_the_hosts_own_app_by_convention()
    {
        // Both packages: a host references the Marten module, and the Postgres module through it.
        StudioProjects.Files("*.razor", SearchOption.AllDirectories).Select(SourceScanner.Relative)
            .Should().Contain(static x => StudioProjects.ProjectOf(x) == StudioProjects.Shared)
            .And.Contain(static x => StudioProjects.ProjectOf(x) == StudioProjects.Marten, "both projects have components to scan beside");

        string[] scopedStylesheets = StudioProjects.Files("*.razor.css", SearchOption.AllDirectories).Select(SourceScanner.Relative).ToArray();

        scopedStylesheets.Should().BeEmpty(
            "a scoped stylesheet is bundled into the host's own {HostAssembly}.styles.css, which is a " +
            "global style sheet on every page the host serves; found: " + string.Join(", ", scopedStylesheets));

        foreach (string name in StudioProjects.Names)
        {
            File.ReadAllText(RepositoryRoot.Combine("src", name, name + ".csproj"))
                .Should().NotContain("<JSModule",
                    "a JSModule item registers a JS initializer without a wwwroot filename to catch it ({0})", name);
        }
    }

    /// <summary>
    /// The other half: the helpers are only useful if something asks for them, and only the studio may.
    /// </summary>
    [Fact]
    public void The_shell_loads_the_helpers_itself_from_a_studio_rooted_path()
    {
        File.Exists(Path.Combine(WebRoot, "js", "studio.js")).Should().BeTrue("the asset the shell asks for is the file the package ships");
        File.Exists(Path.Combine(WebRoot, "js", "studio-head.js")).Should().BeTrue("the head script the shell asks for is the file the package ships");

        // The shared document every studio's root component renders (0.5, PS-1a): the shell's root component is its root only.
        string shell = File.ReadAllText(
            RepositoryRoot.Combine("src", "DataStudio", "Components", "StudioDocument.razor"));

        shell.Should().Contain($"<script src=\"{HelperScript}\">",
            "the shell is what loads the helpers now that no convention does it");

        // Relative, so it resolves against the studio-rooted <base href> and lands on the mirror the
        // studio maps under its own path. A leading slash would send it to the application root, which is
        // exactly where a sub-path mount has nothing.
        shell.Should().NotContain($"\"/{HelperScript}\"", "an absolute path ignores the mount path");

        shell.IndexOf(HelperScript, StringComparison.Ordinal)
            .Should().BeLessThan(shell.IndexOf("_framework/blazor.web.js", StringComparison.Ordinal),
                "blazor.web.js starts the circuit that calls these helpers, so they are defined first");

        // The head script: in the head, after the stylesheet and the icon and before the head outlet, relative, and neither deferred nor async - it blocks rendering, which is
        // its whole purpose (what a visitor folded is restored before the first paint). The helpers stay at the end of the body.
        shell.Should().Contain($"<script src=\"{HeadScript}\"></script>", "a script with defer or async would not run before the first paint");
        shell.Should().NotContain($"\"/{HeadScript}\"", "an absolute path ignores the mount path");
        int head = shell.IndexOf(HeadScript, StringComparison.Ordinal);
        head.Should().BeGreaterThan(shell.IndexOf("css/studio.css", StringComparison.Ordinal));
        head.Should().BeGreaterThan(shell.IndexOf("favicon.svg", StringComparison.Ordinal));
        head.Should().BeLessThan(shell.IndexOf("<HeadOutlet @rendermode", StringComparison.Ordinal));
        head.Should().BeLessThan(shell.IndexOf("</head>", StringComparison.Ordinal), "it is in the head");
        shell.IndexOf(HelperScript, StringComparison.Ordinal).Should().BeGreaterThan(shell.IndexOf("<body>", StringComparison.Ordinal), "the helpers stay at the end of the body");
    }
}
