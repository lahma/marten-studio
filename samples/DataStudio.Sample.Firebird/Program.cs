using System.Data.Common;
using System.Net;
using System.Security.Claims;

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;

using FirebirdSql.Data.FirebirdClient;

using DataStudio;
using DataStudio.Firebird;
using DataStudio.Sample.Firebird;
using DataStudio.Sample.Firebird.Auth;

const string ConsoleKey = "studio-console";

WebApplicationBuilder builder = WebApplication.CreateBuilder(SampleSettings.HostArguments(args));

SampleSettings settings = SampleSettings.Read(builder.Configuration);

// No silent fallback to a server of somebody's: either one was configured, or the sample starts its own and removes it when it stops (D18's spirit). Declared before the
// application, so that it is disposed after it: the traffic has stopped before the server goes.
await using SampleFirebird sample = await SampleFirebird.StartAsync(settings);

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.AccessDeniedPath = "/login";
        options.Cookie.Name = "firebird-studio-sample";
    });

builder.Services.AddSamplePolicies();

#region readme_register
// The application's own data source: what a host registers to open its database from. The Firebird provider has no data source class of its own, so ADO.NET's default one is
// used. Data Studio finds the unkeyed one by itself and lists it as the source "default". It reads the connection string for connections of its own - never pooled, one
// read-only transaction each - and shows it only as settings, never as the string.
builder.Services.AddSingleton<DbDataSource>(_ => FirebirdClientFactory.Instance.CreateDataSource(sample.Main));

if (sample.Console is { } console)
{
    // A login that may only select, for the SQL console: keyed, so that it is nobody's default.
    builder.Services.AddKeyedSingleton<DbDataSource>(ConsoleKey, (_, _) => FirebirdClientFactory.Instance.CreateDataSource(console));
}

builder.Services
    .AddDataStudio(studio =>
    {
        // Who gets in: the shell evaluates it against the host's own authorization, and never authenticates anybody itself.
        studio.AuthorizationPolicy = SamplePolicies.Studio;
    })
    .AddFirebird(options =>
    {
        // Who may use each capability: the module evaluates it against the host's own authorization. The write policy is asked about each capability by name.
        options.WriteAuthorizationPolicy = SamplePolicies.StudioCapability;

        // All four are off until the host says otherwise: running SQL, reading rows and definitions, reading definitions alone, and seeing the other connections.
        // `All()` is the one-line, greppable opt-in; the shell's `ReadOnly` overrides it whatever it says.
        options.Capabilities = FirebirdCapabilities.All();

        if (sample.Console is not null)
        {
            options.ConsoleDataSource = static services => services.GetRequiredKeyedService<DbDataSource>(ConsoleKey);
        }

        if (sample.Reporting is { } reporting)
        {
            options.AddDataSource("reporting", _ => FirebirdClientFactory.Instance.CreateDataSource(reporting));
        }
    });
#endregion

// Outside the README's snippet on purpose: the header's "Back to application" link, to the sample's own landing page.
builder.Services.Configure<DataStudioOptions>(static options => options.ApplicationPath = "/");

if (sample.IsOurs && settings.Traffic)
{
    builder.Services.AddSingleton(new SampleTrafficTarget(sample.Main));
    builder.Services.AddHostedService<SampleTraffic>();
}

await using WebApplication app = builder.Build();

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
    string sources = sample.CopiedFrom is { } copied
        ? "a copy of the file <code>" + WebUtility.HtmlEncode(Path.GetFileName(copied))
          + "</code> in a throwaway server as the source <code>default</code>, read as <code>SYSDBA</code>: the file itself is not touched"
        : !sample.IsOurs
        ? "the database <code>SAMPLE_FIREBIRD</code> names, as the source <code>default</code>, read as it is: the sample writes nothing to it"
        : "the demo database as the source <code>default</code>"
          + (sample.Reporting is null ? string.Empty : " and a small second one as <code>reporting</code>")
          + (sample.Console is null ? "; the SQL console runs as the application's own login" : "; the SQL console runs as <code>" + SampleFirebird.ConsoleUser + "</code>, which may only select");

    context.Response.ContentType = "text/html; charset=utf-8";
    return context.Response.WriteAsync($$"""
        <!DOCTYPE html>
        <html lang="en">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width, initial-scale=1" />
          <title>Data Studio Firebird sample</title>
          <link rel="icon" href="data:," />
          <style>
            body { font-family: system-ui, sans-serif; margin: 3rem auto; max-width: 48rem; line-height: 1.5; padding: 0 1rem; }
            code { background: #f1f5f9; padding: .1rem .3rem; border-radius: 3px; }
          </style>
        </head>
        <body>
          <h1>Data Studio Firebird sample</h1>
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

if (sample.Server is { } server)
{
    // Said once the host listens, so that it stands beside the address: what was started, and what a test needs to see it go.
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        Console.WriteLine();
        Console.WriteLine(sample.CopiedFrom is { } copied
            ? "  Data Studio Firebird sample: a copy of " + copied + " is in a throwaway server started for this run. The file is not touched; the copy goes when the sample stops."
            : "  Data Studio Firebird sample: no SAMPLE_FIREBIRD was configured, so a throwaway server was started for this run; it is removed when the sample stops.");
        Console.WriteLine("    Image:     " + server.Image);
        Console.WriteLine("    Container: " + server.Id);
        Console.WriteLine("    Server:    " + server.Host + ":" + server.MappedPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Console.WriteLine();
    });
}

await app.RunAsync();
