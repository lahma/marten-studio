using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Sample;

/// <summary>
/// The collection of the tests that start the sample: it runs alone, because the console calls that stop the host (FreeConsole, AttachConsole, SetConsoleCtrlHandler) are process-wide.
/// </summary>
[CollectionDefinition(SqliteSampleProcess.CollectionName, DisableParallelization = true)]
public sealed class SqliteSampleHostSerial;

/// <summary>
/// The SQLite sample, started as a plain <c>dotnet run</c> would start it, in a child process that needs no Docker: it starts with nothing configured, a signed-in <c>admin</c> gets the
/// Connection and Storage pages of the default source, its throwaway folder is gone once it has stopped, and a database somebody configured is read and never written to
/// (REVIEW-2A finding 1 was a Development host whose pages answered 500; only a started host shows that).
/// </summary>
[Collection(SqliteSampleProcess.CollectionName)]
public class SqliteSampleHostTests
{
    private static readonly string[] Pages =
    [
        "/studio/sqlite/database/connection",
        "/studio/sqlite/storage",
        "/studio/sqlite",
        "/studio/sqlite/database",
        "/studio/sqlite/database/object?schema=main&name=customers",
        "/studio/sqlite/database/object?schema=main&name=customers&tab=rows",
        "/studio/sqlite/database/row?schema=main&name=customers&key.id=i:1",
        "/studio/sqlite/relationships",
        "/studio/sqlite/query",
        "/studio/sqlite/query?sql=select%20sqlite_version()",
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Started_with_nothing_configured_it_serves_the_pages_to_admin_and_removes_its_folder_when_it_stops()
    {
        string? folder;

        await using (SqliteSampleProcess host = await SqliteSampleProcess.StartAsync(cancellationToken: Token))
        {
            folder = host.Folder;

            folder.Should().NotBeNullOrWhiteSpace("the banner names the throwaway folder. Log: " + host.Log);
            Directory.Exists(folder).Should().BeTrue("the folder exists while the host runs");
            File.Exists(Path.Combine(folder!, ".data-studio-sample-sqlite")).Should().BeTrue("a folder the sample removes is one it marked");

            using HttpClient client = await SignedInAsync(host, "admin");

            foreach (string page in Pages)
            {
                using HttpResponseMessage response = await client.GetAsync(new Uri(page, UriKind.Relative), Token);

                TestContext.Current.SendDiagnosticMessage("{0} -> {1}", page, (int) response.StatusCode);
                response.StatusCode.Should().Be(HttpStatusCode.OK, page + " for the default source. Log: " + host.Log);
            }

            await host.StopAsync();
        }

        Directory.Exists(folder).Should().BeFalse("the sample removes its throwaway folder when it stops");
    }

    [Fact]
    public async Task A_visitor_who_is_not_signed_in_is_not_served_the_pages()
    {
        await using SqliteSampleProcess host = await SqliteSampleProcess.StartAsync(cancellationToken: Token);

        using HttpClient client = Client(host);
        using HttpResponseMessage response = await client.GetAsync(new Uri(Pages[0], UriKind.Relative), Token);

        response.StatusCode.Should().NotBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Token)).Should().NotContain("Connection string");

        await host.StopAsync();
    }

    [Fact]
    public async Task A_database_somebody_configured_is_read_as_it_is_and_nothing_is_written_to_it()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        string[] before = Snapshot(folder.Path);
        DateTime modified = File.GetLastWriteTimeUtc(path);

        await using (SqliteSampleProcess host = await SqliteSampleProcess.StartAsync(
            new Dictionary<string, string?> { ["ConnectionStrings__Sqlite"] = TestDatabase.HostString(path) },
            Token))
        {
            host.Folder.Should().BeNull("a configured database makes no throwaway folder. Log: " + host.Log);

            using HttpClient client = await SignedInAsync(host, "admin");

            foreach (string page in Pages)
            {
                using HttpResponseMessage response = await client.GetAsync(new Uri(page, UriKind.Relative), Token);

                response.StatusCode.Should().Be(HttpStatusCode.OK, page + " for a configured database. Log: " + host.Log);
            }

            await host.StopAsync();
        }

        Snapshot(folder.Path).Should().Equal(before, "the sample never writes to a database it did not make: same files, same bytes");
        File.GetLastWriteTimeUtc(path).Should().Be(modified, "and the file was not touched");
    }

    private static HttpClient Client(SqliteSampleProcess host) =>
        new(new HttpClientHandler { UseCookies = true, AllowAutoRedirect = false, CookieContainer = new CookieContainer() })
        {
            BaseAddress = host.BaseAddress,
            Timeout = TimeSpan.FromSeconds(60),
        };

    /// <summary>A client holding the cookie of the sample's own login form, which wants an antiforgery token and the user name as the password.</summary>
    private static async Task<HttpClient> SignedInAsync(SqliteSampleProcess host, string user)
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

    /// <summary>Every file of the folder with a hash of its bytes: what a read-only open must leave as it found it.</summary>
    private static string[] Snapshot(string folder) =>
        [.. Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal).Select(file => Path.GetFileName(file) + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))))];
}
