#region License
/*
 * Ported from Quartz.NET's Quartz.Dashboard (Apache-2.0, same author).
 *
 * All content copyright Marko Lahma, unless otherwise indicated. All rights reserved.
 *
 * Licensed under the Apache License, Version 2.0 (the "License"); you may not
 * use this file except in compliance with the License. You may obtain a copy
 * of the License at
 *
 *   http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS, WITHOUT
 * WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied. See the
 * License for the specific language governing permissions and limitations
 * under the License.
 *
 */
#endregion

using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

using DataStudio.Services.Settings;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Constraints;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.AspNetCore.Routing.Template;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Net.Http.Headers;

namespace DataStudio.Internal;

/// <summary>
/// Maps the shell's pages, circuit and assets under its mount path - D11's sub-path mounting, ported from
/// Quartz.Dashboard, serving every registered module.
/// </summary>
/// <remarks>
/// <para>
/// <c>MapDataStudio()</c> validates its pattern, writes it onto the shell's options and calls
/// <see cref="Map{TRoot}" /> with its root component; everything after that is here, driven by the shell's
/// descriptor and settings and by nothing a module's own types say.
/// </para>
/// <para>
/// <b>Pages are re-rooted per assembly.</b> A page endpoint is rebased when its component's assembly is one of
/// <see cref="StudioShellDescriptor.PageAssemblies" />, from <em>that</em> assembly's compile-time root - so a studio whose
/// pages live in two assemblies, each with its own root, mounts both under one path.
/// </para>
/// <para>
/// <b>Assets are the shared assembly's.</b> The stylesheet, the script and the packaged framework script are static web
/// assets of the assembly this file is compiled into, served under <c>_content/{that assembly's name}/</c> - so the
/// mirror follows the files wherever they ship, with no studio naming its package here.
/// </para>
/// </remarks>
internal static class StudioEndpointMapper
{
    private const string BlazorCircuitPath = "/_blazor";

    private const string OpaqueRedirectPath = "/_framework/opaque-redirect";

    /// <summary>The folder of the address where the .NET 11 SDK's browser tools ask whether Hot Reload is on (<see cref="YieldHotReloadSettingsToTheHost" />).</summary>
    private const string HotReloadSettingsFolder = "/_framework/dotnet-browser-tools";

    private const string HotReloadSettingsFile = "hot-reload-settings.json";

    private const string HotReloadSettingsPath = HotReloadSettingsFolder + "/" + HotReloadSettingsFile;

    /// <summary>
    /// <see cref="HotReloadSettingsPath" /> as a parameter that matches only that file: the same address, with a lower route precedence than the
    /// literal the framework maps.
    /// </summary>
    private static readonly RoutePattern HotReloadSettingsYieldingPattern = RoutePatternFactory.Parse(
        HotReloadSettingsFolder + "/{file}",
        defaults: null,
        parameterPolicies: new RouteValueDictionary { ["file"] = new StringRouteConstraint(HotReloadSettingsFile) });

    /// <summary>The host's Blazor framework tree, whose files <see cref="MapHostFiles" /> forwards under the mount path.</summary>
    private const string FrameworkFolder = "_framework";

    /// <summary>The host's static web assets of every package, whose files <see cref="MapHostFiles" /> forwards under the mount path, this package's own excepted.</summary>
    private const string ContentFolder = "_content";

    private const string FrameworkScriptPath = "/_framework/blazor.web.js";

    /// <summary>Where the host's own copy sits in its web root, when it has one.</summary>
    private const string HostFrameworkScriptAssetPath = "_framework/blazor.web.js";

    private static readonly string AssetPackage = typeof(StudioEndpointMapper).Assembly.GetName().Name!;

    /// <summary>The static web asset root this assembly's files are served under: <c>_content/DataStudio</c>.</summary>
    internal static readonly string AssetRoot = "_content/" + AssetPackage;

    /// <summary>Where this package's copy of the framework script sits, as a static web asset of the shared assembly.</summary>
    private static readonly string PackagedFrameworkScriptAssetPath = AssetRoot + "/_framework/blazor.web.js";

    private static readonly FileExtensionContentTypeProvider ContentTypeProvider = new();

    private const char BackslashChar = (char) 92;

    private const char NulChar = (char) 0;

    private static readonly string[] GetAndHeadMethods = ["GET", "HEAD"];

    private static readonly ConcurrentDictionary<string, (long Length, DateTimeOffset LastModified, EntityTagHeaderValue ETag)> ETagCache = new();

    /// <summary>
    /// The template matcher of each host endpoint <see cref="BestRootEndpoints" /> has looked at, built once: an endpoint's route never
    /// changes, and an endpoint a host's data source replaces is collected with its entry.
    /// </summary>
    private static readonly ConditionalWeakTable<RouteEndpoint, TemplateMatcher> RootMatchers = new();

    /// <summary>
    /// Refuses a <c>MapDataStudio()</c> call in an application that did not call <c>AddDataStudio()</c>, or that added no module to it: the shell
    /// maps what its modules registered, and with none there is nothing to serve. Asked first, before a map call writes anything onto an options
    /// instance.
    /// </summary>
    /// <param name="builder">The host's endpoint route builder.</param>
    /// <exception cref="InvalidOperationException">The shell was never added, or no module was.</exception>
    internal static void RequireRegistered(IEndpointRouteBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (builder.ServiceProvider.GetService<ShellRegistrationMarker>() is null)
        {
            throw new InvalidOperationException(
                "MapDataStudio() was called in an application that did not call AddDataStudio(): register the shell with services.AddDataStudio() and add a "
                + "module to it, as in services.AddDataStudio().AddPostgres(), before mapping it.");
        }

        if (!builder.ServiceProvider.GetServices<IStudioModule>().Any())
        {
            throw new InvalidOperationException(
                "MapDataStudio() was called in an application that added no module to Data Studio: add one to the builder AddDataStudio() returns, "
                + "with AddPostgres(), AddMarten() or the Add…() call of another installed module.");
        }
    }

    /// <summary>
    /// Maps the studio rooted at <typeparamref name="TRoot" /> under <see cref="IShellSettings.TrimmedPath" />, with the
    /// endpoint markers the startup guard reads, and answers one builder that covers everything it mapped.
    /// </summary>
    /// <typeparam name="TRoot">The studio's root component, whose assembly is the page discovery root.</typeparam>
    /// <param name="builder">The host's endpoint route builder.</param>
    internal static IEndpointConventionBuilder Map<TRoot>(IEndpointRouteBuilder builder)
        where TRoot : IComponent
    {
        ArgumentNullException.ThrowIfNull(builder);

        IShellSettings settings = builder.ServiceProvider.GetRequiredService<IShellSettings>();
        StudioShellDescriptor descriptor = builder.ServiceProvider.GetRequiredService<StudioShellDescriptor>();

        // Built here, before anything is mapped, so that a page template outside its assembly's root or a relative
        // route two pages claim makes MapDataStudio() throw at startup - not the first request for a page, and not an
        // AmbiguousMatchException between two endpoints on one pattern.
        _ = descriptor.Routes;

        builder.ServiceProvider.GetRequiredService<StudioMappedEndpoints>().Track(builder);

        string studioPath = settings.TrimmedPath;

        // The pages already carry their compile-time root in their @page directives, so the components root is mapped
        // at the application root and everything it produced is re-rooted below.
        RazorComponentsEndpointConventionBuilder components = builder
            .MapRazorComponents<TRoot>()
            .AddInteractiveServerRenderMode();

        // A page assembly other than the root's is discovered only when it is added - and only those the descriptor
        // names, so a mapping never serves a page of an assembly the studio does not own.
        System.Reflection.Assembly[] additional =
        [
            .. descriptor.PageAssemblies
                .Select(static x => x.Assembly)
                .Where(static x => x != typeof(TRoot).Assembly)
                .Distinct(),
        ];

        if (additional.Length > 0)
        {
            components.AddAdditionalAssemblies(additional);
        }

        // Every mount is studio-rooted, the default included. MapRazorComponents registers the
        // Blazor circuit at the application's own /_blazor, so a host that has its own Blazor app - and
        // therefore its own MapRazorComponents - ends up with two endpoints on the same route and every
        // POST /_blazor/negotiate in the process becomes an AmbiguousMatchException. There is no variant
        // of "mount the studio and change nothing about the host" that leaves those at the root, so the
        // studio always takes its plumbing with it: its circuit, its opaque-redirect endpoint, its
        // framework script and its asset mirror all live under the path, and the shell renders a
        // studio-rooted <base href> so the browser asks for them there. It is also what a reverse proxy
        // that forwards only the studio prefix needs.
        components.Add(endpointBuilder => ReRootUnderStudioPath(endpointBuilder, studioPath, descriptor));

        // One framework endpoint stays at the root, because the browser asks for it there: ASP.NET Core 11's Hot Reload settings, which a host
        // with a Blazor app of its own maps too. The studio's copy yields to the host's.
        components.Add(YieldHotReloadSettingsToTheHost);

        // The studio has no form, so it needs no antiforgery token - and requiring one would be a
        // middleware-ordering requirement on the host, which is the one thing registering the studio must
        // never impose. MapRazorComponents stamps IAntiforgeryMetadata that *requires* validation on every
        // page endpoint, and the framework then refuses to serve an endpoint carrying it when
        // UseAntiforgery() is not in the pipeline: an API-only host that mapped the studio got 500 for
        // GET /marten with "Endpoint … contains anti-forgery metadata, but a middleware was not found".
        // Saying it here rather than leaving it to the host keeps the mutations covered by what actually
        // covers them - every one of them is a Blazor event over the circuit, and SignalR's own
        // same-origin check is what stands between a cross-site page and that circuit. A host that does
        // call UseAntiforgery() is unaffected: the middleware simply has nothing to validate here.
        components.DisableAntiforgery();

        // Serve the studio's static web assets through endpoint routing as a fallback for hosts that do
        // not configure UseStaticFiles()/MapStaticAssets() (API-only projects, for instance). The root
        // copy stays for hosts that do not path-forward; the mirror under the studio path is what the
        // studio-rooted <base href> actually resolves to.
        List<IEndpointConventionBuilder> assetEndpoints =
        [
            MapStudioStaticAssets(builder, pathPrefix: string.Empty),
            MapStudioStaticAssets(builder, pathPrefix: studioPath),
            MapStudioFrameworkScript(builder, studioPath)
        ];

        // Not asset endpoints, and deliberately not in the list above. The asset endpoints serve this package's own
        // content (and the framework script, which is public by nature), so they may opt out of authorization. These two
        // forward to files the HOST owns - its _framework tree and every other package's static web assets - and the host may
        // have put them behind its own policy or a fail-closed FallbackPolicy: they are governed exactly as the page that
        // imports them is - by the studio's policy when there is one, else by whatever the caller said about the mapping
        // (StudioConventionBuilder) and the host's FallbackPolicy.
        //
        // At a root mount (Path = "/") there is nothing to forward: the studio's relative requests already reach the host's own
        // /_framework and /_content, and a catch-all there would be an endpoint of the studio standing on the host's own route
        // space, answering for files the host serves itself and governed by the studio's policy instead of the host's.
        RouteHandlerBuilder[] hostFiles = studioPath.Length > 0
            ? [MapHostFiles(builder, studioPath, FrameworkFolder), MapHostFiles(builder, studioPath, ContentFolder)]
            : [];

        if (!string.IsNullOrWhiteSpace(settings.AuthorizationPolicy))
        {
            string policyName = settings.AuthorizationPolicy;

            // Gate the static assets with the same policy as the rest of the studio so the endpoints carry
            // explicit authorization metadata and keep working in applications that use a fail-closed
            // FallbackPolicy.
            foreach (IEndpointConventionBuilder assetEndpoint in assetEndpoints)
            {
                assetEndpoint.RequireAuthorization(policyName);
            }

            // The components builder holds only the studio's endpoints - its pages and its circuit - so
            // the policy covers them all, which is also what keeps /_blazor reachable under a fail-closed
            // FallbackPolicy.
            components.RequireAuthorization(policyName);
            foreach (RouteHandlerBuilder forward in hostFiles)
            {
                forward.RequireAuthorization(policyName);
            }
        }
        else
        {
            // Without a studio policy the studio adds no authorization of its own. The static asset
            // endpoints opt out so applications enforcing a fail-closed FallbackPolicy can still load the
            // studio's CSS and JS; the files are public package content.
            foreach (IEndpointConventionBuilder assetEndpoint in assetEndpoints)
            {
                assetEndpoint.AllowAnonymous();
            }

            // The pages and the circuit are deliberately left without metadata, so a host FallbackPolicy
            // or a RequireAuthorization() on the returned builder governs both. Stamping AllowAnonymous on
            // /_blazor here - which is what this used to do, to keep the circuit reachable under a
            // fail-closed FallbackPolicy - opened a circuit to anyone in every application that authorized
            // the studio with RequireAuthorization() on the builder instead of the option: the pages
            // answered 401 while POST /_blazor/negotiate answered 200, and a replayed prerender descriptor
            // then ran the studio's components against the source. The circuit is reachable because whatever
            // the caller said about the studio now reaches it too (StudioConventionBuilder).
        }

        // Says "the studio mapped this", on the pages and on the circuit alike: both are the studio,
        // every remedy the failure message lists reaches both, and an unauthorized circuit is the more
        // dangerous of the two because it is the one that runs components. The static assets have already
        // decided for themselves above and are package content, so they are not the guard's business.
        StudioEndpointMarker pageMarker = new(StudioShellIdentity.Surface, StudioShellIdentity.Remedies, isPage: true) { Exposure = descriptor.Exposure };
        StudioEndpointMarker circuitMarker = new(StudioShellIdentity.Surface, StudioShellIdentity.Remedies, isPage: false) { Exposure = descriptor.Exposure };
        components.Add(endpointBuilder =>
            endpointBuilder.Metadata.Add(IsStudioPage(endpointBuilder, descriptor.PageAssemblies) ? pageMarker : circuitMarker));

        return new StudioConventionBuilder(components, hostFiles);
    }

    /// <summary>
    /// Moves one endpoint of the studio's own <c>MapRazorComponents</c> call under the mount path.
    /// </summary>
    /// <remarks>
    /// Three kinds of endpoint come out of that data source. The studio's pages carry their compile-time
    /// root and are rebased onto the configured path, each from its own assembly's root. The SignalR circuit
    /// (<c>/_blazor</c> and its sub-routes) moves wholesale: dispatch does not depend on the route
    /// pattern. So does the enhanced-navigation <c>opaque-redirect</c> endpoint, whose handler reads the
    /// protected URL out of the query string and is equally path-independent - and whose emitted URL is
    /// document-relative, so the studio-rooted <c>&lt;base href&gt;</c> points at the moved copy. Anything
    /// else is left alone.
    /// </remarks>
    internal static void ReRootUnderStudioPath(EndpointBuilder endpointBuilder, string studioPath, StudioShellDescriptor descriptor)
    {
        IReadOnlyList<StudioPageAssembly> pageAssemblies = descriptor.PageAssemblies;

        if (endpointBuilder is not RouteEndpointBuilder routeEndpointBuilder)
        {
            return;
        }

        string? rawText = routeEndpointBuilder.RoutePattern.RawText;
        if (string.IsNullOrEmpty(rawText) || rawText[0] != '/')
        {
            return;
        }

        Type? componentType = GetComponentType(endpointBuilder);
        if (componentType is null)
        {
            if (IsUnder(rawText, BlazorCircuitPath) || IsUnder(rawText, OpaqueRedirectPath))
            {
                routeEndpointBuilder.RoutePattern = RoutePatternFactory.Parse(studioPath + rawText);
            }

            return;
        }

        // The shell's own root is "/", which every one of its pages is below.
        if (RootOf(componentType, pageAssemblies) is not { } assembly || !IsUnder(rawText, assembly.CompileTimeRoot.TrimEnd('/')))
        {
            return;
        }

        // Every page's address below the mount is its template with the assembly's compile-time root replaced by the segment it is served at (v2 step 5):
        // /marten/documents is {mount}/marten/documents, a kit's /database/objects is {mount}/postgres/objects in the Postgres module, the shell's
        // /activity is {mount}/activity and its "/" is the mount itself. A module is never a root of the mount.
        string served = assembly.AddressOf(rawText);
        string address = served.Length == 1 ? string.Empty : served;
        string pattern = studioPath + address;
        routeEndpointBuilder.RoutePattern = RoutePatternFactory.Parse(pattern.Length == 0 ? "/" : pattern);

        if (HomeRedirectOf(componentType, rawText, assembly, descriptor) is { } home)
        {
            RedirectRequestsTo(routeEndpointBuilder, studioPath, home);
        }
    }

    /// <summary>
    /// Ranks the studio's copy of the framework's Hot Reload settings endpoint below a copy the host maps on the same address, so the host's
    /// answers where there is one and the studio's where there is none.
    /// </summary>
    /// <remarks>
    /// In Development, ASP.NET Core 11 maps <c>GET /_framework/dotnet-browser-tools/hot-reload-settings.json</c> for every
    /// <c>MapRazorComponents</c> root (dotnet/aspnetcore#70461), so a host with a Blazor app of its own had two endpoints on one route and the
    /// request answered 500 with an <c>AmbiguousMatchException</c> (#98). The browser tools ask for it at the origin's root, so it cannot move
    /// under the mount as <c>opaque-redirect</c> does. Both copies are already ordered last (<c>int.MaxValue</c>), so no order puts the studio's
    /// after the host's; a lower route precedence does, because routing ranks by order and then by precedence, and a constrained parameter
    /// ranks below a literal segment. The two copies answer the same, but the studio's carries the studio's authorization, which must not
    /// decide the host's own request. Remove this once the framework maps the endpoint once per application.
    /// </remarks>
    /// <param name="endpointBuilder">An endpoint of the studio's own <c>MapRazorComponents</c> call.</param>
    internal static void YieldHotReloadSettingsToTheHost(EndpointBuilder endpointBuilder)
    {
        if (endpointBuilder is RouteEndpointBuilder routeEndpointBuilder
            && string.Equals(routeEndpointBuilder.RoutePattern.RawText, HotReloadSettingsPath, StringComparison.OrdinalIgnoreCase))
        {
            routeEndpointBuilder.RoutePattern = HotReloadSettingsYieldingPattern;
        }
    }

    /// <summary>
    /// The home, below the mount, that the page at <paramref name="template" /> sends a visitor to instead of drawing anything, or
    /// <see langword="null" /> when it draws: the shell's front page when one module is composed (there is nothing to choose), and a module's own
    /// root address when the module's home is another address (the Postgres module's <c>/postgres</c> in a Marten host, whose home is Marten's).
    /// </summary>
    private static string? HomeRedirectOf(Type componentType, string template, StudioPageAssembly assembly, StudioShellDescriptor descriptor)
    {
        if (descriptor.ModuleOf(componentType) is { } module)
        {
            return string.Equals(template, assembly.CompileTimeRoot.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
                && !string.Equals(module.HomeRoute, assembly.Segment, StringComparison.OrdinalIgnoreCase)
                ? module.HomeRoute
                : null;
        }

        return template == "/" && descriptor.Modules.Count == 1 ? descriptor.Modules[0].HomeRoute : null;
    }

    /// <summary>
    /// Answers a GET or HEAD request for the endpoint with a redirect to <c>{PathBase}{mount}/{home}</c> and the request's own query string, as a
    /// path and nothing else. The framework's own redirect from a prerender (<c>NavigationManager.NavigateTo</c>) is an absolute URL built from
    /// the request's scheme and host, which is wrong for a host behind a proxy whose forwarded headers the application does not apply: the visitor
    /// would be sent to <c>http://internal-host/…</c>. The endpoint's metadata, and so its policy and the startup guard's page marker, is untouched,
    /// and any other method still reaches the page.
    /// </summary>
    private static void RedirectRequestsTo(RouteEndpointBuilder endpointBuilder, string studioPath, string home)
    {
        RequestDelegate? page = endpointBuilder.RequestDelegate;
        PathString target = new(studioPath + "/" + home);

        endpointBuilder.RequestDelegate = context =>
        {
            if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
            {
                return page is null ? Task.CompletedTask : page(context);
            }

            context.Response.Redirect(context.Request.PathBase.Add(target).ToUriComponent() + context.Request.QueryString.ToUriComponent());
            return Task.CompletedTask;
        };
    }

    /// <summary>The page assembly of <paramref name="componentType" />, or <see langword="null" /> when it is not a page assembly.</summary>
    private static StudioPageAssembly? RootOf(Type componentType, IReadOnlyList<StudioPageAssembly> pageAssemblies)
    {
        foreach (StudioPageAssembly pageAssembly in pageAssemblies)
        {
            if (componentType.Assembly == pageAssembly.Assembly)
            {
                return pageAssembly;
            }
        }

        return null;
    }

    /// <summary>Whether <paramref name="rawText" /> is <paramref name="prefix" /> or a route below it.</summary>
    private static bool IsUnder(string rawText, string prefix) =>
        rawText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
        && (rawText.Length == prefix.Length || rawText[prefix.Length] == '/');

    private static bool IsStudioPage(EndpointBuilder endpointBuilder, IReadOnlyList<StudioPageAssembly> pageAssemblies) =>
        GetComponentType(endpointBuilder) is { } componentType && RootOf(componentType, pageAssemblies) is not null;

    private static Type? GetComponentType(EndpointBuilder endpointBuilder)
    {
        foreach (object metadata in endpointBuilder.Metadata)
        {
            if (metadata is ComponentTypeMetadata componentTypeMetadata)
            {
                return componentTypeMetadata.Type;
            }
        }

        return null;
    }

    private static RouteHandlerBuilder MapStudioStaticAssets(IEndpointRouteBuilder builder, string pathPrefix)
    {
        string pattern = pathPrefix.Length == 0
            ? AssetRoot + "/{**path}"
            : pathPrefix + "/" + AssetRoot + "/{**path}";

        return builder.MapMethods(pattern, GetAndHeadMethods, static async (HttpContext context, string path) =>
        {
            IWebHostEnvironment env = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
            string assetPath = AssetRoot + "/" + path;
            IFileInfo fileInfo = env.WebRootFileProvider.GetFileInfo(assetPath);
            if (!fileInfo.Exists)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            if (!ContentTypeProvider.TryGetContentType(path, out string? contentType))
            {
                contentType = "application/octet-stream";
            }

            // Key the ETag cache by the resolved physical path (canonical, not the request path); a
            // non-physical provider yields null, which disables caching rather than caching under
            // attacker-controlled input.
            await WriteFileAsync(context, fileInfo, contentType, etagCacheKey: fileInfo.PhysicalPath).ConfigureAwait(false);
        }).ExcludeFromDescription();
    }

    /// <summary>
    /// Serves <c>blazor.web.js</c> at <c>{Path}/_framework/blazor.web.js</c>, which is where the shell's
    /// studio-rooted <c>&lt;base href&gt;</c> makes the browser ask for it.
    /// </summary>
    /// <remarks>
    /// Mapped for every mount, not only a custom path: the studio always serves its own script so that a
    /// host which never configured Blazor web assets still gets an interactive studio. Three tiers, in
    /// the order that keeps the host in charge — the host's own web root, then whatever endpoint the host
    /// serves the script from (<c>MapStaticAssets()</c>), and only then the copy this package ships. The
    /// host's copy is the one that matches the host's runtime, so it always wins where there is one; see
    /// the long comment in DataStudio.Marten.csproj for why a copy is shipped at all.
    /// </remarks>
    private static IEndpointConventionBuilder MapStudioFrameworkScript(IEndpointRouteBuilder builder, string studioPath)
    {
        return builder.MapMethods(studioPath + FrameworkScriptPath, GetAndHeadMethods, static async (HttpContext context) =>
        {
            IWebHostEnvironment env = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
            IFileInfo fileInfo = env.WebRootFileProvider.GetFileInfo(HostFrameworkScriptAssetPath);
            if (fileInfo.Exists)
            {
                await WriteFrameworkScriptAsync(context, fileInfo, HostFrameworkScriptAssetPath).ConfigureAwait(false);
                return;
            }

            // The host may serve it through its own static-asset endpoint rather than from the web root.
            if (await TryForwardToRootEndpointAsync(context, FrameworkScriptPath).ConfigureAwait(false))
            {
                return;
            }

            IFileInfo packaged = env.WebRootFileProvider.GetFileInfo(PackagedFrameworkScriptAssetPath);
            if (packaged.Exists)
            {
                await WriteFrameworkScriptAsync(context, packaged, PackagedFrameworkScriptAssetPath).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status404NotFound;
        }).ExcludeFromDescription();
    }

    /// <summary>
    /// The host's own files of one folder under the mount path - every file of its Blazor framework tree
    /// (<see cref="FrameworkFolder" />) or of the static web assets of every package but this one (<see cref="ContentFolder" />) -
    /// forwarded to what the host serves at <c>/{folder}/{file}</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The studio-rooted <c>&lt;base href&gt;</c> sends every relative request under the mount path, not only those that have
    /// endpoints of their own (<c>blazor.web.js</c>, <c>opaque-redirect</c> and this package's <c>_content/DataStudio/{**path}</c>,
    /// which keep them by route precedence: a literal segment beats a catch-all). Blazor lists the JS initializers of the host's
    /// build on every Blazor page in the process, the studio's included, and a failed import stops <c>Blazor.start</c>, so the
    /// circuit never starts. A host built in Debug with the .NET 11 SDK lists a hot-reload initializer,
    /// <c>_framework/Microsoft.NET.Sdk.BlazorWeb.DotNetWatch.&lt;hash&gt;.lib.module.js</c>, which imports its siblings
    /// relative to itself; a host that references a Razor class library with a <c>*.lib.module.js</c> in its <c>wwwroot</c>
    /// lists <c>_content/{Package}/{Package}.&lt;hash&gt;.lib.module.js</c> (#164). Forwarding whatever the host serves covers
    /// those and any later file without naming them.
    /// </para>
    /// <para>
    /// The packages still ship no initializer (D24); this serves the host's own files and nothing else: what the endpoint the
    /// host's routing would choose for <c>/{folder}/{file}</c> answers - a literal route per file, as <c>MapStaticAssets</c> maps
    /// them, or a package's own route, as Quartz.Dashboard's <c>_content/Quartz.Dashboard/{**path}</c> - and, where no endpoint
    /// matches, a file in the web root under <c>{folder}</c>. The endpoint is found as routing finds it
    /// (<see cref="BestRootEndpoints" />). A path that could climb out of that folder is a 404, and so is a file the host does
    /// not have.
    /// </para>
    /// <para>
    /// <b>These are the host's files, so the studio never serves a visitor what the host itself would refuse.</b> The
    /// endpoint is not one of the anonymous asset endpoints: it carries the studio's policy when one is configured, and
    /// otherwise it belongs to the builder <c>MapDataStudio()</c> returns, so the caller's <c>RequireAuthorization()</c> or
    /// <c>AllowAnonymous()</c> and the host's <c>FallbackPolicy</c> govern it as they govern the page that imports the
    /// files. On top of that, as defence in depth, the forward asks for no more than the root would give: it skips a root
    /// endpoint that does not answer the request's method (a host's <c>MapPost("/_framework/x")</c> is never run by a GET),
    /// and evaluates the chosen endpoint's own authorization (its <see cref="IAuthorizeData" />, or the
    /// <c>FallbackPolicy</c> when it states nothing and does not allow anonymous) for this request, answering 404 on a
    /// refusal; so a package's route that gates its files is never stepped around through the web root, where a host's
    /// <c>UseStaticFiles</c> would have stepped aside for it. A file served from the web root is held to the <c>FallbackPolicy</c> the same way: a host whose
    /// <c>UseStaticFiles</c> runs before <c>UseAuthorization</c> serves those files publicly at its own root, but the studio
    /// cannot know the pipeline's order, so it takes the stricter answer. A visitor the studio admitted normally passes
    /// the fallback too, so the cost is a 404 only where the host's policies disagree with each other. A package that puts
    /// its own static assets behind a policy of its own, as Quartz.Dashboard does, stays behind it under the mount.
    /// </para>
    /// </remarks>
    /// <param name="builder">The host's endpoint route builder.</param>
    /// <param name="studioPath">The mount path, never empty: at a root mount nothing is forwarded.</param>
    /// <param name="folder">The folder of the host's root the forward serves, <see cref="FrameworkFolder" /> or <see cref="ContentFolder" />.</param>
    private static RouteHandlerBuilder MapHostFiles(IEndpointRouteBuilder builder, string studioPath, string folder)
    {
        string webRootFolder = folder + "/";
        string rootFolder = "/" + webRootFolder;

        RouteHandlerBuilder forward = builder.MapMethods(studioPath + rootFolder + "{**file}", GetAndHeadMethods, async (HttpContext context, string file) =>
        {
            if (file.Length == 0
                || file.Contains("..", StringComparison.Ordinal)
                || file.Contains(BackslashChar, StringComparison.Ordinal)
                || file.Contains(NulChar, StringComparison.Ordinal)
                || file[0] == '/')
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            string rootPath = rootFolder + file;
            if (await TryForwardAsTheRootRoutesAsync(context, rootPath).ConfigureAwait(false))
            {
                return;
            }

            // A host that serves static web assets with UseStaticFiles rather than MapStaticAssets has no endpoint for
            // them, and its web root has the file - for a visitor the FallbackPolicy admits.
            IWebHostEnvironment env = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
            IFileInfo fileInfo = env.WebRootFileProvider.GetFileInfo(webRootFolder + file);
            if (!fileInfo.Exists
                || fileInfo.IsDirectory
                || !await IsAdmittedAsync(context, rootPath, rootEndpoint: null).ConfigureAwait(false))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            if (!ContentTypeProvider.TryGetContentType(file, out string? contentType))
            {
                contentType = "application/octet-stream";
            }

            await WriteFileAsync(context, fileInfo, contentType, etagCacheKey: fileInfo.PhysicalPath).ConfigureAwait(false);
        }).ExcludeFromDescription();

        // So that no forward ever takes itself, or the other, for the host's root endpoint.
        forward.WithMetadata(HostFilesForward.Instance);
        return forward;
    }

    /// <summary>Marks the endpoints <see cref="MapHostFiles" /> maps, which are never a candidate for the host's root endpoint.</summary>
    private sealed class HostFilesForward
    {
        public static readonly HostFilesForward Instance = new();
    }

    private static Task WriteFrameworkScriptAsync(HttpContext context, IFileInfo fileInfo, string logicalPath)
    {
        // Parity with the framework-owned script endpoint: revalidate rather than cache, so a runtime
        // upgrade is picked up without a hard refresh.
        context.Response.Headers.CacheControl = "no-cache";
        return WriteFileAsync(context, fileInfo, "text/javascript", etagCacheKey: fileInfo.PhysicalPath ?? logicalPath);
    }

    /// <summary>
    /// Runs the host's own endpoint whose route is exactly <paramref name="rootPath" /> in place of the mirrored request, and
    /// says whether there was one. Only the framework script asks: it is public content the studio has always mirrored for
    /// any visitor, the host's literal copy is the one thing the D22 order prefers, and no other route of the host's is that
    /// copy, so no authorization is evaluated and no route but the literal one is looked at.
    /// </summary>
    /// <remarks>
    /// Only an endpoint routing could choose for this request runs: one that answers its method and its host
    /// (<see cref="AnswersHost" />), and never a content-encoded copy of the file, which <c>MapStaticAssets</c> maps on the file's
    /// own route ahead of the file: routing chooses that copy only for a request that accepts its encoding, and the plain file is
    /// right for any request.
    /// </remarks>
    /// <param name="context">The mirrored request.</param>
    /// <param name="rootPath">The absolute path the host serves the file at.</param>
    private static async Task<bool> TryForwardToRootEndpointAsync(HttpContext context, string rootPath)
    {
        EndpointDataSource dataSource = context.RequestServices.GetRequiredService<EndpointDataSource>();
        RouteEndpoint? rootEndpoint = null;
        foreach (Endpoint endpoint in dataSource.Endpoints)
        {
            if (endpoint is RouteEndpoint { RequestDelegate: not null } routeEndpoint)
            {
                string? rawText = routeEndpoint.RoutePattern.RawText;
                if (rawText is not null
                    && (rootPath.Equals(rawText, StringComparison.OrdinalIgnoreCase)
                        || (rawText.Length == rootPath.Length - 1 && rootPath.EndsWith(rawText, StringComparison.OrdinalIgnoreCase)))
                    && routeEndpoint.Metadata.GetMetadata<ContentEncodingMetadata>() is null
                    && AnswersMethod(routeEndpoint, context.Request.Method)
                    && AnswersHost(routeEndpoint, context.Request))
                {
                    rootEndpoint = routeEndpoint;
                    break;
                }
            }
        }

        if (rootEndpoint is null)
        {
            return false;
        }

        await RunAsTheRootAsync(context, rootPath, rootEndpoint, new RouteValueDictionary()).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Answers the mirrored request as the host answers <paramref name="rootPath" /> through its endpoints: the endpoint its
    /// routing would choose runs in place of the mirrored request when the host's authorization admits the visitor to it, and
    /// the request is a 404 otherwise. Says whether an endpoint of the host's matched; when none does, the caller looks in the
    /// web root.
    /// </summary>
    /// <remarks>
    /// The content-encoding variants of one file, which routing negotiates between by <c>Accept-Encoding</c>, are no candidates
    /// (<see cref="BestRootEndpoints" />), so two endpoints left in the best rank are what routing refuses as ambiguous (a 500 at
    /// the root): the root serves no file, and neither does the mirror.
    /// </remarks>
    /// <param name="context">The mirrored request.</param>
    /// <param name="rootPath">The absolute path the host serves the file at.</param>
    private static async Task<bool> TryForwardAsTheRootRoutesAsync(HttpContext context, string rootPath)
    {
        List<(RouteEndpoint Endpoint, RouteValueDictionary Values)> best = BestRootEndpoints(context, rootPath);
        if (best.Count == 0)
        {
            return false;
        }

        if (best.Count > 1 || !await IsAdmittedAsync(context, rootPath, best[0].Endpoint, best[0].Values).ConfigureAwait(false))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return true;
        }

        await RunAsTheRootAsync(context, rootPath, best[0].Endpoint, best[0].Values).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// The host's endpoints its routing would choose between for a request to <paramref name="rootPath" />, best first and with
    /// the route values each would see: those whose route template matches it, with its constraints and required values, and
    /// that answer the request's method and host, ranked as routing ranks them (order, then route precedence, then an endpoint
    /// that names its methods before one that does not, then one restricted to hosts, the request's among them, before one
    /// open to any). Only the best rank is returned.
    /// </summary>
    /// <remarks>
    /// No endpoint routing never matches is a candidate: one that suppresses matching (a conventional route's link-generation
    /// endpoint), a dynamic one (its transformer decides at the root, and its delegate is never run), and this mapper's own
    /// forwards. Nor is a content-encoding variant (<c>MapStaticAssets</c> maps a file's gzip and Brotli copies on the file's own
    /// route): routing picks between those by <c>Accept-Encoding</c>, and the file's plain endpoint beside them is always right.
    /// One step of routing's host policy is not taken here: before order and precedence count, routing keeps only the endpoints of the
    /// most specific host entry that admits the request (a named host before a wildcard, one with a port before one without) and those
    /// open to any host. Here, endpoints restricted to different entries that both admit the request are told apart by order, precedence
    /// and methods alone, so where the root runs the more specific one's, the mirror may answer 404 or run the other. Either is an
    /// endpoint of the host's that admits the request's host, and its own authorization is evaluated.
    /// </remarks>
    /// <param name="context">The mirrored request.</param>
    /// <param name="rootPath">The absolute path the host serves the file at.</param>
    private static List<(RouteEndpoint Endpoint, RouteValueDictionary Values)> BestRootEndpoints(HttpContext context, string rootPath)
    {
        EndpointDataSource dataSource = context.RequestServices.GetRequiredService<EndpointDataSource>();
        ParameterPolicyFactory? policyFactory = context.RequestServices.GetService<ParameterPolicyFactory>();
        int slash = rootPath.IndexOf('/', 1);
        string firstSegment = slash < 0 ? rootPath[1..] : rootPath[1..slash];

        List<(RouteEndpoint Endpoint, RouteValueDictionary Values)> best = [];
        (int Order, decimal Precedence, int Methods, int Hosts) bestRank = default;
        foreach (Endpoint endpoint in dataSource.Endpoints)
        {
            if (endpoint is not RouteEndpoint { RequestDelegate: not null } candidate
                || candidate.Metadata.GetMetadata<HostFilesForward>() is not null
                || candidate.Metadata.GetMetadata<ISuppressMatchingMetadata>() is { SuppressMatching: true }
                || candidate.Metadata.GetMetadata<IDynamicEndpointMetadata>() is { IsDynamic: true }
                || candidate.Metadata.GetMetadata<ContentEncodingMetadata>() is not null
                || !AnswersMethod(candidate, context.Request.Method)
                || !AnswersHost(candidate, context.Request)
                || !MayMatchBelow(candidate.RoutePattern, firstSegment))
            {
                continue;
            }

            RouteValueDictionary values = new();
            TemplateMatcher matcher = RootMatchers.GetValue(
                candidate,
                static x => new TemplateMatcher(new RouteTemplate(x.RoutePattern), new RouteValueDictionary(x.RoutePattern.Defaults)));
            if (!matcher.TryMatch(rootPath, values)
                || !HasRequiredValues(candidate.RoutePattern, values)
                || !MeetsConstraints(context, policyFactory, candidate.RoutePattern, values))
            {
                continue;
            }

            (int Order, decimal Precedence, int Methods, int Hosts) rank = (
                candidate.Order,
                candidate.RoutePattern.InboundPrecedence,
                candidate.Metadata.GetMetadata<IHttpMethodMetadata>() is null ? 1 : 0,
                candidate.Metadata.GetMetadata<IHostMetadata>()?.Hosts is { Count: > 0 } ? 0 : 1);
            int comparison = best.Count == 0 ? -1 : rank.CompareTo(bestRank);
            if (comparison < 0)
            {
                best.Clear();
                bestRank = rank;
            }

            if (comparison <= 0)
            {
                best.Add((candidate, values));
            }
        }

        return best;
    }

    /// <summary>
    /// Whether <paramref name="pattern" /> could match a path whose first segment is <paramref name="firstSegment" />: a cheap
    /// filter before the template is matched, which drops every route that starts with another literal.
    /// </summary>
    private static bool MayMatchBelow(RoutePattern pattern, string firstSegment)
    {
        if (pattern.PathSegments.Count == 0)
        {
            return false;
        }

        RoutePatternPathSegment first = pattern.PathSegments[0];
        return !first.IsSimple
            || first.Parts[0] is not RoutePatternLiteralPart literal
            || string.Equals(literal.Content, firstSegment, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether the matched <paramref name="values" /> hold every value <paramref name="pattern" /> requires, as routing holds a
    /// conventional route's endpoint to its controller and action.
    /// </summary>
    private static bool HasRequiredValues(RoutePattern pattern, RouteValueDictionary values)
    {
        foreach (KeyValuePair<string, object?> required in pattern.RequiredValues)
        {
            if (required.Value is null || ReferenceEquals(required.Value, RoutePattern.RequiredValueAny))
            {
                continue;
            }

            if (!values.TryGetValue(required.Key, out object? actual)
                || !string.Equals(
                    Convert.ToString(required.Value, CultureInfo.InvariantCulture),
                    Convert.ToString(actual, CultureInfo.InvariantCulture),
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether the matched <paramref name="values" /> meet the route constraints of <paramref name="pattern" />, inline or given
    /// to the pattern, built by the host's own <see cref="ParameterPolicyFactory" /> as routing builds them; an optional
    /// parameter with no value is not asked, as routing does not ask it.
    /// </summary>
    private static bool MeetsConstraints(HttpContext context, ParameterPolicyFactory? policyFactory, RoutePattern pattern, RouteValueDictionary values)
    {
        if (policyFactory is null)
        {
            return true;
        }

        foreach (KeyValuePair<string, IReadOnlyList<RoutePatternParameterPolicyReference>> policies in pattern.ParameterPolicies)
        {
            RoutePatternParameterPart? parameter = pattern.GetParameter(policies.Key);
            if (parameter is { IsOptional: true } && (!values.TryGetValue(policies.Key, out object? value) || value is null))
            {
                continue;
            }

            foreach (RoutePatternParameterPolicyReference reference in policies.Value)
            {
                if (policyFactory.Create(parameter, reference) is IRouteConstraint constraint
                    && !constraint.Match(context, route: null, policies.Key, values, RouteDirection.IncomingRequest))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Runs <paramref name="rootEndpoint" />'s delegate for the mirrored request. Handlers resolve content from the request path,
    /// the endpoint's metadata and the route values, so all three describe the root request while it runs, and are restored
    /// whatever happens.
    /// </summary>
    /// <remarks>
    /// Only the delegate runs, not the middleware around it at the root. Its authorization has been evaluated
    /// (<see cref="IsAdmittedAsync" />), and antiforgery validates nothing on a GET or HEAD; the endpoint's CORS policy, rate limiting,
    /// request timeout and output caching are not applied, which for a GET or HEAD of a file leaves the same file or a stricter
    /// answer.
    /// </remarks>
    private static async Task RunAsTheRootAsync(HttpContext context, string rootPath, RouteEndpoint rootEndpoint, RouteValueDictionary rootValues)
    {
        PathString originalPath = context.Request.Path;
        Endpoint? originalEndpoint = context.GetEndpoint();
        RouteValueDictionary originalValues = context.Request.RouteValues;
        context.Request.Path = rootPath;
        context.SetEndpoint(rootEndpoint);
        context.Request.RouteValues = rootValues;
        try
        {
            await rootEndpoint.RequestDelegate!(context).ConfigureAwait(false);
        }
        finally
        {
            context.Request.Path = originalPath;
            context.SetEndpoint(originalEndpoint);
            context.Request.RouteValues = originalValues;
        }
    }

    /// <summary>
    /// Whether <paramref name="endpoint" /> would be matched for the request's host, as routing's host policy matches it: no host
    /// metadata means any; a host is <c>*</c>, <c>*.suffix</c> or exact, and a port <c>*</c>, the request's own (its scheme's default
    /// when it names none) or absent.
    /// </summary>
    private static bool AnswersHost(Endpoint endpoint, HttpRequest request)
    {
        if (endpoint.Metadata.GetMetadata<IHostMetadata>()?.Hosts is not { Count: > 0 } hosts)
        {
            return true;
        }

        string requestHost = request.Host.Host;
        int? requestPort = request.Host.Port;
        if (requestPort is null && string.Equals(request.Scheme, "https", StringComparison.OrdinalIgnoreCase))
        {
            requestPort = 443;
        }
        else if (requestPort is null && string.Equals(request.Scheme, "http", StringComparison.OrdinalIgnoreCase))
        {
            requestPort = 80;
        }

        foreach (string allowed in hosts)
        {
            int pivot = allowed.IndexOf(':', StringComparison.Ordinal);
            string host = pivot < 0 ? allowed : allowed[..pivot];
            string port = pivot < 0 ? string.Empty : allowed[(pivot + 1)..];

            bool hostMatches = host.Length == 0
                || host == "*"
                || (host.StartsWith("*.", StringComparison.Ordinal) && requestHost.EndsWith(host[1..], StringComparison.OrdinalIgnoreCase))
                || string.Equals(requestHost, host, StringComparison.OrdinalIgnoreCase);
            bool portMatches = port.Length == 0
                || port == "*"
                || (int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) && parsed == requestPort);

            if (hostMatches && portMatches)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether <paramref name="endpoint" /> would be matched for <paramref name="method" />: no method metadata means any.</summary>
    private static bool AnswersMethod(Endpoint endpoint, string method) =>
        endpoint.Metadata.GetMetadata<IHttpMethodMetadata>() is not { } methods
        || methods.HttpMethods.Contains(method, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the host's authorization would admit this request to <paramref name="rootEndpoint" />, as
    /// <c>UseAuthorization</c> decides it for a request to <paramref name="rootPath" />: the endpoint's
    /// <see cref="IAuthorizeData" />, policies and <see cref="IAuthorizationRequirementData" /> requirements combined, else
    /// the <c>FallbackPolicy</c> when the endpoint states nothing and does not allow anonymous. With no endpoint
    /// (<see langword="null" />, a file of the web root) it is the <c>FallbackPolicy</c> alone. Evaluated here, never
    /// challenged: a refusal is the caller's 404.
    /// </summary>
    /// <remarks>
    /// The middleware passes the <see cref="HttpContext" /> as the resource and runs while the request path, the matched
    /// endpoint and its route values are the root's own, and a host's handler may read them. So this does the same: they
    /// describe the root request for the length of the evaluation, as they do around the root endpoint's delegate, and are
    /// restored whatever happens.
    /// </remarks>
    private static async Task<bool> IsAdmittedAsync(HttpContext context, string rootPath, Endpoint? rootEndpoint, RouteValueDictionary? rootValues = null)
    {
        if (rootEndpoint?.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return true;
        }

        IReadOnlyList<IAuthorizeData> authorizeData = rootEndpoint?.Metadata.GetOrderedMetadata<IAuthorizeData>() ?? [];
        IReadOnlyList<AuthorizationPolicy> policies = rootEndpoint?.Metadata.GetOrderedMetadata<AuthorizationPolicy>() ?? [];
        IReadOnlyList<IAuthorizationRequirementData> requirementData = rootEndpoint?.Metadata.GetOrderedMetadata<IAuthorizationRequirementData>() ?? [];
        bool statesSomething = authorizeData.Count > 0 || policies.Count > 0 || requirementData.Count > 0;

        IAuthorizationPolicyProvider? provider = context.RequestServices.GetService<IAuthorizationPolicyProvider>();
        IPolicyEvaluator? evaluator = context.RequestServices.GetService<IPolicyEvaluator>();
        if (provider is null || evaluator is null)
        {
            // No authorization services, so nothing could have enforced a fallback; an endpoint that asks for authorization
            // cannot be judged here and is not served.
            return !statesSomething;
        }

        PathString originalPath = context.Request.Path;
        Endpoint? originalEndpoint = context.GetEndpoint();
        RouteValueDictionary originalValues = context.Request.RouteValues;
        context.Request.Path = rootPath;
        context.SetEndpoint(rootEndpoint);
        context.Request.RouteValues = rootValues ?? new RouteValueDictionary();
        try
        {
            AuthorizationPolicy? policy = null;
            if (statesSomething)
            {
                policy = await AuthorizationPolicy.CombineAsync(provider, authorizeData, policies).ConfigureAwait(false);

                // As the .NET 8+ middleware does: the requirements an attribute states about itself join the policy.
                if (requirementData.Count > 0)
                {
                    AuthorizationPolicyBuilder requirements = new();
                    foreach (IAuthorizationRequirementData data in requirementData)
                    {
                        foreach (IAuthorizationRequirement requirement in data.GetRequirements())
                        {
                            requirements.AddRequirements(requirement);
                        }
                    }

                    policy = policy is null ? requirements.Build() : AuthorizationPolicy.Combine(policy, requirements.Build());
                }
            }
            else
            {
                policy = await provider.GetFallbackPolicyAsync().ConfigureAwait(false);
            }

            if (policy is null)
            {
                return true;
            }

            AuthenticateResult authentication = await evaluator.AuthenticateAsync(policy, context).ConfigureAwait(false);
            PolicyAuthorizationResult authorization = await evaluator.AuthorizeAsync(policy, authentication, context, resource: context).ConfigureAwait(false);
            return authorization.Succeeded;
        }
        finally
        {
            context.Request.Path = originalPath;
            context.SetEndpoint(originalEndpoint);
            context.Request.RouteValues = originalValues;
        }
    }

    private static async Task WriteFileAsync(HttpContext context, IFileInfo fileInfo, string contentType, string? etagCacheKey)
    {
        // Stable validator so browsers can revalidate with If-None-Match and get a 304 instead of
        // re-downloading the body on every full page load.
        EntityTagHeaderValue etag = await GetETagAsync(fileInfo, etagCacheKey, context.RequestAborted).ConfigureAwait(false);
        context.Response.Headers.ETag = etag.ToString();

        foreach (EntityTagHeaderValue requestTag in context.Request.GetTypedHeaders().IfNoneMatch)
        {
            // RFC 9110: "*" matches any current representation
            if (EntityTagHeaderValue.Any.Equals(requestTag) || requestTag.Compare(etag, useStrongComparison: false))
            {
                context.Response.StatusCode = StatusCodes.Status304NotModified;
                return;
            }
        }

        context.Response.ContentType = contentType;
        context.Response.ContentLength = fileInfo.Length;

        if (HttpMethods.IsHead(context.Request.Method))
        {
            return;
        }

        await context.Response.SendFileAsync(fileInfo, context.RequestAborted).ConfigureAwait(false);
    }

    private static async ValueTask<EntityTagHeaderValue> GetETagAsync(IFileInfo fileInfo, string? cacheKey, CancellationToken cancellationToken)
    {
        // The cache is keyed by a canonical identity supplied by the caller (the file's physical path, or
        // a fixed logical key) - never the request path, so an unauthenticated client cannot grow it
        // without bound by requesting the same file under many non-canonical path variants (casing,
        // duplicate slashes) that all resolve to one file. The ETag itself is content-derived so identical
        // files validate identically across machines and restarts; Length + LastModified only guard the
        // per-process cache entry.
        if (cacheKey is not null
            && ETagCache.TryGetValue(cacheKey, out (long Length, DateTimeOffset LastModified, EntityTagHeaderValue ETag) cached)
            && cached.Length == fileInfo.Length
            && cached.LastModified == fileInfo.LastModified)
        {
            return cached.ETag;
        }

        byte[] hash;
        Stream stream = fileInfo.CreateReadStream();
        await using (stream.ConfigureAwait(false))
        {
            hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        }

        EntityTagHeaderValue etag = new($"\"{Convert.ToHexString(hash)}\"");
        if (cacheKey is not null)
        {
            ETagCache[cacheKey] = (fileInfo.Length, fileInfo.LastModified, etag);
        }

        return etag;
    }
}
