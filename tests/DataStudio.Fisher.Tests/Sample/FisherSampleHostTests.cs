using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

using Fisher;

using DataStudio.Sample.Fisher.Domain;

namespace DataStudio.Fisher.Tests.Sample;

/// <summary>The collection of the tests that start the sample: it runs alone, because the console calls that stop the host are process-wide.</summary>
[CollectionDefinition(FisherSampleProcess.CollectionName, DisableParallelization = true)]
public sealed class FisherSampleHostSerial;

/// <summary>
/// The Fisher sample, started as a plain <c>dotnet run</c> would start it, in a child process that needs no Docker: with nothing configured it writes its two stores through Fisher into a
/// throwaway folder, a signed-in <c>admin</c> gets the studio's front page, the SQLite pages and every page of the store kit served at <c>/studio/fisher</c>, the folder is gone once it has
/// stopped, and a folder somebody configured is left exactly as it was found.
/// </summary>
[Collection(FisherSampleProcess.CollectionName)]
public class FisherSampleHostTests
{
    private static readonly string[] Pages =
    [
        "/",
        "/studio/sqlite/storage",
        "/studio/sqlite/database",
        "/studio/sqlite/database/connection",
        "/studio/sqlite/relationships",
        "/studio/sqlite/query",
        "/studio/fisher",
        "/studio/fisher/stores",
        "/studio/fisher/tenants",
        "/studio/fisher/config",
        "/studio/fisher/documents",
        "/studio/fisher/documents/customer",
        "/studio/fisher/events/streams",
        "/studio/fisher/events/feed",
        "/studio/fisher/events/types",
        "/studio/fisher/events/flow",
        "/studio/fisher/events/dead-letters",
        "/studio/fisher/projections",
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Started_with_nothing_configured_it_writes_its_stores_serves_the_pages_to_admin_and_removes_its_folder_when_it_stops()
    {
        string? folder;

        await using (FisherSampleProcess host = await FisherSampleProcess.StartAsync(cancellationToken: Token))
        {
            folder = host.Folder;

            folder.Should().NotBeNullOrWhiteSpace("the banner names the throwaway folder. Log: " + host.Log);
            Directory.Exists(folder).Should().BeTrue("the folder exists while the host runs");
            File.Exists(Path.Combine(folder!, ".data-studio-sample-fisher")).Should().BeTrue("a folder the sample removes is one it marked");
            File.Exists(Path.Combine(folder!, "orders.db")).Should().BeTrue("the primary store is one file, built by Fisher");
            File.Exists(Path.Combine(folder!, "audit", "north.db")).Should().BeTrue("the secondary store has a file for a tenant that was written to");
            File.Exists(Path.Combine(folder!, "audit", "south.db")).Should().BeTrue();
            File.Exists(Path.Combine(folder!, "audit", "west.db")).Should().BeFalse("the tenant the directory names and nothing writes to has no file");

            using HttpClient client = await SignedInAsync(host, "admin");

            foreach (string page in Pages)
            {
                using HttpResponseMessage response = await client.GetAsync(new Uri(page, UriKind.Relative), Token);

                TestContext.Current.SendDiagnosticMessage("{0} -> {1}", page, (int) response.StatusCode);
                response.StatusCode.Should().Be(HttpStatusCode.OK, page + ". Log: " + host.Log);
            }

            using HttpResponseMessage front = await client.GetAsync(new Uri("/studio", UriKind.Relative), Token);

            front.StatusCode.Should().Be(HttpStatusCode.Redirect, "the front page sends a visitor to the module's home. Log: " + host.Log);
            front.Headers.Location!.ToString().Should().EndWith("/studio/fisher", "the module's home is the store kit's overview");

            await host.StopAsync();
        }

        Directory.Exists(folder).Should().BeFalse("the sample removes its throwaway folder when it stops");
    }

    [Fact]
    public async Task A_host_that_fails_before_it_runs_removes_its_throwaway_folder()
    {
        (int exitCode, string log) = await FisherSampleProcess.RunToExitAsync(new Dictionary<string, string?> { ["FisherSample__FailStartup"] = "true" }, Token);

        exitCode.Should().NotBe(0, "the sample fails on purpose. Log: " + log);

        Match banner = Regex.Match(log, @"reads those:\s*\r?\n\s+(?<folder>\S[^\r\n]*)", RegexOptions.None, TimeSpan.FromSeconds(5));
        banner.Success.Should().BeTrue("it had made its folder before it failed. Log: " + log);

        Directory.Exists(banner.Groups["folder"].Value.Trim()).Should().BeFalse("every way out of the sample removes the folder it made, a failure included. Log: " + log);
    }

    [Fact]
    public async Task The_audit_store_over_a_configured_folder_makes_no_directory_and_over_the_samples_own_folder_it_does()
    {
        string folder = Path.Combine(Path.GetTempPath(), "fisher-sample-audit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);

        try
        {
            await using (DocumentStore configured = DocumentStore.For(options => SampleStore.ConfigureAudit(options, folder, createSchema: false)))
            {
                configured.Tenancy.AllDatabases().Should().HaveCount(SampleStore.AuditTenantIds.Count, "the store lists its tenants");
            }

            Directory.EnumerateFileSystemEntries(folder).Should().BeEmpty("a store over a folder somebody configured makes no directory and no file");

            await using (DocumentStore own = DocumentStore.For(options => SampleStore.ConfigureAudit(options, folder, createSchema: true)))
            {
                own.Tenancy.AllDatabases().Should().HaveCount(SampleStore.AuditTenantIds.Count);
            }

            Directory.Exists(Path.Combine(folder, SampleStore.AuditFolder)).Should().BeTrue("the check above can fail: the directory source does make its directory");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_visitor_who_is_not_signed_in_is_not_served_the_pages()
    {
        await using FisherSampleProcess host = await FisherSampleProcess.StartAsync(cancellationToken: Token);

        using HttpClient client = Client(host);
        using HttpResponseMessage response = await client.GetAsync(new Uri(Pages[1], UriKind.Relative), Token);

        response.StatusCode.Should().NotBe(HttpStatusCode.OK);

        await host.StopAsync();
    }

    [Fact]
    public async Task A_folder_somebody_configured_is_read_as_it_is_and_nothing_is_written_to_it()
    {
        string folder = Path.Combine(Path.GetTempPath(), "fisher-sample-configured-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(Path.Combine(folder, "keep"));
        await File.WriteAllTextAsync(Path.Combine(folder, "notes.txt"), "somebody's own folder", Token);

        try
        {
            string[] before = Snapshot(folder);

            await using (FisherSampleProcess host = await FisherSampleProcess.StartAsync(
                new Dictionary<string, string?> { ["FisherSample__Folder"] = folder },
                Token))
            {
                host.Folder.Should().BeNull("a configured folder makes no throwaway folder. Log: " + host.Log);

                using HttpClient client = await SignedInAsync(host, "admin");

                foreach (string page in Pages)
                {
                    using HttpResponseMessage response = await client.GetAsync(new Uri(page, UriKind.Relative), Token);

                    response.StatusCode.Should().Be(HttpStatusCode.OK, page + " for a configured folder. Log: " + host.Log);
                }

                await host.StopAsync();
            }

            Snapshot(folder).Should().Equal(before, "the sample never writes to a folder it did not make: same files, same bytes, no store, no marker, no daemon");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static HttpClient Client(FisherSampleProcess host) =>
        new(new HttpClientHandler { UseCookies = true, AllowAutoRedirect = false, CookieContainer = new CookieContainer() })
        {
            BaseAddress = host.BaseAddress,
            Timeout = TimeSpan.FromSeconds(60),
        };

    /// <summary>A client holding the cookie of the sample's own login form, which wants an antiforgery token and the user name as the password.</summary>
    private static async Task<HttpClient> SignedInAsync(FisherSampleProcess host, string user)
    {
        HttpClient client = Client(host);

        try
        {
            string form = await client.GetStringAsync(new Uri("/login", UriKind.Relative), Token);
            Match token = Regex.Match(form, "name=\"__RequestVerificationToken\"[^>]*value=\"(?<token>[^\"]+)\"", RegexOptions.None, TimeSpan.FromSeconds(5));
            token.Success.Should().BeTrue("the login form carries its antiforgery token");

            using FormUrlEncodedContent body = new(
            [
                new KeyValuePair<string, string>("username", user),
                new KeyValuePair<string, string>("password", user),
                new KeyValuePair<string, string>("returnUrl", "/"),
                new KeyValuePair<string, string>("__RequestVerificationToken", WebUtility.HtmlDecode(token.Groups["token"].Value)),
            ]);

            using HttpResponseMessage login = await client.PostAsync(new Uri("/login", UriKind.Relative), body, Token);

            login.StatusCode.Should().Be(HttpStatusCode.Redirect, "a successful sign-in redirects. Log: " + host.Log);

            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>Every entry of the folder, below it too - directories as well as files, a file with a hash of its bytes: what a start over a configured folder must leave as it found it.</summary>
    private static string[] Snapshot(string folder) =>
        [.. Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(entry => Path.GetRelativePath(folder, entry) + (Directory.Exists(entry) ? "/" : ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(entry)))))];
}
