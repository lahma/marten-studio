using AngleSharp.Dom;

using Bunit;

using DataStudio.Components.Layout;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.JSInterop;
using DataStudio.Marten.Tests.Support;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// 1.2-HEADER over the Postgres module's own context: the environment badge, the "Back to application" link and the copy-link button are the
/// shared shell's, so the same markup has to be there under this studio's descriptor and settings. (DataStudio.Marten.Tests holds the longer
/// set, over the Marten module's.)
/// </summary>
public class HeaderAdditionsTests
{
    private static PostgresComponentContext Context(string? environment = "Production") => new(services =>
    {
        if (environment is not null)
        {
            services.AddSingleton<IHostEnvironment>(new NamedEnvironment(environment));
        }
    });

    [Theory]
    [InlineData("Production", "ms-env-badge-production", "danger")]
    [InlineData("Staging", "ms-env-badge-staging", "warning")]
    [InlineData("Development", "ms-env-badge-development", "success")]
    [InlineData("QA", "ms-env-badge-other", "")]
    public void The_header_shows_the_environment_in_the_colour_of_its_kind(string name, string expectedClass, string expectedTone)
    {
        using PostgresComponentContext context = Context(name);

        IRenderedComponent<StudioLayout> layout = context.Render<StudioLayout>(parameters => parameters.Add(x => x.Body, static builder => builder.AddContent(0, string.Empty)));

        IElement badge = layout.Find(".ms-header-left > .ms-env-badge");
        badge.TextContent.Trim().Should().Be(name);
        badge.ClassList.Should().Contain(expectedClass);
        ChipTones.Of(badge).Should().Be(expectedTone, "the colour of the kind is the chip's tone; a name that is none of the three has none");
    }

    [Fact]
    public void A_host_with_no_IHostEnvironment_has_no_badge()
    {
        using PostgresComponentContext context = Context(environment: null);

        context.Render<StudioLayout>(parameters => parameters.Add(x => x.Body, static builder => builder.AddContent(0, string.Empty)))
            .FindAll(".ms-env-badge").Should().BeEmpty();
    }

    [Fact]
    public void The_back_link_is_there_only_when_the_option_is_set_and_goes_where_it_says()
    {
        using PostgresComponentContext without = Context();
        without.Render<StudioLayout>(parameters => parameters.Add(x => x.Body, static builder => builder.AddContent(0, string.Empty)))
            .FindAll(".ms-back-link").Should().BeEmpty();

        using PostgresComponentContext with = Context();
        with.ShellOptions.ApplicationPath = "/";
        IElement link = with.Render<StudioLayout>(parameters => parameters.Add(x => x.Body, static builder => builder.AddContent(0, string.Empty)))
            .Find(".ms-header-right > a.ms-back-link");

        link.GetAttribute("href").Should().Be("/", "not re-rooted under /studio");
        link.TextContent.Trim().Should().Be("Back to application");
    }

    [Fact]
    public async Task Copy_link_puts_the_address_with_its_scope_on_the_clipboard()
    {
        using PostgresComponentContext context = Context();
        context.Navigate("postgres/database?store=default&db=default");
        context.JSInterop.Setup<bool>("martenStudio.clipboard.copyText", _ => true).SetResult(true);

        IRenderedComponent<CopyLinkButton> button = context.Render<CopyLinkButton>();
        await button.Find("button.ms-copy-link-button").ClickAsync();

        context.JSInterop.Invocations["martenStudio.clipboard.copyText"].Should().ContainSingle()
            .Which.Arguments[0].Should().Be(context.CurrentUri);
        button.Find(".ms-copy-link-status").TextContent.Trim().Should().Be("Link copied");
    }

    [Fact]
    public async Task A_refused_copy_shows_the_text_box_and_a_lost_circuit_does_too()
    {
        using PostgresComponentContext refused = Context();
        refused.JSInterop.Setup<bool>("martenStudio.clipboard.copyText", _ => true).SetResult(false);
        IRenderedComponent<CopyLinkButton> first = refused.Render<CopyLinkButton>();
        await first.Find("button.ms-copy-link-button").ClickAsync();
        first.Find(".ms-copy-link-fallback input").GetAttribute("value").Should().Be(refused.CurrentUri);

        using PostgresComponentContext gone = Context();
        gone.JSInterop.Setup<bool>("martenStudio.clipboard.copyText", _ => true).SetException(new JSDisconnectedException("the circuit closed"));
        IRenderedComponent<CopyLinkButton> second = gone.Render<CopyLinkButton>();
        await second.Awaiting(x => x.Find("button.ms-copy-link-button").ClickAsync()).Should().NotThrowAsync();
        second.FindAll(".ms-copy-link-fallback input").Should().ContainSingle();
    }

    private sealed class NamedEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "DataStudio.Postgres.Tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
