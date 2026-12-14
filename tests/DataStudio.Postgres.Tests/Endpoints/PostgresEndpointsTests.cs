using System.Net;
using System.Security.Claims;

using DataStudio.Internal;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;

using Npgsql;

namespace DataStudio.Postgres.Tests.Endpoints;

/// <summary>
/// An API-only host with only Npgsql - one <see cref="NpgsqlDataSource" />, no <c>.razor</c> of its own, no
/// <c>UseAntiforgery()</c> - serves the Postgres module at <c>/studio</c>: the page, its stylesheet, the framework script
/// and the Blazor circuit's negotiate, all with 200; and its mapping serves the Postgres module's pages and nothing else.
/// </summary>
/// <remarks>
/// The data source points at a port nothing listens on: serving the shell must not open a connection, because the
/// Overview reads only once interactive. A request that did connect would fail, and slowly, rather than pass.
/// </remarks>
public class PostgresEndpointsTests
{
    private const string ConnectionString = "Host=127.0.0.1;Port=1;Database=app;Username=app;Password=secret;Timeout=1";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WebApplication CreateApp(
        Action<DataStudioOptions>? configureShell = null,
        Action<PostgresOptions>? configureStudio = null,
        Action<WebApplicationBuilder>? configureBuilder = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(NpgsqlDataSource.Create(ConnectionString));
        builder.Services.AddDataStudio(configureShell).AddPostgres(configureStudio);
        configureBuilder?.Invoke(builder);
        return builder.Build();
    }

    private static List<RouteEndpoint> RouteEndpoints(WebApplication app) =>
        [.. ((IEndpointRouteBuilder) app).DataSources.SelectMany(static source => source.Endpoints).OfType<RouteEndpoint>()];

    /// <summary>The stylesheet and the framework script as a host's web root would hold them.</summary>
    private static void WithWebRoot(WebApplicationBuilder builder) =>
        builder.Environment.WebRootFileProvider = new TestFileProvider(new Dictionary<string, byte[]>
        {
            ["_framework/blazor.web.js"] = "// blazor.web.js"u8.ToArray(),
            ["_content/DataStudio/css/studio.css"] = ":root { }"u8.ToArray(),
            ["_content/DataStudio/js/studio.js"] = "// studio.js"u8.ToArray(),
            ["_content/DataStudio/js/studio-head.js"] = "// studio-head.js"u8.ToArray(),
            ["_content/DataStudio/favicon.svg"] = "<svg xmlns=\"http://www.w3.org/2000/svg\" />"u8.ToArray(),
        });

    [Fact]
    public async Task An_api_only_host_with_one_data_source_serves_the_page_its_assets_and_the_circuit()
    {
        await using WebApplication app = CreateApp(configureBuilder: WithWebRoot);
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage page = await client.GetAsync(new Uri("/studio/postgres", UriKind.Relative), Token);
            page.StatusCode.Should().Be(HttpStatusCode.OK);

            string body = await page.Content.ReadAsStringAsync(Token);
            body.Should().Contain("<base href=\"/studio/\"");
            body.Should().Contain("<title>Data Studio</title>");
            body.Should().Contain("<link rel=\"stylesheet\" href=\"_content/DataStudio/css/studio.css\"");
            body.Should().Contain("<script src=\"_framework/blazor.web.js\">");
            body.Should().Contain("<link rel=\"icon\" type=\"image/svg+xml\" href=\"_content/DataStudio/favicon.svg\"", "the document names its own icon (issue #33)");
            body.Should().Contain("<h1 class=\"ms-page-title\">Overview</h1>", "the root page renders the Postgres module's overview");
            body.Should().NotContain("__RequestVerificationToken");

            using HttpResponseMessage css = await client.GetAsync(new Uri("/studio/_content/DataStudio/css/studio.css", UriKind.Relative), Token);
            css.StatusCode.Should().Be(HttpStatusCode.OK);
            css.Content.Headers.ContentType!.MediaType.Should().Be("text/css");

            // The icon the document names, relative to its studio-rooted <base href>: under the mount path's mirror, so a host
            // that serves no /favicon.ico is asked for nothing.
            using HttpResponseMessage icon = await client.GetAsync(new Uri("/studio/_content/DataStudio/favicon.svg", UriKind.Relative), Token);
            icon.StatusCode.Should().Be(HttpStatusCode.OK);
            icon.Content.Headers.ContentType!.MediaType.Should().Be("image/svg+xml");
            (await icon.Content.ReadAsByteArrayAsync(Token)).Should().NotBeEmpty();

            using HttpResponseMessage script = await client.GetAsync(new Uri("/studio/_framework/blazor.web.js", UriKind.Relative), Token);
            script.StatusCode.Should().Be(HttpStatusCode.OK);
            script.Content.Headers.ContentType!.MediaType.Should().Be("text/javascript");

            using HttpResponseMessage negotiate = await client.PostAsync(
                new Uri("/studio/_blazor/negotiate?negotiateVersion=1", UriKind.Relative), content: null, Token);
            negotiate.StatusCode.Should().Be(HttpStatusCode.OK);
            (await negotiate.Content.ReadAsStringAsync(Token)).Should().Contain("availableTransports");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    private const string Initializer = "Microsoft.NET.Sdk.BlazorWeb.DotNetWatch.abc123.lib.module.js";

    /// <summary>
    /// The studio-rooted <c>&lt;base href&gt;</c> sends every relative framework request under the mount path. A host built
    /// in Debug with the .NET 11 SDK lists a hot-reload initializer module among the page's Blazor initializers, and a 404 on
    /// it stops <c>Blazor.start</c>: whatever the host serves at <c>/_framework/{file}</c> is served under the mount, at the
    /// top level and nested.
    /// </summary>
    [Fact]
    public async Task Any_framework_file_the_host_serves_at_its_root_endpoint_is_served_under_the_mount()
    {
        await using WebApplication app = CreateApp();

        // As MapStaticAssets registers them: a literal route per file, with or without the leading slash, for GET and HEAD.
        app.MapMethods("/_framework/" + Initializer, ["GET", "HEAD"], static () => Results.Text("export function beforeWebStart() { }", "text/javascript")).AllowAnonymous();
        app.MapGet("_framework/dotnet-browser-tools/BrowserTools.js", static () => Results.Text("// tools", "text/javascript")).AllowAnonymous();
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage initializer = await client.GetAsync(new Uri("/studio/_framework/" + Initializer, UriKind.Relative), Token);
            initializer.StatusCode.Should().Be(HttpStatusCode.OK);
            (await initializer.Content.ReadAsStringAsync(Token)).Should().Contain("beforeWebStart");

            using HttpResponseMessage nested = await client.GetAsync(new Uri("/studio/_framework/dotnet-browser-tools/BrowserTools.js", UriKind.Relative), Token);
            nested.StatusCode.Should().Be(HttpStatusCode.OK);
            (await nested.Content.ReadAsStringAsync(Token)).Should().Be("// tools");

            using HttpResponseMessage head = await client.SendAsync(
                new HttpRequestMessage(HttpMethod.Head, new Uri("/studio/_framework/" + Initializer, UriKind.Relative)), Token);
            head.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>The other host: <c>UseStaticFiles</c> has no endpoint per file, and the web root has the file.</summary>
    [Fact]
    public async Task A_framework_file_in_the_hosts_web_root_is_served_under_the_mount()
    {
        await using WebApplication app = CreateApp(configureBuilder: static builder =>
            builder.Environment.WebRootFileProvider = new TestFileProvider(new Dictionary<string, byte[]>
            {
                ["_framework/" + Initializer] = "export function beforeWebStart() { }"u8.ToArray(),
                ["_framework/nested/other.js"] = "// other"u8.ToArray(),
            }));
        app.MapDataStudio("/ops/db").AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage initializer = await client.GetAsync(new Uri("/ops/db/_framework/" + Initializer, UriKind.Relative), Token);
            initializer.StatusCode.Should().Be(HttpStatusCode.OK);
            initializer.Content.Headers.ContentType!.MediaType.Should().Be("text/javascript");
            (await initializer.Content.ReadAsStringAsync(Token)).Should().Contain("beforeWebStart");

            using HttpResponseMessage nested = await client.GetAsync(new Uri("/ops/db/_framework/nested/other.js", UriKind.Relative), Token);
            nested.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>
    /// A path that could climb out of a forwarded folder (<c>_framework</c>, or <c>_content</c> since #164) is a 404 that never
    /// reaches the web root's file provider, and so is a file the host does not have. The rows are the request paths below the
    /// folder as the server sees them <em>after</em> decoding (<c>%2e%2e/</c> is <c>../</c>, <c>%5C</c> a backslash, <c>%00</c> a
    /// NUL), and they are sent through the test server directly: an ordinary client <see cref="Uri" /> would fold <c>../</c> away
    /// before it was sent and never reach the guard. The recording provider proves the guard, not the router, refused them.
    /// </summary>
    [Theory]
    [InlineData("_framework", "nothing-serves-this.js")]
    [InlineData("_framework", "../../appsettings.json")]
    [InlineData("_framework", "nested/../../appsettings.json")]
    [InlineData("_framework", "..\\..\\appsettings.json")]
    [InlineData("_framework", "nested/..\\..\\appsettings.json")]
    [InlineData("_framework", "a\0b.js")]
    [InlineData("_framework", "a\\b.js")]
    [InlineData("_framework", "/appsettings.json")]
    [InlineData("_framework", "%2e%2e/appsettings.json")]
    [InlineData("_framework", "nested")]
    [InlineData("_content", "Nothing.Serves/this.js")]
    [InlineData("_content", "../../appsettings.json")]
    [InlineData("_content", "nested/../../appsettings.json")]
    [InlineData("_content", "..\\..\\appsettings.json")]
    [InlineData("_content", "nested/..\\..\\appsettings.json")]
    [InlineData("_content", "a\0b.js")]
    [InlineData("_content", "a\\b.js")]
    [InlineData("_content", "/appsettings.json")]
    [InlineData("_content", "%2e%2e/appsettings.json")]
    [InlineData("_content", "nested")]
    public async Task A_file_the_host_does_not_serve_and_any_path_that_climbs_is_404_never_500(string folder, string file)
    {
        string path = "/studio/" + folder + "/" + file;
        RecordingFileProvider webRoot = new(new TestFileProvider(new Dictionary<string, byte[]>
        {
            [folder + "/nested/other.js"] = "// other"u8.ToArray(),
            ["appsettings.json"] = "{ \"secret\": true }"u8.ToArray(),
        }));
        await using WebApplication app = CreateApp(configureBuilder: builder => builder.Environment.WebRootFileProvider = webRoot);
        string? matched = null;
        app.Use(async (context, next) =>
        {
            matched = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
            await next(context);
        });
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            HttpContext response = await app.GetTestServer().SendAsync(
                context =>
                {
                    context.Request.Method = HttpMethods.Get;
                    context.Request.Path = new PathString(path);
                },
                Token);

            matched.Should().Be("/studio/" + folder + "/{**file}", "the row must reach the forward's guard, not be routed elsewhere");
            response.Response.StatusCode.Should().Be(StatusCodes.Status404NotFound);
            using StreamReader reader = new(response.Response.Body);
            (await reader.ReadToEndAsync(Token)).Should().NotContain("secret");
            webRoot.Asked.Should().NotContain(x => x.Contains("..", StringComparison.Ordinal)
                    || x.Contains('\\', StringComparison.Ordinal)
                    || x.Contains('\0', StringComparison.Ordinal)
                    || x.Contains("//", StringComparison.Ordinal)
                    || x == "appsettings.json" || x == folder + "/appsettings.json",
                "the guard refuses these before the provider is asked");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>The control for the theory above: a legitimate nested file does reach the provider, so the recorder sees real asks.</summary>
    [Fact]
    public async Task The_recording_provider_sees_the_legitimate_nested_ask()
    {
        RecordingFileProvider webRoot = new(new TestFileProvider(new Dictionary<string, byte[]>
        {
            ["_framework/nested/other.js"] = "// other"u8.ToArray(),
        }));
        await using WebApplication app = CreateApp(configureBuilder: builder => builder.Environment.WebRootFileProvider = webRoot);
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage response = await client.GetAsync(new Uri("/studio/_framework/nested/other.js", UriKind.Relative), Token);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            webRoot.Asked.Should().Contain("_framework/nested/other.js");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>
    /// The literal endpoints keep their own handlers by route precedence: <c>blazor.web.js</c> is still served by the
    /// studio's three-tier handler (the web root's copy wins over what a root endpoint serves), and the enhanced-navigation
    /// <c>opaque-redirect</c> request is still matched to the framework's own endpoint, not to the file forward.
    /// </summary>
    [Fact]
    public async Task The_literal_framework_endpoints_keep_their_own_handlers_beside_the_file_forward()
    {
        await using WebApplication app = CreateApp(configureBuilder: WithWebRoot);
        app.MapGet("/_framework/blazor.web.js", static () => Results.Text("// the root endpoint's", "text/javascript")).AllowAnonymous();
        string? matched = null;
        app.Use(async (context, next) =>
        {
            matched = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
            await next(context);
        });
        app.MapDataStudio().AllowAnonymous();

        List<RouteEndpoint> framework = [.. RouteEndpoints(app).Where(static x => x.RoutePattern.RawText!.StartsWith("/studio/_framework/", StringComparison.Ordinal))];
        framework.Select(static x => x.RoutePattern.RawText).Should().BeEquivalentTo(
            ["/studio/_framework/blazor.web.js", "/studio/_framework/opaque-redirect", "/studio/_framework/{**file}"]);

        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage script = await client.GetAsync(new Uri("/studio/_framework/blazor.web.js", UriKind.Relative), Token);
            script.StatusCode.Should().Be(HttpStatusCode.OK);
            (await script.Content.ReadAsStringAsync(Token)).Should().Be("// blazor.web.js", "the host's web root wins (D22)");
            matched.Should().Be("/studio/_framework/blazor.web.js");

            using HttpResponseMessage redirect = await client.GetAsync(new Uri("/studio/_framework/opaque-redirect?url=x", UriKind.Relative), Token);
            matched.Should().Be("/studio/_framework/opaque-redirect", "the framework's own endpoint is matched, not the file forward");
            redirect.StatusCode.Should().NotBe(HttpStatusCode.InternalServerError);
            redirect.StatusCode.Should().NotBe(HttpStatusCode.NotFound);
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    // -------------------------------------------------------------------------------------------
    // Every other package's static web assets: the _content forward (#164)
    // -------------------------------------------------------------------------------------------

    /// <summary>A referenced Razor class library's JS initializer below <c>_content/</c>, fingerprinted, as the page lists it.</summary>
    private const string PackageInitializer = "Other.Library/Other.Library.jkpf97q80t.lib.module.js";

    /// <summary>
    /// Blazor lists the JS initializers of every Razor class library the host references on every Blazor page in the process,
    /// the studio's included, and the studio-rooted <c>&lt;base href&gt;</c> sends their imports under the mount; a 404 on one stops
    /// <c>Blazor.start</c>, so the circuit never starts (#164). Whatever the host serves at <c>/_content/{file}</c> is served under
    /// the mount, at the top level of a package's folder and nested.
    /// </summary>
    [Fact]
    public async Task Any_package_file_the_host_serves_at_its_root_endpoint_is_served_under_the_mount()
    {
        await using WebApplication app = CreateApp();

        // As MapStaticAssets registers them: a literal route per file, with or without the leading slash, for GET and HEAD.
        app.MapMethods("/_content/" + PackageInitializer, ["GET", "HEAD"], static () => Results.Text("export function afterWebStarted() { }", "text/javascript")).AllowAnonymous();
        app.MapGet("_content/Other.Library/css/site.css", static () => Results.Text(".other { }", "text/css")).AllowAnonymous();
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage initializer = await client.GetAsync(new Uri("/studio/_content/" + PackageInitializer, UriKind.Relative), Token);
            initializer.StatusCode.Should().Be(HttpStatusCode.OK);
            (await initializer.Content.ReadAsStringAsync(Token)).Should().Contain("afterWebStarted");

            using HttpResponseMessage nested = await client.GetAsync(new Uri("/studio/_content/Other.Library/css/site.css", UriKind.Relative), Token);
            nested.StatusCode.Should().Be(HttpStatusCode.OK);
            (await nested.Content.ReadAsStringAsync(Token)).Should().Be(".other { }");

            using HttpRequestMessage headRequest = new(HttpMethod.Head, new Uri("/studio/_content/" + PackageInitializer, UriKind.Relative));
            using HttpResponseMessage head = await client.SendAsync(headRequest, Token);
            head.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>The other host: <c>UseStaticFiles</c> has no endpoint per file, and the web root has the package's files, as a published application's <c>wwwroot/_content</c> does.</summary>
    [Fact]
    public async Task A_package_file_in_the_hosts_web_root_is_served_under_the_mount()
    {
        await using WebApplication app = CreateApp(configureBuilder: static builder =>
            builder.Environment.WebRootFileProvider = new TestFileProvider(new Dictionary<string, byte[]>
            {
                ["_content/" + PackageInitializer] = "export function afterWebStarted() { }"u8.ToArray(),
                ["_content/Other.Library/css/site.css"] = ".other { }"u8.ToArray(),
            }));
        app.MapDataStudio("/ops/db").AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage initializer = await client.GetAsync(new Uri("/ops/db/_content/" + PackageInitializer, UriKind.Relative), Token);
            initializer.StatusCode.Should().Be(HttpStatusCode.OK);
            initializer.Content.Headers.ContentType!.MediaType.Should().Be("text/javascript");
            (await initializer.Content.ReadAsStringAsync(Token)).Should().Contain("afterWebStarted");

            using HttpResponseMessage nested = await client.GetAsync(new Uri("/ops/db/_content/Other.Library/css/site.css", UriKind.Relative), Token);
            nested.StatusCode.Should().Be(HttpStatusCode.OK);
            nested.Content.Headers.ContentType!.MediaType.Should().Be("text/css");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>
    /// The shell's own assets keep their endpoint beside the forward by route precedence (a literal segment beats a catch-all), whatever the
    /// request's casing: <c>{Path}/_content/DataStudio/…</c> is served by the shell's own handler from this package's files, never by the forward.
    /// </summary>
    [Fact]
    public async Task The_shells_own_assets_keep_their_endpoint_beside_the_package_file_forward()
    {
        await using WebApplication app = CreateApp(configureBuilder: WithWebRoot);
        string? matched = null;
        app.Use(async (context, next) =>
        {
            matched = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
            await next(context);
        });
        app.MapDataStudio().AllowAnonymous();

        List<RouteEndpoint> content = [.. RouteEndpoints(app).Where(static x => x.RoutePattern.RawText!.StartsWith("/studio/_content/", StringComparison.Ordinal))];
        content.Select(static x => x.RoutePattern.RawText).Should().BeEquivalentTo(["/studio/_content/DataStudio/{**path}", "/studio/_content/{**file}"]);

        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            string[] paths = ["/studio/_content/DataStudio/css/studio.css", "/studio/_content/datastudio/css/studio.css"];
            foreach (string path in paths)
            {
                matched = null;
                using HttpResponseMessage stylesheet = await client.GetAsync(new Uri(path, UriKind.Relative), Token);
                stylesheet.StatusCode.Should().Be(HttpStatusCode.OK, path);
                (await stylesheet.Content.ReadAsStringAsync(Token)).Should().Be(":root { }", path);
                matched.Should().Be("/studio/_content/DataStudio/{**path}", "the shell's own endpoint is matched, not the forward ({0})", path);
            }
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>
    /// At a root mount the relative <c>_framework</c> and <c>_content</c> requests already reach the host's own files, so neither
    /// forward is mapped: a <c>/_framework/{**file}</c> or <c>/_content/{**file}</c> endpoint of the studio's would stand on the host's
    /// route space (1.2-SEC-FIX, #164).
    /// </summary>
    /// <remarks>
    /// <c>Path = "/"</c> normalizes to the default mount, so no option spells a root mount today; the guard is on the mapper's own
    /// answer (<c>TrimmedPath</c> empty), which the test reaches by seeding the options' derived-path cache.
    /// </remarks>
    [Fact]
    public async Task A_root_mount_maps_no_file_forward_and_leaves_the_hosts_own_files_alone()
    {
        await using WebApplication app = CreateApp(
            configureShell: static options =>
            {
                options.Path = "/";
                typeof(DataStudioOptions)
                    .GetField("pathCache", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .SetValue(options, new DataStudio.Services.Settings.StudioPath("/", string.Empty, string.Empty, HasCustom: true));
            },
            configureBuilder: WithWebRoot);
        app.MapGet("/_framework/host-own.js", static () => Results.Text("// the host's", "text/javascript")).AllowAnonymous();
        app.MapGet("/_content/" + PackageInitializer, static () => Results.Text("// the package's", "text/javascript")).AllowAnonymous();
        app.MapDataStudio().AllowAnonymous();

        List<string?> patterns = [.. RouteEndpoints(app).Select(static x => x.RoutePattern.RawText)];
        patterns.Should().NotContain(static x => x != null && x.EndsWith("/_framework/{**file}", StringComparison.Ordinal),
            "the host's own _framework files are reached by the host's own routes");
        patterns.Should().NotContain(static x => x != null && x.EndsWith("/_content/{**file}", StringComparison.Ordinal),
            "the host's packages' files are reached by the host's own routes");
        patterns.Should().Contain("/_framework/blazor.web.js", "the script is still served, from the host's web root");

        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage own = await client.GetAsync(new Uri("/_framework/host-own.js", UriKind.Relative), Token);
            own.StatusCode.Should().Be(HttpStatusCode.OK);
            (await own.Content.ReadAsStringAsync(Token)).Should().Be("// the host's");

            using HttpResponseMessage package = await client.GetAsync(new Uri("/_content/" + PackageInitializer, UriKind.Relative), Token);
            package.StatusCode.Should().Be(HttpStatusCode.OK);
            (await package.Content.ReadAsStringAsync(Token)).Should().Be("// the package's");

            using HttpResponseMessage script = await client.GetAsync(new Uri("/_framework/blazor.web.js", UriKind.Relative), Token);
            script.StatusCode.Should().Be(HttpStatusCode.OK);
            (await script.Content.ReadAsStringAsync(Token)).Should().Be("// blazor.web.js", "the host's web root wins (D22)");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    // -------------------------------------------------------------------------------------------
    // The forward serves the host's files: it is governed as the page that imports them is (1.2-NET11-FIX)
    // -------------------------------------------------------------------------------------------

    /// <summary>Without the option a forward is no anonymous asset endpoint: it says nothing, so the caller and the FallbackPolicy decide.</summary>
    [Theory]
    [InlineData("_framework")]
    [InlineData("_content")]
    public async Task Without_a_policy_a_file_forward_says_nothing_and_the_builder_governs_it(string folder)
    {
        string forward = "/studio/" + folder + "/{**file}";

        await using WebApplication silent = CreateApp();
        silent.MapDataStudio();
        RouteEndpoint untouched = RouteEndpoints(silent).Single(x => x.RoutePattern.RawText == forward);
        untouched.Metadata.GetMetadata<IAllowAnonymous>().Should().BeNull("the host's files may not be opted out by the studio");
        untouched.Metadata.GetOrderedMetadata<IAuthorizeData>().Should().BeEmpty();

        await using WebApplication required = CreateApp();
        required.MapDataStudio().RequireAuthorization("x");
        RouteEndpoint governed = RouteEndpoints(required).Single(x => x.RoutePattern.RawText == forward);
        governed.Metadata.GetOrderedMetadata<IAuthorizeData>().Should().Contain(static x => x.Policy == "x");

        await using WebApplication anonymous = CreateApp();
        anonymous.MapDataStudio().AllowAnonymous();
        RouteEndpoint open = RouteEndpoints(anonymous).Single(x => x.RoutePattern.RawText == forward);
        open.Metadata.GetMetadata<IAllowAnonymous>().Should().NotBeNull("the caller said so about the mapping");
    }

    [Theory]
    [InlineData("_framework")]
    [InlineData("_content")]
    public async Task With_the_option_set_a_file_forward_carries_the_studios_policy(string folder)
    {
        await using WebApplication governed = CreateApp(
            static options => options.AuthorizationPolicy = "ops",
            configureBuilder: static builder => builder.Services.AddAuthorization(static options => options.AddPolicy("ops", static policy => policy.RequireAssertion(static _ => true))));
        governed.MapDataStudio();

        RouteEndpoint withPolicy = RouteEndpoints(governed).Single(x => x.RoutePattern.RawText == "/studio/" + folder + "/{**file}");

        withPolicy.Metadata.GetOrderedMetadata<IAuthorizeData>().Should().Contain(static x => x.Policy == "ops");
        withPolicy.Metadata.GetMetadata<IAllowAnonymous>().Should().BeNull();
    }

    private static WebApplication CreateFailClosedApp(Action<WebApplicationBuilder>? configureBuilder = null) =>
        CreateApp(configureBuilder: builder =>
        {
            builder.Services
                .AddAuthentication(TestAuthenticationHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(TestAuthenticationHandler.SchemeName, null);
            builder.Services.AddAuthorization(static options =>
            {
                options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
                options.AddPolicy("nobody", static policy => policy.RequireAssertion(static _ => false));
            });
            configureBuilder?.Invoke(builder);
        });

    private static HttpRequestMessage AsOperator(string path, HttpMethod? method = null)
    {
        HttpRequestMessage request = new(method ?? HttpMethod.Get, new Uri(path, UriKind.Relative));
        request.Headers.Add(TestAuthenticationHandler.UserHeader, "operator");
        return request;
    }

    /// <summary>
    /// The review's finding, as a host is built: a fail-closed <c>FallbackPolicy</c> and the studio mapped with
    /// <c>RequireAuthorization()</c> on the builder. The host's own file is 401 at the root and was 200 to anyone under the
    /// mount; an anonymous visitor now gets neither the file nor a 200, and a visitor the studio admits gets exactly what
    /// the host would give them: a file with no metadata of its own (the initializer), and a 404 for one whose own policy
    /// refuses them.
    /// </summary>
    [Fact]
    public async Task A_fail_closed_host_serves_its_framework_files_under_the_mount_only_to_who_the_host_would_serve()
    {
        await using WebApplication app = CreateFailClosedApp();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("_framework/App.Client.wasm", static () => Results.Text("host-owned wasm", "application/wasm"));
        app.MapGet("/_framework/" + Initializer, static () => Results.Text("export function beforeWebStart() { }", "text/javascript"));
        app.MapGet("/_framework/admin-only.js", static () => Results.Text("host-owned admin", "text/javascript")).RequireAuthorization("nobody");
        app.MapDataStudio().RequireAuthorization();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage root = await client.GetAsync(new Uri("/_framework/App.Client.wasm", UriKind.Relative), Token);
            root.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            using HttpResponseMessage anonymous = await client.GetAsync(new Uri("/studio/_framework/App.Client.wasm", UriKind.Relative), Token);
            anonymous.StatusCode.Should().NotBe(HttpStatusCode.OK);
            (await anonymous.Content.ReadAsStringAsync(Token)).Should().NotContain("host-owned");

            using HttpRequestMessage initializerRequest = AsOperator("/studio/_framework/" + Initializer);
            using HttpResponseMessage initializer = await client.SendAsync(initializerRequest, Token);
            initializer.StatusCode.Should().Be(HttpStatusCode.OK, "a visitor the studio admits gets the file a file with no metadata gives them");
            (await initializer.Content.ReadAsStringAsync(Token)).Should().Contain("beforeWebStart");

            using HttpRequestMessage wasmRequest = AsOperator("/studio/_framework/App.Client.wasm");
            using HttpResponseMessage wasm = await client.SendAsync(wasmRequest, Token);
            wasm.StatusCode.Should().Be(HttpStatusCode.OK);

            using HttpRequestMessage atRoot = AsOperator("/_framework/admin-only.js");
            using HttpResponseMessage adminAtRoot = await client.SendAsync(atRoot, Token);
            adminAtRoot.StatusCode.Should().Be(HttpStatusCode.Forbidden, "the host itself refuses this visitor");

            using HttpRequestMessage underMount = AsOperator("/studio/_framework/admin-only.js");
            using HttpResponseMessage adminUnderMount = await client.SendAsync(underMount, Token);
            adminUnderMount.StatusCode.Should().Be(HttpStatusCode.NotFound, "the studio never serves what the host would refuse");
            (await adminUnderMount.Content.ReadAsStringAsync(Token)).Should().NotContain("host-owned");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>
    /// A package file the host puts behind a policy of its own, on the file's own route, stays behind it under the mount (#164): under a
    /// fail-closed <c>FallbackPolicy</c> and a studio mapped with <c>RequireAuthorization()</c>, an anonymous visitor gets no package file,
    /// and a visitor the studio admits gets one with no metadata of its own and a 404 for one whose own policy refuses them, as the host
    /// itself answers at the root.
    /// </summary>
    [Fact]
    public async Task A_fail_closed_host_serves_package_files_under_the_mount_only_to_who_the_host_would_serve()
    {
        await using WebApplication app = CreateFailClosedApp();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/_content/" + PackageInitializer, static () => Results.Text("export function afterWebStarted() { }", "text/javascript"));
        app.MapGet("_content/Gated.Library/Gated.Library.lib.module.js", static () => Results.Text("host-owned gated", "text/javascript")).RequireAuthorization("nobody");
        app.MapDataStudio().RequireAuthorization();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage anonymous = await client.GetAsync(new Uri("/studio/_content/" + PackageInitializer, UriKind.Relative), Token);
            anonymous.StatusCode.Should().NotBe(HttpStatusCode.OK);
            (await anonymous.Content.ReadAsStringAsync(Token)).Should().NotContain("afterWebStarted");

            using HttpRequestMessage initializerRequest = AsOperator("/studio/_content/" + PackageInitializer);
            using HttpResponseMessage initializer = await client.SendAsync(initializerRequest, Token);
            initializer.StatusCode.Should().Be(HttpStatusCode.OK, "a visitor the studio admits gets the file a file with no metadata gives them");
            (await initializer.Content.ReadAsStringAsync(Token)).Should().Contain("afterWebStarted");

            using HttpRequestMessage atRoot = AsOperator("/_content/Gated.Library/Gated.Library.lib.module.js");
            using HttpResponseMessage gatedAtRoot = await client.SendAsync(atRoot, Token);
            gatedAtRoot.StatusCode.Should().Be(HttpStatusCode.Forbidden, "the package's own policy refuses this visitor at the root");

            using HttpRequestMessage underMount = AsOperator("/studio/_content/Gated.Library/Gated.Library.lib.module.js");
            using HttpResponseMessage gatedUnderMount = await client.SendAsync(underMount, Token);
            gatedUnderMount.StatusCode.Should().Be(HttpStatusCode.NotFound, "the studio never serves what the host would refuse");
            (await gatedUnderMount.Content.ReadAsStringAsync(Token)).Should().NotContain("host-owned");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>
    /// A package that gates its files on a route of its own, as Quartz.Dashboard does (<c>_content/Quartz.Dashboard/{**path}</c> with its
    /// policy), keeps them gated under the mount although the web root has the file: at the root routing chooses the package's route, and
    /// <c>UseStaticFiles</c> steps aside for it, so the forward asks that route's policy and never falls through to the web root (REVIEW-164).
    /// </summary>
    [Fact]
    public async Task A_package_route_that_gates_its_files_keeps_them_gated_under_the_mount()
    {
        await using WebApplication app = CreateFailClosedApp(static builder =>
            builder.Environment.WebRootFileProvider = new TestFileProvider(new Dictionary<string, byte[]>
            {
                ["_content/Gated.Library/Gated.Library.lib.module.js"] = "host-owned from the web root"u8.ToArray(),
            }));
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapMethods("_content/Gated.Library/{**path}", ["GET", "HEAD"], static (string path) => Results.Text("host-owned gated " + path, "text/javascript"))
            .RequireAuthorization("nobody");
        app.MapDataStudio().RequireAuthorization();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpRequestMessage atRoot = AsOperator("/_content/Gated.Library/Gated.Library.lib.module.js");
            using HttpResponseMessage gatedAtRoot = await client.SendAsync(atRoot, Token);
            gatedAtRoot.StatusCode.Should().Be(HttpStatusCode.Forbidden, "the package's own route refuses this visitor at the root");

            using HttpRequestMessage underMount = AsOperator("/studio/_content/Gated.Library/Gated.Library.lib.module.js");
            using HttpResponseMessage gatedUnderMount = await client.SendAsync(underMount, Token);
            gatedUnderMount.StatusCode.Should().Be(HttpStatusCode.NotFound, "the studio never serves what the host would refuse, from its web root either");
            (await gatedUnderMount.Content.ReadAsStringAsync(Token)).Should().NotContain("host-owned");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>
    /// The endpoint routing chooses is the one that answers under the mount, with the route values it sees at the root: a package's own
    /// route, not the web root's copy of its file.
    /// </summary>
    [Fact]
    public async Task A_package_route_answers_under_the_mount_with_the_route_values_it_sees_at_the_root()
    {
        await using WebApplication app = CreateApp(configureBuilder: static builder =>
            builder.Environment.WebRootFileProvider = new TestFileProvider(new Dictionary<string, byte[]>
            {
                ["_content/Open.Library/Open.Library.lib.module.js"] = "from the web root"u8.ToArray(),
            }));
        app.MapMethods("_content/Open.Library/{**path}", ["GET", "HEAD"], static (string path) => Results.Text("served by the package's route: " + path, "text/javascript"))
            .AllowAnonymous();
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage response = await client.GetAsync(new Uri("/studio/_content/Open.Library/Open.Library.lib.module.js", UriKind.Relative), Token);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            (await response.Content.ReadAsStringAsync(Token)).Should().Be("served by the package's route: Open.Library.lib.module.js");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>
    /// Routing ranks a literal route above a catch-all, so where <c>MapStaticAssets</c> maps the file anonymously beside a package's gated
    /// route, the root serves it to anyone and so does the mirror: the forward asks the policy of the route routing chooses, not of every
    /// route that matches.
    /// </summary>
    [Fact]
    public async Task A_literal_route_beats_a_gated_package_route_under_the_mount_as_at_the_root()
    {
        await using WebApplication app = CreateFailClosedApp();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapMethods("/_content/Gated.Library/Gated.Library.lib.module.js", ["GET", "HEAD"], static () => Results.Text("the literal route's", "text/javascript"))
            .AllowAnonymous();
        app.MapMethods("_content/Gated.Library/{**path}", ["GET", "HEAD"], static (string path) => Results.Text("host-owned gated " + path, "text/javascript"))
            .RequireAuthorization("nobody");
        app.MapDataStudio().RequireAuthorization();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpRequestMessage atRoot = AsOperator("/_content/Gated.Library/Gated.Library.lib.module.js");
            using HttpResponseMessage root = await client.SendAsync(atRoot, Token);
            root.StatusCode.Should().Be(HttpStatusCode.OK);
            (await root.Content.ReadAsStringAsync(Token)).Should().Be("the literal route's");

            using HttpRequestMessage underMount = AsOperator("/studio/_content/Gated.Library/Gated.Library.lib.module.js");
            using HttpResponseMessage mirrored = await client.SendAsync(underMount, Token);
            mirrored.StatusCode.Should().Be(HttpStatusCode.OK, "the root serves this visitor the literal route's file");
            (await mirrored.Content.ReadAsStringAsync(Token)).Should().Be("the literal route's");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>
    /// A route is a candidate only where routing would match it: a host's fallback (<c>{*path:nonfile}</c>) is not one for a file name,
    /// whose constraint it fails, so its policy does not refuse a package file of the web root; for a path with no extension it is, and its
    /// policy decides.
    /// </summary>
    [Fact]
    public async Task A_constrained_host_route_is_a_candidate_only_where_its_constraint_holds()
    {
        await using WebApplication app = CreateApp(configureBuilder: static builder =>
        {
            builder.Services.AddAuthorization(static options => options.AddPolicy("nobody", static policy => policy.RequireAssertion(static _ => false)));
            builder.Environment.WebRootFileProvider = new TestFileProvider(new Dictionary<string, byte[]>
            {
                ["_content/Other.Library/css/site.css"] = ".other { }"u8.ToArray(),
                ["_content/Other.Library/no-extension"] = "host-owned extensionless"u8.ToArray(),
            });
        });
        app.MapFallback(static () => Results.Text("the host's fallback")).RequireAuthorization("nobody");
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage file = await client.GetAsync(new Uri("/studio/_content/Other.Library/css/site.css", UriKind.Relative), Token);
            file.StatusCode.Should().Be(HttpStatusCode.OK, "the fallback's nonfile constraint keeps it off a file name, as routing does");
            (await file.Content.ReadAsStringAsync(Token)).Should().Be(".other { }");

            using HttpResponseMessage extensionless = await client.GetAsync(new Uri("/studio/_content/Other.Library/no-extension", UriKind.Relative), Token);
            extensionless.StatusCode.Should().Be(HttpStatusCode.NotFound, "the fallback is what routing chooses for this path, and its policy refuses the visitor");
            (await extensionless.Content.ReadAsStringAsync(Token)).Should().NotContain("host-owned").And.NotContain("fallback");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>
    /// A conventional route's endpoint matches only its own controller and action, as routing matches it: a host's
    /// <c>{controller}/{action}/{id?}</c> endpoint for <c>Home/Index</c>, behind a policy no one passes, is no candidate for a package file.
    /// </summary>
    [Fact]
    public async Task A_conventional_route_is_a_candidate_only_for_its_own_controller_and_action()
    {
        await using WebApplication app = CreateApp(configureBuilder: static builder =>
        {
            builder.Services.AddAuthorization(static options => options.AddPolicy("nobody", static policy => policy.RequireAssertion(static _ => false)));
            builder.Environment.WebRootFileProvider = new TestFileProvider(new Dictionary<string, byte[]>
            {
                ["_content/" + PackageInitializer] = "export function afterWebStarted() { }"u8.ToArray(),
            });
        });
        RoutePattern conventional = RoutePatternFactory.Parse(
            "{controller}/{action}/{**rest}",
            defaults: null,
            parameterPolicies: null,
            requiredValues: new { controller = "Home", action = "Index" });
        RouteEndpoint homeIndex = new(
            static context => context.Response.WriteAsync("the Home controller", context.RequestAborted),
            conventional,
            order: 0,
            new EndpointMetadataCollection(new AuthorizeAttribute("nobody")),
            "Home/Index");
        ((IEndpointRouteBuilder) app).DataSources.Add(new DefaultEndpointDataSource(homeIndex));
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage response = await client.GetAsync(new Uri("/studio/_content/" + PackageInitializer, UriKind.Relative), Token);

            response.StatusCode.Should().Be(HttpStatusCode.OK, "the endpoint requires controller Home, and the path names _content");
            (await response.Content.ReadAsStringAsync(Token)).Should().Contain("afterWebStarted");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>
    /// <c>MapStaticAssets</c> maps a file's gzip (and, published, Brotli) copy on the file's own route beside the file, and routing picks
    /// between them by <c>Accept-Encoding</c>, never as an ambiguity: the copy is no rival to the file under the mount (REVIEW-164-C).
    /// </summary>
    [Fact]
    public async Task A_content_encoded_copy_of_a_file_is_no_rival_to_the_file()
    {
        await using WebApplication app = CreateApp();
        app.MapMethods("_content/" + PackageInitializer, ["GET", "HEAD"], static () => Results.Text("the plain file", "text/javascript"))
            .AllowAnonymous();
        app.MapMethods("_content/" + PackageInitializer, ["GET", "HEAD"], static () => Results.Text("the gzip copy", "text/javascript"))
            .AllowAnonymous()
            .WithMetadata(new ContentEncodingMetadata("gzip", 1.0));
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage response = await client.GetAsync(new Uri("/studio/_content/" + PackageInitializer, UriKind.Relative), Token);

            response.StatusCode.Should().Be(HttpStatusCode.OK, "the plain file and its gzip copy are no ambiguity");
            (await response.Content.ReadAsStringAsync(Token)).Should().Be("the plain file");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>
    /// With no <c>blazor.web.js</c> in the host's web root, the studio runs the host's endpoint on the script's exact route, and
    /// <c>MapStaticAssets</c> maps the script's gzip copy on that route ahead of the file: the copy is passed over for the plain file,
    /// which is right whatever the request accepts (REVIEW-164-D).
    /// </summary>
    [Fact]
    public async Task The_framework_scripts_gzip_copy_mapped_first_is_passed_over_for_the_plain_file()
    {
        await using WebApplication app = CreateApp();
        app.MapMethods("/_framework/blazor.web.js", ["GET", "HEAD"], static () => Results.Text("the gzip copy", "text/javascript"))
            .AllowAnonymous()
            .WithMetadata(new ContentEncodingMetadata("gzip", 1.0));
        app.MapMethods("/_framework/blazor.web.js", ["GET", "HEAD"], static () => Results.Text("// the plain file", "text/javascript"))
            .AllowAnonymous();
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage script = await client.GetAsync(new Uri("/studio/_framework/blazor.web.js", UriKind.Relative), Token);

            script.StatusCode.Should().Be(HttpStatusCode.OK);
            (await script.Content.ReadAsStringAsync(Token)).Should().Be("// the plain file");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>
    /// The script's exact-route tier runs only a route routing could choose for the request: one the host restricts to another host is
    /// passed over for the route beside it that any host may use (REVIEW-22DF).
    /// </summary>
    [Fact]
    public async Task The_framework_scripts_route_for_another_host_is_passed_over()
    {
        await using WebApplication app = CreateApp();
        app.MapMethods("/_framework/blazor.web.js", ["GET", "HEAD"], static () => Results.Text("// another host's", "text/javascript"))
            .AllowAnonymous()
            .RequireHost("other.example");
        app.MapMethods("/_framework/blazor.web.js", ["GET", "HEAD"], static () => Results.Text("// any host's", "text/javascript"))
            .AllowAnonymous();
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage script = await client.GetAsync(new Uri("/studio/_framework/blazor.web.js", UriKind.Relative), Token);

            script.StatusCode.Should().Be(HttpStatusCode.OK);
            (await script.Content.ReadAsStringAsync(Token)).Should().Be("// any host's", "the test server's host is localhost");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>
    /// An endpoint routing never matches is no candidate (REVIEW-164-C): a conventional route's link-generation endpoint, which suppresses
    /// matching, and a dynamic endpoint, whose transformer decides at the root and whose delegate is never run. The web root's file is served.
    /// </summary>
    [Fact]
    public async Task Endpoints_routing_never_matches_are_no_candidates()
    {
        await using WebApplication app = CreateApp(configureBuilder: static builder =>
            builder.Environment.WebRootFileProvider = new TestFileProvider(new Dictionary<string, byte[]>
            {
                ["_content/" + PackageInitializer] = "from the web root"u8.ToArray(),
            }));
        RouteEndpoint linkGeneration = new(
            static _ => Task.CompletedTask,
            RoutePatternFactory.Parse(
                "{controller=Home}/{action=Index}/{id?}",
                defaults: null,
                parameterPolicies: null,
                requiredValues: new { controller = RoutePattern.RequiredValueAny, action = RoutePattern.RequiredValueAny }),
            order: 0,
            new EndpointMetadataCollection(new SuppressMatchingMetadata()),
            "Route: default");
        RouteEndpoint dynamic = new(
            static _ => throw new InvalidOperationException("This endpoint is not expected to be executed directly."),
            RoutePatternFactory.Parse("{**slug}"),
            order: 0,
            new EndpointMetadataCollection(new DynamicMetadata()),
            "Dynamic {**slug}");
        ((IEndpointRouteBuilder) app).DataSources.Add(new DefaultEndpointDataSource(linkGeneration, dynamic));
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage response = await client.GetAsync(new Uri("/studio/_content/" + PackageInitializer, UriKind.Relative), Token);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            (await response.Content.ReadAsStringAsync(Token)).Should().Be("from the web root");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>A route the host restricts to another host name is no candidate, as routing's host policy rules it out (REVIEW-164-C).</summary>
    [Fact]
    public async Task A_route_for_another_host_is_no_candidate()
    {
        await using WebApplication app = CreateApp(configureBuilder: static builder =>
            builder.Environment.WebRootFileProvider = new TestFileProvider(new Dictionary<string, byte[]>
            {
                ["_content/" + PackageInitializer] = "from the web root"u8.ToArray(),
            }));
        app.MapGet("/_content/" + PackageInitializer, static () => Results.Text("another host's", "text/javascript")).RequireHost("other.example");
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage response = await client.GetAsync(new Uri("/studio/_content/" + PackageInitializer, UriKind.Relative), Token);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            (await response.Content.ReadAsStringAsync(Token)).Should().Be("from the web root", "the test server's host is localhost");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>
    /// On one path, with equal order, precedence and methods, routing's host policy prefers a route restricted to the request's host
    /// over one open to any host, and so does the forward (REVIEW-164-D): the mirror answers as the root does, not 404 as for two
    /// routes routing could not choose between.
    /// </summary>
    [Fact]
    public async Task A_route_restricted_to_the_requests_host_beats_one_open_to_any_host_as_at_the_root()
    {
        await using WebApplication app = CreateApp();
        app.MapGet("/_content/" + PackageInitializer, static () => Results.Text("any host's", "text/javascript")).AllowAnonymous();
        app.MapGet("/_content/" + PackageInitializer, static () => Results.Text("localhost's", "text/javascript")).RequireHost("localhost").AllowAnonymous();
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage root = await client.GetAsync(new Uri("/_content/" + PackageInitializer, UriKind.Relative), Token);
            root.StatusCode.Should().Be(HttpStatusCode.OK);
            (await root.Content.ReadAsStringAsync(Token)).Should().Be("localhost's", "the test server's host is localhost, and routing prefers the restricted route");

            using HttpResponseMessage response = await client.GetAsync(new Uri("/studio/_content/" + PackageInitializer, UriKind.Relative), Token);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            (await response.Content.ReadAsStringAsync(Token)).Should().Be("localhost's", "the forward chooses as routing does");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>The metadata a dynamic endpoint carries (MVC's <c>MapDynamicControllerRoute</c> marks its endpoint so).</summary>
    private sealed class DynamicMetadata : IDynamicEndpointMetadata
    {
        public bool IsDynamic => true;
    }

    /// <summary>A host's authorization handler that judges the request it is asked about by its path and its resource.</summary>
    private sealed class RootPathRequirement : IAuthorizationRequirement
    {
        public const string Policy = "root-path";

        public const string RootPath = "/_framework/rooted.js";
    }

    private sealed class RootPathHandler : AuthorizationHandler<RootPathRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, RootPathRequirement requirement)
        {
            if (context.Resource is HttpContext http && http.Request.Path == RootPathRequirement.RootPath)
            {
                context.Succeed(requirement);
            }

            return Task.CompletedTask;
        }
    }

    /// <summary>An endpoint that states its authorization only as requirement data, as an attribute implementing it would.</summary>
    private sealed class FailingRequirementData : IAuthorizationRequirementData
    {
        public IEnumerable<IAuthorizationRequirement> GetRequirements() => [new AssertionRequirement(static _ => false)];
    }

    /// <summary>
    /// <c>UseAuthorization</c> judges a request to the root path: a handler of the host's reads the <see cref="HttpContext" />
    /// as the resource and the path as the root's. The forward evaluates the root endpoint's policy the same way, so a handler
    /// that admits the root request admits the mirrored one (the studio sees what the host would see), while the same handler
    /// refuses a request whose path is the mirror's.
    /// </summary>
    [Fact]
    public async Task The_roots_authorization_is_evaluated_as_the_middleware_would_with_the_http_context_and_the_root_path()
    {
        await using WebApplication app = CreateFailClosedApp(static builder =>
        {
            builder.Services.AddSingleton<IAuthorizationHandler, RootPathHandler>();
            builder.Services.Configure<AuthorizationOptions>(static options =>
                options.AddPolicy(RootPathRequirement.Policy, static policy => policy.AddRequirements(new RootPathRequirement())));
        });
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet(RootPathRequirement.RootPath, static () => Results.Text("host-owned rooted", "text/javascript")).RequireAuthorization(RootPathRequirement.Policy);
        app.MapDataStudio().RequireAuthorization();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpRequestMessage rootRequest = AsOperator(RootPathRequirement.RootPath);
            using HttpResponseMessage root = await client.SendAsync(rootRequest, Token);
            root.StatusCode.Should().Be(HttpStatusCode.OK, "the handler admits the root request");

            using HttpRequestMessage mirrorRequest = AsOperator("/studio" + RootPathRequirement.RootPath);
            using HttpResponseMessage mirror = await client.SendAsync(mirrorRequest, Token);
            mirror.StatusCode.Should().Be(HttpStatusCode.OK, "the evaluation sees the root path and the HttpContext, as the middleware would");
            (await mirror.Content.ReadAsStringAsync(Token)).Should().Contain("host-owned rooted");

            // The control: the very same policy refuses a request that carries the mirror's path.
            DefaultHttpContext asMirror = new();
            asMirror.Request.Path = "/studio" + RootPathRequirement.RootPath;
            ClaimsPrincipal user = new(new ClaimsIdentity("test"));
            IAuthorizationService authorization = app.Services.GetRequiredService<IAuthorizationService>();
            (await authorization.AuthorizeAsync(user, asMirror, RootPathRequirement.Policy)).Succeeded.Should().BeFalse();

            // Whatever the evaluation did to the request, it put the mirror's path and endpoint back.
            using HttpRequestMessage again = AsOperator("/studio/_framework/nothing-here.js");
            using HttpResponseMessage missing = await client.SendAsync(again, Token);
            missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>An endpoint that states only an <see cref="IAuthorizationRequirementData" /> is judged by it, not by the fallback.</summary>
    [Fact]
    public async Task A_root_endpoint_that_states_only_requirement_data_is_refused_through_the_mirror_when_the_requirement_fails()
    {
        await using WebApplication app = CreateFailClosedApp();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/_framework/requirement-data.js", static () => Results.Text("host-owned data", "text/javascript")).WithMetadata(new FailingRequirementData());
        app.MapDataStudio().RequireAuthorization();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpRequestMessage rootRequest = AsOperator("/_framework/requirement-data.js");
            using HttpResponseMessage root = await client.SendAsync(rootRequest, Token);
            root.StatusCode.Should().Be(HttpStatusCode.Forbidden, "the host's own middleware refuses an authenticated visitor");

            using HttpRequestMessage mirrorRequest = AsOperator("/studio/_framework/requirement-data.js");
            using HttpResponseMessage mirror = await client.SendAsync(mirrorRequest, Token);
            mirror.StatusCode.Should().Be(HttpStatusCode.NotFound, "the studio never serves what the host would refuse");
            (await mirror.Content.ReadAsStringAsync(Token)).Should().NotContain("host-owned");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>The web-root branch is held to the <c>FallbackPolicy</c> too, even under an <c>AllowAnonymous()</c> mapping.</summary>
    [Fact]
    public async Task A_web_root_framework_file_is_held_to_the_fallback_policy_under_an_anonymous_mapping()
    {
        await using WebApplication app = CreateFailClosedApp(static builder =>
            builder.Environment.WebRootFileProvider = new TestFileProvider(new Dictionary<string, byte[]>
            {
                ["_framework/host-owned.js"] = "// host-owned"u8.ToArray(),
            }));
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage anonymous = await client.GetAsync(new Uri("/studio/_framework/host-owned.js", UriKind.Relative), Token);
            anonymous.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await anonymous.Content.ReadAsStringAsync(Token)).Should().NotContain("host-owned");

            using HttpRequestMessage request = AsOperator("/studio/_framework/host-owned.js");
            using HttpResponseMessage authenticated = await client.SendAsync(request, Token);
            authenticated.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>A GET to the mirror never runs a handler the host mapped for another method at the same path.</summary>
    [Fact]
    public async Task A_get_to_the_mirror_does_not_run_a_root_endpoint_for_another_method()
    {
        int ran = 0;
        await using WebApplication app = CreateApp();
        app.MapPost("/_framework/x.js", () =>
        {
            ran++;
            return Results.Text("posted", "text/javascript");
        }).AllowAnonymous();
        app.MapDataStudio().AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage response = await client.GetAsync(new Uri("/studio/_framework/x.js", UriKind.Relative), Token);

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
            ran.Should().Be(0);
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    /// <summary>Records every path the web root is asked for, so a test can prove what the guard kept from the provider.</summary>
    private sealed class RecordingFileProvider(IFileProvider inner) : IFileProvider
    {
        private readonly List<string> asked = [];

        public IReadOnlyList<string> Asked
        {
            get
            {
                lock (asked)
                {
                    return [.. asked];
                }
            }
        }

        public IDirectoryContents GetDirectoryContents(string subpath) => inner.GetDirectoryContents(subpath);

        public IFileInfo GetFileInfo(string subpath)
        {
            lock (asked)
            {
                asked.Add(subpath);
            }

            return inner.GetFileInfo(subpath);
        }

        public IChangeToken Watch(string filter) => inner.Watch(filter);
    }

    [Fact]
    public async Task Every_page_of_the_shared_studio_is_mapped_under_postgres_and_no_Marten_page_is()
    {
        await using WebApplication app = CreateApp();
        app.MapDataStudio().AllowAnonymous();

        string[] pages =
        [
            .. RouteEndpoints(app)
                .Where(static x => x.Metadata.GetMetadata<StudioEndpointMarker>() is { IsPage: true })
                .Select(static x => x.RoutePattern.RawText!)
                .Distinct()
                .Order(StringComparer.Ordinal),
        ];

        pages.Should().Contain(["/studio", "/studio/postgres", "/studio/postgres/query", "/studio/postgres/database", "/studio/postgres/database/object",
            "/studio/postgres/database/row", "/studio/postgres/database/sessions", "/studio/postgres/relationships", "/studio/postgres/health",
            "/studio/activity"]);
        pages.Should().OnlyContain(static x => x == "/studio" || x.StartsWith("/studio/", StringComparison.Ordinal));
        pages.Should().OnlyContain(static x => x == "/studio" || x == "/studio/activity" || x == "/studio/postgres" || x.StartsWith("/studio/postgres/", StringComparison.Ordinal),
            "a page is the shell's own or below the Postgres module's segment, never at a bare 1.x address");
        pages.Should().NotContain(static x => x.Contains("documents", StringComparison.Ordinal)
            || x.Contains("events", StringComparison.Ordinal)
            || x.Contains("projections", StringComparison.Ordinal)
            || x.Contains("schema", StringComparison.Ordinal)
            || x.Contains("config", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_pattern_at_the_map_site_moves_the_studio()
    {
        await using WebApplication app = CreateApp();
        app.MapDataStudio("/ops/db").AllowAnonymous();
        await app.StartAsync(Token);
        try
        {
            using HttpClient client = app.GetTestClient();

            using HttpResponseMessage page = await client.GetAsync(new Uri("/ops/db/postgres", UriKind.Relative), Token);
            page.StatusCode.Should().Be(HttpStatusCode.OK);
            (await page.Content.ReadAsStringAsync(Token)).Should().Contain("<base href=\"/ops/db/\"");

            using HttpResponseMessage old = await client.GetAsync(new Uri("/studio", UriKind.Relative), Token);
            old.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("postgres")]
    [InlineData("/a/{id}")]
    [InlineData("/a//b")]
    public async Task An_invalid_pattern_at_the_map_site_is_rejected(string pattern)
    {
        await using WebApplication app = CreateApp();

        Action map = () => app.MapDataStudio(pattern);

        map.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task A_configured_policy_covers_the_pages_and_the_circuit()
    {
        await using WebApplication app = CreateApp(
            static options => options.AuthorizationPolicy = "ops",
            configureBuilder: static builder => builder.Services.AddAuthorization(static options => options.AddPolicy("ops", static policy => policy.RequireAssertion(static _ => true))));
        app.MapDataStudio();

        List<RouteEndpoint> studio = [.. RouteEndpoints(app).Where(static x => x.Metadata.GetMetadata<StudioEndpointMarker>() is not null)];

        studio.Should().NotBeEmpty();
        studio.Should().OnlyContain(static x => x.Metadata.GetOrderedMetadata<IAuthorizeData>().Any(static y => y.Policy == "ops"));
    }

    /// <summary>
    /// Registering the studio and never mapping it changes nothing about how the host starts, as the Marten module's twin
    /// (<c>BrowseDatabaseOptionsTests</c>) holds: no options are built (the configure callback never runs), the
    /// application's data source is never resolved, and nothing is logged at Warning or above - with <c>"*"</c> and no
    /// <c>SqlConsoleRole</c> configured, which a host that did map the studio would be warned about (event 9230).
    /// </summary>
    [Fact]
    public async Task Registering_without_mapping_changes_nothing_and_starts()
    {
        CapturingLoggerProvider logs = new();
        int configured = 0;
        int resolved = 0;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        builder.Services.AddSingleton(_ =>
        {
            Interlocked.Increment(ref resolved);
            return NpgsqlDataSource.Create(ConnectionString);
        });
        builder.Services.AddDataStudio().AddPostgres(options =>
        {
            Interlocked.Increment(ref configured);
            options.BrowsableSchemas.Add("*");
        });

        await using WebApplication app = builder.Build();

        await app.StartAsync(Token);
        await app.StopAsync(Token);

        RouteEndpoints(app).Should().BeEmpty("nothing is mapped until the host maps it");
        configured.Should().Be(0, "nothing built PostgresOptions for a host that never mapped the studio");
        resolved.Should().Be(0, "nothing resolved the application's NpgsqlDataSource for a studio nobody can open");
        logs.Entries.Should().NotBeEmpty("the capture is the host's own logger, and the host logged its start through it");
        logs.Entries.Should().NotContain(static x => x.Level >= LogLevel.Warning);
    }
}
