using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Playwright;

namespace DataStudio.Postgres.Integration.Tests.Browser;

/// <summary>
/// #164 in Chromium: a host that references another Razor class library with a JS initializer lists that initializer on every Blazor page in the process, the studio's
/// included, as <c>_content/{Package}/{Package}.lib.module.js</c>. Under the studio-rooted <c>&lt;base href&gt;</c> the browser asks for it below the mount, and a 404 there stopped
/// <c>Blazor.start</c>, so the studio never became interactive. The studio now forwards the host's <c>_content</c> files under its path, and the page starts.
/// </summary>
/// <remarks>
/// <para>
/// <b>The library is the host's web root, not a package.</b> A second sample host is started, over the suite's admin database and writing nothing, with a web root of this
/// test's own (<c>ASPNETCORE_WEBROOT</c>) holding what a published host's <c>wwwroot</c> holds for such a library: its initializer under <c>_content/{Package}/</c>.
/// Development adds the sample's own static web assets to that web root, so the studio's assets are served as always. The sample maps its assets with
/// <c>MapStaticAssets()</c>, which has no endpoint for the library's file, so the forward serves it from the web root, as for a host that uses <c>UseStaticFiles</c>; the
/// endpoint case, and the authorization of both, are the endpoint suite's (<c>PostgresEndpointsTests</c>).
/// </para>
/// <para>
/// <b>The initializer is listed where a build lists it.</b> Blazor reads the list from <c>{ApplicationName}.modules.json</c> through the web root's file provider, and in
/// Development that provider asks the static web assets first. A build of a host that references such a library lists the library there, and an SDK 11 build lists its own
/// Hot Reload initializer there in any case, which shadows a list in the web root. So the sample is handed a copy of its static web assets manifest
/// (<c>ASPNETCORE_STATICWEBASSETS</c>) whose list holds what the build put there and the library's initializer.
/// </para>
/// <para>
/// <b>The scenario proves it ran.</b> The initializer marks the page when Blazor calls it, so a list the sample's own assets shadowed would fail here rather than pass without
/// asking for the file.
/// </para>
/// </remarks>
[Collection(BrowserSuite.Name)]
public sealed class PackageInitializerBrowserTests(BrowserSuiteFixture fixture)
{
    private const string Package = "Initializer.Library";

    /// <summary>The initializer, relative to the web root and to the studio-rooted <c>&lt;base href&gt;</c> alike.</summary>
    private const string Initializer = "_content/" + Package + "/" + Package + ".lib.module.js";

    /// <summary>How long a wait on the page may take: generous, because a CI runner is slow.</summary>
    private const float Timeout = 30_000;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [BrowserFact]
    public async Task A_host_whose_pages_list_another_packages_initializer_gets_an_interactive_studio()
    {
        string webRoot = Path.Combine(Path.GetTempPath(), "ds-initializer-web-root", Guid.NewGuid().ToString("N"));
        string assets = Path.Combine(Path.GetTempPath(), "ds-initializer-assets", Guid.NewGuid().ToString("N"));
        string initializer = Path.Combine(webRoot, "_content", Package, Package + ".lib.module.js");
        Directory.CreateDirectory(Path.GetDirectoryName(initializer)!);
        Directory.CreateDirectory(assets);

        try
        {
            await File.WriteAllTextAsync(initializer, "export function afterWebStarted() { window.initializerLibraryStarted = true; }\n", Token);
            string manifest = await ManifestListingTheInitializerAsync(assets);

            await using SampleHost host = await SampleHost.StartAsync(
                fixture.Databases[0],
                environment: new Dictionary<string, string?> { ["ASPNETCORE_WEBROOT"] = webRoot, ["ASPNETCORE_STATICWEBASSETS"] = manifest },
                cancellationToken: Token);

            await BrowserScenario.RunAsync(fixture.Browser, "package-initializer", host, "admin", async studio =>
            {
                List<(string Path, int Status)> answers = [];
                Lock gate = new();

                // Synchronous on purpose (hard rule 6: an async lambda converted to an EventHandler is an async void).
                void OnResponse(object? sender, IResponse response)
                {
                    string path = new Uri(response.Url).AbsolutePath;
                    if (path.EndsWith(".lib.module.js", StringComparison.Ordinal))
                    {
                        lock (gate)
                        {
                            answers.Add((path, response.Status));
                        }
                    }
                }

                studio.Page.Response += OnResponse;
                try
                {
                    // The circuit's WebSocket opens, and the studio writes its scope and marks itself interactive: none of it happens once an initializer fails to load.
                    await studio.GoAsync(host.StudioUrl("postgres"));

                    await studio.Page.WaitForFunctionAsync(
                        "() => window.initializerLibraryStarted === true",
                        null,
                        new PageWaitForFunctionOptions { Timeout = Timeout });
                }
                finally
                {
                    studio.Page.Response -= OnResponse;
                }

                lock (gate)
                {
                    answers.Should().Contain((host.StudioPath + "/" + Initializer, 200), "the page asks for the library's initializer below the mount, and the studio serves it");
                }

                studio.AssertClean("opening the Postgres module of a host whose pages list another package's initializer");
            });
        }
        finally
        {
            string[] folders = [webRoot, assets];

            foreach (string folder in folders)
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (IOException)
                {
                    // A file the stopped host still held; the temp folder is the operating system's to clean.
                }
            }
        }
    }

    /// <summary>
    /// A copy of the sample's static web assets manifest whose <c>{ApplicationName}.modules.json</c> lists what the build listed there - nothing on SDK 10, Hot Reload's
    /// initializer on SDK 11 - and the library's initializer, both written in <paramref name="assets" />; the path of the copy.
    /// </summary>
    private static async Task<string> ManifestListingTheInitializerAsync(string assets)
    {
        JsonNode manifest = JsonNode.Parse(await File.ReadAllTextAsync(SampleHost.StaticWebAssetsManifestPath(), Token))!;
        JsonArray contentRoots = manifest["ContentRoots"]!.AsArray();
        JsonObject children = manifest["Root"]!["Children"]!.AsObject();
        string list = SampleHost.Project + ".modules.json";

        List<string> initializers = [];

        if (children[list]?["Asset"] is JsonObject asset)
        {
            string built = Path.Combine(contentRoots[asset["ContentRootIndex"]!.GetValue<int>()]!.GetValue<string>(), asset["SubPath"]!.GetValue<string>());
            initializers.AddRange(JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(built, Token)) ?? []);
        }

        initializers.Add(Initializer);
        await File.WriteAllTextAsync(Path.Combine(assets, list), JsonSerializer.Serialize(initializers), Token);

        contentRoots.Add(assets + Path.DirectorySeparatorChar);
        children[list] = new JsonObject
        {
            ["Children"] = null,
            ["Asset"] = new JsonObject { ["ContentRootIndex"] = contentRoots.Count - 1, ["SubPath"] = list },
            ["Patterns"] = null,
        };

        string copy = Path.Combine(assets, SampleHost.Project + ".staticwebassets.runtime.json");
        await File.WriteAllTextAsync(copy, manifest.ToJsonString(), Token);
        return copy;
    }
}
