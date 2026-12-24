using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Firebird.Components.Pages;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Tests.Support;
using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Firebird.Tests.Pages;

/// <summary>The connection page over a reader that answers without a server, and over the real one against a server that is not there.</summary>
public class FirebirdConnectionPageTests
{
    private const string Secret = "apppw-SENTINEL";

    private const string Host = "Data Source=127.0.0.1;Port=1;Database=/data/orders.fdb;User=app;Password=" + Secret + ";Charset=WIN1252";

    private static async Task<FirebirdComponentContext> ContextAsync(
        FirebirdPageRead<FirebirdConnectionFacts>? read, Action<FirebirdOptions>? configure = null, string host = Host) =>
        await new FirebirdComponentContext(
            options =>
            {
                options.AddDataSource("orders", _ => new CountingFirebirdDataSource(host));
                configure?.Invoke(options);
            },
            services =>
            {
                if (read is not null)
                {
                    services.AddScoped<IFirebirdConnectionReader>(_ => new Answer(read));
                }
            }).ReadyAsync();

    private static FirebirdPageRead<FirebirdConnectionFacts> Facts(int major, FirebirdTriggerState triggers = FirebirdTriggerState.Off, int count = 0) =>
        PageSamples.Read(new FirebirdConnectionFacts(
            FirebirdConnectionDescription.Describe(Host),
            PageSamples.Session(major, count),
            null,
            triggers,
            FirebirdWords.ConsoleRunsAsApplication,
            TimeSpan.FromSeconds(30)));

    private static async Task<IRenderedComponent<FirebirdConnectionPage>> RenderAsync(FirebirdComponentContext context, string until = "#conn-server")
    {
        IRenderedComponent<FirebirdConnectionPage> page = context.Render<FirebirdConnectionPage>();
        await page.WaitForAssertionAsync(() => page.FindAll(until).Should().NotBeEmpty());
        return page;
    }

    private static string Text(AngleSharp.Dom.IElement element) => string.Join(' ', element.TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));

    private static string Server(IRenderedComponent<FirebirdConnectionPage> page, string key) => page.FindAll(".ms-firebird-server .ms-kv-row")
        .Single(x => x.QuerySelector(".ms-kv-key")!.TextContent.Trim() == key).QuerySelector(".ms-kv-value")!.TextContent.Trim();

    [Theory]
    [InlineData(3, "not reported before Firebird 4.0", "not reported before Firebird 4.0")]
    [InlineData(4, "yes", "no")]
    [InlineData(5, "yes", "no")]
    public async Task The_string_the_servers_view_and_how_the_studio_connects_are_on_the_page(int major, string encrypted, string compressed)
    {
        await using FirebirdComponentContext context = await ContextAsync(Facts(major));

        IRenderedComponent<FirebirdConnectionPage> page = await RenderAsync(context);

        page.Find(".ms-page-head h1").TextContent.Trim().Should().Be("Connection");
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.Id.Should().Be("conn-string");
        Text(page.Find("tr[data-keyword='Password'] .ms-conn-value")).Should().Be("set");
        Text(page.Find("tr[data-keyword='Character Set'] .ms-conn-value")).Should().Be("WIN1252");
        Server(page, "User").Should().Be("APP");
        Server(page, "Role").Should().Be("none");
        Server(page, "Authentication").Should().Be("Srp256");
        Server(page, "Wire encryption").Should().Be(encrypted);
        Server(page, "Wire compression").Should().Be(compressed);
        page.Find(".ms-firebird-triggers").GetAttribute("data-triggers").Should().Be("off");
        page.Markup.Should().Contain(FirebirdWords.StudioConnects).And.Contain("30 s").And.Contain("ConsoleDataSource").And.NotContain(Secret);
    }

    /// <summary>The embedded engine names no protocol, for there is no network: nothing is said of a wire.</summary>
    [Fact]
    public async Task An_engine_in_the_process_claims_no_wire()
    {
        FirebirdPageRead<FirebirdConnectionFacts> read = Facts(5);
        await using FirebirdComponentContext context = await ContextAsync(
            read with { Facts = read.Facts! with { Server = read.Facts.Server! with { Protocol = null, WireEncrypted = false, WireCompressed = false } } });

        IRenderedComponent<FirebirdConnectionPage> page = await RenderAsync(context);

        Server(page, "Protocol").Should().Be("none (local)");
        page.Markup.Should().NotContain("Wire encryption").And.NotContain("Wire compression");
    }

    [Theory]
    [InlineData(0, "This database has none that would run.")]
    [InlineData(1, "runs 1 of them")]
    [InlineData(3, "runs 3 of them")]
    public async Task A_login_that_may_not_switch_triggers_off_is_told_how_many_run(int count, string words)
    {
        await using FirebirdComponentContext context = await ContextAsync(Facts(5, FirebirdTriggerState.Fire, count));

        IRenderedComponent<FirebirdConnectionPage> page = await RenderAsync(context);

        page.Find(".ms-firebird-triggers").GetAttribute("data-triggers").Should().Be("run");
        Text(page.Find(".ms-firebird-triggers")).Should().Contain(words);
    }

    [Fact]
    public async Task A_string_with_a_semicolon_missing_before_a_password_shows_nothing_of_it()
    {
        await using FirebirdComponentContext context = await ContextAsync(null, host: "Data Source=127.0.0.1;Port=1;Database=/x;User=app Password=" + Secret);

        IRenderedComponent<FirebirdConnectionPage> page = await RenderAsync(context, ".ms-conn-unreadable");

        Text(page.Find("#conn-string")).Should().Contain(FirebirdWords.ConnectionStringRunsTogether);
        Text(page.Find(".ms-conn-unreadable")).Should().Contain(FirebirdWords.ConnectionStringRunsTogether, "nothing is opened with it");
        page.FindAll(".ms-conn-settings-table").Should().BeEmpty();
        page.Markup.Should().NotContain(Secret);
    }

    [Fact]
    public async Task A_refusal_and_a_failure_say_why()
    {
        foreach (FirebirdPageRead<FirebirdConnectionFacts> read in new[]
        {
            PageSamples.Refused<FirebirdConnectionFacts>("You may not."),
            PageSamples.Failed<FirebirdConnectionFacts>("The server could not be asked."),
        })
        {
            await using FirebirdComponentContext context = await ContextAsync(read);

            IRenderedComponent<FirebirdConnectionPage> page = context.Render<FirebirdConnectionPage>();
            await page.WaitForAssertionAsync(() => page.Markup.Should().Contain(read.Refusal ?? read.Failure));

            page.FindAll("#conn-server, #conn-string").Should().BeEmpty();
        }
    }

    [Fact]
    public async Task With_no_server_the_string_is_still_listed_and_no_password_is_anywhere_on_the_page()
    {
        await using FirebirdComponentContext context = await ContextAsync(null);

        IRenderedComponent<FirebirdConnectionPage> page = await RenderAsync(context, ".ms-conn-unreadable");

        page.FindAll("tr[data-keyword]").Should().NotBeEmpty();
        page.Markup.Should().Contain("The server could not be asked").And.NotContain(Secret);
    }

    [Fact]
    public async Task A_console_login_that_cannot_be_built_is_named_by_the_exceptions_type_alone()
    {
        await using FirebirdComponentContext context = await ContextAsync(
            null, static options => options.ConsoleDataSource = static _ => throw new InvalidOperationException("password=" + Secret));

        IRenderedComponent<FirebirdConnectionPage> page = await RenderAsync(context, "#conn-opens");

        page.Markup.Should().Contain("System.InvalidOperationException").And.NotContain(Secret);
    }

    [Fact]
    public async Task The_pages_sentences_are_apart()
    {
        await using FirebirdComponentContext context = await ContextAsync(Facts(5));

        IRenderedComponent<FirebirdConnectionPage> page = await RenderAsync(context);

        // The list's sentences are items of their own here; the stylesheet has to keep them lines of their own, the kit's list being two columns of contents.
        PageText.AssertSentencesApart(page.Nodes);
        page.FindAll(".ms-conn-sentences > .ms-conn-observed-row").Should().NotBeEmpty();
        File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css")).ReplaceLineEndings("\n").Should().Contain(
            ".ms-conn-observed-list.ms-conn-sentences > .ms-conn-observed-row {\n    display: block;\n}");
    }

    [Fact]
    public async Task A_console_login_is_named_by_its_user_and_never_its_password()
    {
        await using FirebirdComponentContext context = await ContextAsync(
            null,
            static options => options.ConsoleDataSource =
                static _ => new CountingFirebirdDataSource("Data Source=127.0.0.1;Port=1;Database=/x;User=console_ro;Password=" + Secret));

        IRenderedComponent<FirebirdConnectionPage> page = await RenderAsync(context, "#conn-opens");

        page.Markup.Should().Contain("console_ro").And.NotContain(Secret);
    }

    private sealed class Answer(FirebirdPageRead<FirebirdConnectionFacts> read) : IFirebirdConnectionReader
    {
        public Task<FirebirdPageRead<FirebirdConnectionFacts>> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default) => Task.FromResult(read);
    }
}
