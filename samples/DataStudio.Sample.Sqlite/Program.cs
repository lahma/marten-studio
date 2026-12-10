using System.Data.Common;
using System.Net;
using System.Security.Claims;

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;

using DataStudio;
using DataStudio.Sample.Sqlite;
using DataStudio.Sample.Sqlite.Auth;
using DataStudio.Sqlite;

// The module references Microsoft.Data.Sqlite.Core and no native SQLite (a host brings its own): this host's is the bundle, and it is initialized once, before anything opens a connection.
SQLitePCL.Batteries_V2.Init();

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// No silent fallback to a database of somebody's: either something configured one, or the sample writes its own demo files into a throwaway folder (D18's spirit).
string? configured = builder.Configuration.GetConnectionString("Sqlite");
SampleFolder? folder = null;
string connectionString;

if (string.IsNullOrWhiteSpace(configured))
{
    folder = SampleFolder.Create();

    // Only the sample's own folder is ever removed, and only when the process ends - whether the host stopped or never started.
    SampleFolder created = folder;
    AppDomain.CurrentDomain.ProcessExit += (_, _) => created.Remove();
    DemoDatabase.WriteDemo(DemoDatabase.DemoPath(folder.Path));
    DemoDatabase.WriteTenants(folder.Path);
    connectionString = DemoDatabase.ConnectionString(DemoDatabase.DemoPath(folder.Path));

    Console.WriteLine(folder.Banner());
}
else
{
    // A database somebody configured is read as it is: the sample writes nothing to it - no seeding, no schema, no pragma that writes.
    connectionString = configured;
    Console.WriteLine("Data Studio SQLite sample: reading the database ConnectionStrings:Sqlite names, as it is. The sample writes nothing to it.");
}

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.AccessDeniedPath = "/login";
        options.Cookie.Name = "sqlite-studio-sample";
    });

builder.Services.AddSamplePolicies();

#region readme_register
// The application's own data source: what a host registers to open its database from. Data Studio finds the unkeyed one by itself and lists it as the source "default". It reads the
// connection string for a connection of its own - read-only, never pooled, never one of this data source's - and shows it only as settings, never as the string.
builder.Services.AddSingleton<DbDataSource>(_ => new SampleSqliteDataSource(connectionString));

if (folder is not null)
{
    string tenantFolder = folder.Path;

    // One file per tenant, listed by the application itself: the studio asks it for a connection string only when somebody opens that tenant.
    builder.Services.AddSingleton(_ => new SampleTenantDatabases(tenantFolder));

    // A named shared-cache memory database, kept alive by one open connection of the application's own, so that the Connection page's shared-memory notice can be seen.
    builder.Services.AddSingleton<SampleMemoryDatabase>();
}

// A folder of database copies, listed by the host on every listing: what a support engineer collects from phones and tablets (docs/device-databases.md). The key unset, nothing changes.
string? snapshotFolder = builder.Configuration[SampleSnapshotFolder.ConfigurationKey];
snapshotFolder = string.IsNullOrWhiteSpace(snapshotFolder) ? null : Path.GetFullPath(snapshotFolder);

if (snapshotFolder is not null)
{
    if (!Directory.Exists(snapshotFolder))
    {
        throw new DirectoryNotFoundException(SampleSnapshotFolder.ConfigurationKey + " names a folder that does not exist, and the sample never creates one: " + snapshotFolder);
    }

    Console.WriteLine("Data Studio SQLite sample: also listing the *.db and *.sqlite files of " + snapshotFolder + " as the source 'snapshots'. The sample writes nothing there.");
    builder.Services.AddSingleton(_ => new SampleSnapshotFolder(snapshotFolder));
}

builder.Services
    .AddDataStudio(studio =>
    {
        // Who gets in: the shell evaluates it against the host's own authorization, and never authenticates anybody itself.
        studio.AuthorizationPolicy = SamplePolicies.Studio;
    })
    .AddSqlite(options =>
    {
        // Who may use each capability: the module evaluates it against the host's own authorization. The write policy is asked about each capability by name.
        options.WriteAuthorizationPolicy = SamplePolicies.StudioCapability;

        // All three are off until the host says otherwise: running SQL, reading rows and definitions, and reading definitions alone. `All()` is the one-line, greppable opt-in; the
        // shell's `ReadOnly` overrides it whatever it says.
        options.Capabilities = SqliteCapabilities.All();

        if (folder is not null)
        {
            options.AddDatabaseSource("tenants", static services => services.GetRequiredService<SampleTenantDatabases>());
            options.AddDataSource("cache", static services => services.GetRequiredService<SampleMemoryDatabase>().DataSource);
        }

        if (snapshotFolder is not null)
        {
            options.AddDatabaseSource("snapshots", static services => services.GetRequiredService<SampleSnapshotFolder>());
        }
    });
#endregion

// Outside the README's snippet on purpose: the header's "Back to application" link, to the sample's own landing page.
builder.Services.Configure<DataStudioOptions>(static options => options.ApplicationPath = "/");

WebApplication app = builder.Build();

if (folder is not null)
{
    // The memory database exists from the start, not from the first visitor: its one open connection is what keeps it alive.
    _ = app.Services.GetRequiredService<SampleMemoryDatabase>();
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
    string sources = folder is null
        ? "the database <code>ConnectionStrings:Sqlite</code> names, as the source <code>default</code>, read as it is: the sample writes nothing to it"
        : "the demo database as the source <code>default</code>, <code>tenant-a</code>, <code>tenant-b</code> and <code>tenant-c</code> under the source <code>tenants</code>, "
          + "and a shared memory database as the source <code>cache</code>";

    context.Response.ContentType = "text/html; charset=utf-8";
    return context.Response.WriteAsync($$"""
        <!DOCTYPE html>
        <html lang="en">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width, initial-scale=1" />
          <title>Data Studio SQLite sample</title>
          <link rel="icon" href="data:," />
          <style>
            body { font-family: system-ui, sans-serif; margin: 3rem auto; max-width: 48rem; line-height: 1.5; padding: 0 1rem; }
            code { background: #f1f5f9; padding: .1rem .3rem; border-radius: 3px; }
          </style>
        </head>
        <body>
          <h1>Data Studio SQLite sample</h1>
          <p>{{who}}</p>
          <ul>
            <li><a href="/studio">Open Data Studio</a> &mdash; mounted at <code>/studio</code>, with {{sources}}</li>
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
