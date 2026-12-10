using System.Net;
using System.Security.Claims;

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;

using Fisher;

using JasperFx.Events.Daemon;

using DataStudio;
using DataStudio.Fisher;
using DataStudio.Sample.Fisher;
using DataStudio.Sample.Fisher.Auth;
using DataStudio.Sample.Fisher.Domain;

// Declared outside the try so that every way out of it - the host stopping, a port in use, a failure while it is built or mapped - removes the folder: ProcessExit does not run for
// a crash, and a finally block does not run for an exception nobody catches, which is why the catch rethrows.
SampleFolder? folder = null;

try
{
    WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

    // No silent fallback to somebody's files: either something configured a folder, or the sample writes its own stores into a throwaway folder (D18's spirit).
    string? configured = builder.Configuration["FisherSample:Folder"];
    string? snapshot = builder.Configuration[SampleStore.SnapshotKey];
    string folderPath;

    if (!string.IsNullOrWhiteSpace(snapshot) && !string.IsNullOrWhiteSpace(configured))
    {
        throw new InvalidOperationException("Set " + SampleStore.SnapshotKey + " or FisherSample:Folder, not both: the first opens one copy of a Fisher file, the second the sample's own two stores.");
    }

    if (!string.IsNullOrWhiteSpace(snapshot))
    {
        // A snapshot is one Fisher file that something else wrote (docs/device-databases.md): it is opened, never created, so a path that is not a file stops the host rather than making one.
        folderPath = Path.GetFullPath(snapshot);

        if (!File.Exists(folderPath))
        {
            throw new FileNotFoundException(SampleStore.SnapshotKey + " names a file that does not exist, and the sample never creates one.", folderPath);
        }

        Console.WriteLine("Data Studio Fisher sample: reading the Fisher file " + SampleStore.SnapshotKey + " names (" + folderPath + "), as it is. No seeding, no schema, no daemon; the studio is read-only.");
    }
    else if (string.IsNullOrWhiteSpace(configured))
    {
        folder = SampleFolder.Create();

        // Only the sample's own folder is ever removed, and only when the process ends - whether the host stopped or never started.
        SampleFolder created = folder;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => created.Remove();
        folderPath = folder.Path;

        Console.WriteLine(folder.Banner());
    }
    else
    {
        // Stores somebody configured are opened as they are: the sample writes nothing to them - no seeding, no schema, no daemon, and the studio is read-only over them.
        folderPath = Path.GetFullPath(configured);
        Console.WriteLine("Data Studio Fisher sample: reading the stores in FisherSample:Folder (" + folderPath + "), as they are. The sample writes nothing there.");
    }

    bool ownFolder = folder is not null;
    bool snapshotMode = !string.IsNullOrWhiteSpace(snapshot);

    builder.Services
        .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie(options =>
        {
            options.LoginPath = "/login";
            options.AccessDeniedPath = "/login";
            options.Cookie.Name = "fisher-studio-sample";
        });

    builder.Services.AddSamplePolicies();

    #region readme_register
    // The application's own stores: what a host registers anyway. Data Studio finds them by itself and renders what they are configured with.
    // In snapshot mode the store configuration is the demo's, untouched - that is the point: in an application it comes from code the app and this host share - and only the file differs.
    FisherConfigurationExpression primary = builder.Services.AddFisher(options =>
    {
        if (snapshotMode)
        {
            SampleStore.ConfigureSnapshot(options, folderPath);
        }
        else
        {
            SampleStore.Configure(options, folderPath, createSchema: ownFolder);
        }
    });

    // The async daemon of the primary store alone, so the secondary one shows that no daemon is registered for it. A folder somebody configured gets no daemon: it would write.
    if (ownFolder)
    {
        primary.AddAsyncDaemon(DaemonMode.Solo);
    }

    // A snapshot is one file, so the secondary store, a folder of files, is not registered over it.
    if (!snapshotMode)
    {
        builder.Services.AddFisherStore<IAuditStore>(options => SampleStore.ConfigureAudit(options, folderPath, createSchema: ownFolder));
    }

    builder.Services
        .AddDataStudio(studio =>
        {
            // Who gets in: the shell evaluates it against the host's own authorization, and never authenticates anybody itself.
            studio.AuthorizationPolicy = SamplePolicies.Studio;
        })
        .AddFisher(options =>
        {
            // Who may use each capability: the module evaluates it against the host's own authorization. The write policy is asked about each capability by name.
            options.WriteAuthorizationPolicy = SamplePolicies.StudioCapability;

            // Every capability is off until the host says otherwise; `All()` is the one-line, greppable opt-in. Over a folder somebody configured the studio is read-only whatever the
            // capabilities say.
            options.Capabilities = FisherCapabilities.All();
            options.ReadOnly = !ownFolder;
        });
    #endregion

    // Outside the README's snippet on purpose: the header's "Back to application" link, to the sample's own landing page.
    builder.Services.Configure<DataStudioOptions>(static options => options.ApplicationPath = "/");

    WebApplication app = builder.Build();

    // A switch for the test that proves the throwaway folder goes when the host fails before it runs, which nothing the demo does can be made to do on demand.
    if (builder.Configuration.GetValue<bool>("FisherSample:FailStartup"))
    {
        throw new InvalidOperationException("FisherSample:FailStartup is set: the sample stops before it runs, as a failure while it is built or mapped would.");
    }

    if (ownFolder)
    {
        // Through Fisher, before the host starts: the daemon finds the events when it does.
        await DemoSeed.WriteAsync(app.Services.GetRequiredService<IDocumentStore>(), app.Services.GetRequiredService<IAuditStore>());
    }

    app.UseAuthentication();
    app.UseAuthorization();
    app.UseAntiforgery();
    app.MapStaticAssets();

    #region readme_map
    app.MapDataStudio().RequireAuthorization(SamplePolicies.Studio);
    #endregion

    app.MapLogin();

    app.MapGet("/", (HttpContext context, IAntiforgery antiforgery) =>
    {
        ClaimsPrincipal user = context.User;
        string who = user.Identity?.IsAuthenticated == true
            ? $"Signed in as <strong>{WebUtility.HtmlEncode(user.Identity.Name)}</strong> with {WebUtility.HtmlEncode(string.Join(", ", user.FindAll(SamplePolicies.ScopeClaim).Select(claim => claim.Value)))}."
            : "Not signed in.";

        AntiforgeryTokenSet tokens = antiforgery.GetAndStoreTokens(context);
        string stores = snapshotMode
            ? "the Fisher file <code>" + SampleStore.SnapshotKey + "</code> names, as it is: the sample writes nothing to it"
            : ownFolder
            ? "the primary store (<code>orders.db</code>: conjoined tenants <code>acme</code> and <code>globex</code>) and the <code>Audit</code> store, a file for each of the tenants <code>north</code> and <code>south</code> and none for <code>west</code>"
            : "the stores under <code>FisherSample:Folder</code>, as they are: the sample writes nothing there";

        context.Response.ContentType = "text/html; charset=utf-8";
        return context.Response.WriteAsync($$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1" />
              <title>Data Studio Fisher sample</title>
              <link rel="icon" href="data:," />
              <style>
                body { font-family: system-ui, sans-serif; margin: 3rem auto; max-width: 48rem; line-height: 1.5; padding: 0 1rem; }
                code { background: #f1f5f9; padding: .1rem .3rem; border-radius: 3px; }
              </style>
            </head>
            <body>
              <h1>Data Studio Fisher sample</h1>
              <p>{{who}}</p>
              <ul>
                <li><a href="/studio">Open Data Studio</a> &mdash; mounted at <code>/studio</code>, over {{stores}}</li>
                <li><a href="/login">Sign in</a> as <code>admin</code>, <code>ops</code> or <code>viewer</code> (the password is the user name)</li>
              </ul>
              <form method="post" action="/logout">
                <input type="hidden" name="{{LoginEndpoints.AntiforgeryFieldName}}" value="{{WebUtility.HtmlEncode(tokens.RequestToken)}}" />
                <button type="submit">Sign out</button>
              </form>
            </body>
            </html>
            """);
    }).AllowAnonymous();

    await app.RunAsync();
}
catch
{
    folder?.Remove();
    throw;
}
finally
{
    // The host has stopped, or never started: either way the sample's own folder goes, and nothing else.
    folder?.Remove();
}
