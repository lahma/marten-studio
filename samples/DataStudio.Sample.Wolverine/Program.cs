using System.Net;

using DataStudio;
using DataStudio.Sample.Wolverine;
using DataStudio.Sample.Wolverine.Auth;
using DataStudio.Sample.Wolverine.Messaging;
using DataStudio.Wolverine;

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;

using Wolverine;

// The one switch this host understands. It is taken out of the arguments before the host sees them: .NET's command-line provider binds a bare `--key` to the token after it, and would swallow whatever follows.
const string AllowDataGenerationSwitch = "--allow-data-generation";
bool allowDataGeneration = args.Contains(AllowDataGenerationSwitch, StringComparer.OrdinalIgnoreCase);
string[] hostArguments = [.. args.Where(static x => !string.Equals(x, AllowDataGenerationSwitch, StringComparison.OrdinalIgnoreCase))];

WebApplicationBuilder builder = WebApplication.CreateBuilder(hostArguments);

// Started before Wolverine and Marten, which need the connection string, and with no silent fallback (D18): either something configured a database, or a throwaway container is started, or the host stops and says how to fix it.
string? postgresHostAndPort = null;
string? postgres = builder.Configuration.GetConnectionString("Postgres");

if (string.IsNullOrWhiteSpace(postgres))
{
    (postgres, postgresHostAndPort) = await EphemeralPostgres.StartAsync();
}
else if (!allowDataGeneration)
{
    // Wolverine creates tables and the sample sends messages: a database somebody configured is touched only when the host says outright that it may be.
    await Console.Error.WriteLineAsync(
        "Data Studio Wolverine sample: ConnectionStrings:Postgres is configured, and this sample creates the schemas orders, billing, wolverine and wolverine_billing there and sends messages through them. "
        + "Start once with --allow-data-generation to allow that, or leave the connection string empty to use a throwaway container.");
    return 1;
}

// Wolverine, with Marten integrated with it and the ancillary billing store: the application Data Studio is mounted over.
builder.Host.UseWolverine(options => SampleWolverine.Configure(options, postgres));

// After Wolverine's own hosted service, so that its bus is up when the traffic is sent.
builder.Services.AddHostedService<SampleTraffic>();

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.AccessDeniedPath = "/login";
        options.Cookie.Name = "data-studio-sample-wolverine";
    });

builder.Services.AddAuthorization(SamplePolicies.Configure);
SamplePolicies.AddHandlers(builder.Services);

DataStudioBuilder studio = builder.Services.AddDataStudio(options =>
{
    options.AuthorizationPolicy = SamplePolicies.Studio;
});

// The Marten module, read-only: no capability is set, so nobody changes a document or a stream here. It reads the same two stores Wolverine is integrated with.
studio.AddMarten(options =>
{
    options.StoreAuthorizationPolicy = SamplePolicies.MartenStores;

    foreach (string tenantId in SampleWolverine.TenantIds)
    {
        options.KnownTenantIds.Add(tenantId);
    }
});

// The Wolverine module: every read asks the store policy, and replay and discard (both on) ask the write policy, which only the operator passes.
studio.AddWolverine(options =>
{
    options.StoreAuthorizationPolicy = SamplePolicies.WolverineStores;
    options.WriteAuthorizationPolicy = SamplePolicies.WolverineWrite;
    options.Capabilities = WolverineCapabilities.All();
});

// The header's "Back to application" link, to the sample's own landing page.
builder.Services.Configure<DataStudioOptions>(static options => options.ApplicationPath = "/");

WebApplication app = builder.Build();

// The loud banner (D18), at Warning, on start.
if (postgresHostAndPort is not null)
{
    app.Logger.LogWarning(
        "Data Studio Wolverine sample: started a throwaway PostgreSQL at {Postgres}; it is deleted when this process stops. Set ConnectionStrings:Postgres (and start with --allow-data-generation) to use your own.",
        postgresHostAndPort);
}

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapStaticAssets();

app.MapDataStudio().RequireAuthorization(SamplePolicies.Studio);
app.MapLogin();

app.MapGet("/", (HttpContext context, IAntiforgery antiforgery) =>
{
    string who = context.User.Identity?.IsAuthenticated == true
        ? $"Signed in as <strong>{WebUtility.HtmlEncode(context.User.Identity.Name)}</strong>."
        : "Not signed in.";

    AntiforgeryTokenSet tokens = antiforgery.GetAndStoreTokens(context);
    context.Response.ContentType = "text/html; charset=utf-8";

    return context.Response.WriteAsync($$"""
        <!DOCTYPE html>
        <html lang="en">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width, initial-scale=1" />
          <title>Data Studio Wolverine sample</title>
          <link rel="icon" href="data:," />
          <style>
            body { font-family: system-ui, sans-serif; margin: 3rem auto; max-width: 48rem; line-height: 1.5; padding: 0 1rem; }
            code { background: #f1f5f9; padding: .1rem .3rem; border-radius: 3px; }
          </style>
        </head>
        <body>
          <h1>Data Studio Wolverine sample</h1>
          <p>{{who}}</p>
          <ul>
            <li><a href="/studio/wolverine">Open the Wolverine pages</a> &mdash; the Wolverine module of Data Studio, mounted at <code>/studio</code></li>
            <li><a href="/studio">Open Data Studio</a> &mdash; the front page, with the Marten and Wolverine modules</li>
            <li><a href="/login">Sign in</a> as <code>staff</code> (reads everything), <code>operator</code> (reads everything, and may replay and discard dead letters) or <code>acme</code> (one tenant only); the password is the user name</li>
          </ul>
          <p>This host sends a few messages every few seconds through Wolverine, and some of them fail: look at <em>Dead letter queue</em>.</p>
          <form method="post" action="/logout">
            <input type="hidden" name="{{LoginEndpoints.AntiforgeryFieldName}}" value="{{WebUtility.HtmlEncode(tokens.RequestToken)}}" />
            <button type="submit">Sign out</button>
          </form>
        </body>
        </html>
        """);
}).AllowAnonymous();

await app.RunAsync();

return 0;
