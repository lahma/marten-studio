using AngleSharp.Dom;

using Bunit;

using Confluent.Kafka;

using DataStudio.Kafka.Components.Pages;
using DataStudio.Kafka.Services;
using DataStudio.Kafka.Tests.Support;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>Cluster settings (D-UI decision 8b): what the host handed the Kafka module, one setting at a time, and what the Kafka module's clients change.</summary>
public class KafkaSettingsPageTests
{
    private const string Sentinel = "S3NT1NEL-4f9a2c";

    private static async Task<IRenderedComponent<KafkaSettingsPage>> OpenAsync(KafkaCatalogRig rig)
    {
        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate("kafka/settings?cluster=settings", intercepted: false);
        return rig.Studio.Context.Render<KafkaSettingsPage>();
    }

    private static KafkaCatalogRig Rig(Action<KafkaEngineOptions> engine) => new(engine, cluster: "settings");

    private static IElement Row(IRenderedComponent<KafkaSettingsPage> page, string table, string key) =>
        page.Find($"[role=region][aria-label=\"{table}\"]").QuerySelectorAll("tbody tr").Single(x => x.QuerySelector("code")?.TextContent == key);

    [Fact]
    public async Task A_secret_reads_set_and_its_value_is_nowhere_in_the_markup()
    {
        await using KafkaCatalogRig rig = Rig(o => o.AddCluster(
            "settings",
            new ClientConfig
            {
                BootstrapServers = "broker-1:9092",
                SecurityProtocol = SecurityProtocol.SaslSsl,
                SaslMechanism = SaslMechanism.Plain,
                SaslUsername = "app",
                SaslPassword = Sentinel,
                SslKeyPem = Sentinel + "-pem",
                SaslOauthbearerClientSecret = Sentinel + "-oauth",
                SslCaLocation = "/nowhere/ca.pem",
            }));

        IRenderedComponent<KafkaSettingsPage> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll("[aria-label='Your settings'] tbody tr").Should().NotBeEmpty());
        page.Markup.Should().NotContain("S3NT1NEL");
        Row(page, "Your settings", "sasl.password").TextContent.Should().Contain("set").And.Contain("secret");
        Row(page, "Your settings", "ssl.key.pem").TextContent.Should().Contain("set");
        Row(page, "Your settings", "bootstrap.servers").TextContent.Should().Contain("broker-1:9092");
        Row(page, "Your settings", "ssl.ca.location").TextContent.Should().Contain("/nowhere/ca.pem").And.Contain("path");
        page.Markup.Should().Contain(KafkaText.SettingsLead);
    }

    [Fact]
    public async Task The_capabilities_table_is_the_one_page_that_names_the_option_behind_each_capability()
    {
        await using KafkaCatalogRig rig = new(
            engine: o => o.AddCluster("settings", new ClientConfig { BootstrapServers = "broker-1:9092" }),
            studio: o => o.Capabilities.SearchRecords = true,
            cluster: "settings");

        IRenderedComponent<KafkaSettingsPage> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll("[aria-label='Capabilities'] tbody tr").Should().HaveCount(4));
        string[] rows = [.. page.FindAll("[aria-label='Capabilities'] tbody tr").Select(static x => string.Join(" | ", x.QuerySelectorAll("td").Select(static c => c.TextContent.Trim())))];
        rows.Should().Equal(
            "SearchRecords | on | KafkaOptions.Capabilities.SearchRecords",
            "ReadPayloads | off | KafkaOptions.Capabilities.ReadPayloads",
            "ExportRecords | off | KafkaOptions.Capabilities.ExportRecords",
            "LiveTail | off | KafkaOptions.Capabilities.LiveTail");
    }

    [Fact]
    public async Task A_capability_a_Production_profile_forbids_reads_forbidden_by_the_profile_not_on()
    {
        await using KafkaCatalogRig rig = new(studio: o => o.Capabilities = KafkaCapabilities.All(), profile: KafkaProfile.Production);

        IRenderedComponent<KafkaSettingsPage> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll("[aria-label='Capabilities'] tbody tr").Should().HaveCount(4));
        string[] rows = [.. page.FindAll("[aria-label='Capabilities'] tbody tr").Select(static x => string.Join(" | ", x.QuerySelectorAll("td").Take(2).Select(static c => c.TextContent.Trim())))];
        rows.Should().Equal(
            "SearchRecords | on",
            "ReadPayloads | on",
            "ExportRecords | forbidden by the profile",
            "LiveTail | forbidden by the profile");
    }

    [Fact]
    public async Task The_builder_hints_for_the_profile_and_for_consumer_groups_are_on_Settings()
    {
        await using KafkaCatalogRig rig = Rig(o => o.AddCluster("settings", new ClientConfig { BootstrapServers = "broker-1:9092" }));

        IRenderedComponent<KafkaSettingsPage> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll(".ms-k-profile-hint").Should().ContainSingle());
        page.Find(".ms-k-profile-hint").TextContent.Should().Contain("KafkaClusterBuilder.Profile").And.Contain("even when they are granted");
        page.Find(".ms-k-groups-hint").TextContent.Should().Contain("KafkaClusterBuilder.ConsumerGroup").And.Contain("UseWolverineKafka");
        page.Find(".ms-k-profile-hint").TextContent.Should().Contain("UseWolverineKafka", "a discovered cluster sets its profile there, not in AddCluster alone");
    }

    [Fact]
    public async Task The_overrides_table_lists_D37()
    {
        await using KafkaCatalogRig rig = Rig(o => o.AddCluster("settings", new ClientConfig { BootstrapServers = "broker-1:9092" }));

        IRenderedComponent<KafkaSettingsPage> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll("[aria-label=\"What Data Studio's clients change\"] tbody tr").Should().NotBeEmpty());
        string[] keys = [.. page.FindAll("[aria-label=\"What Data Studio's clients change\"] tbody tr code").Select(static x => x.TextContent)];
        keys.Should().Contain(["enable.auto.commit", "enable.auto.offset.store", "allow.auto.create.topics", "group.id", "isolation.level", "auto.offset.reset"]);
        Row(page, "What Data Studio's clients change", "enable.auto.commit").TextContent.Should().Contain("nothing is committed or stored");
        page.Find(".ms-k-oauth").TextContent.Should().Be("OAuth token refresh: not declared");
    }

    [Fact]
    public async Task One_config_has_no_role_column()
    {
        await using KafkaCatalogRig rig = Rig(o => o.AddCluster("settings", new ClientConfig { BootstrapServers = "broker-1:9092" }));

        IRenderedComponent<KafkaSettingsPage> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll("[aria-label='Your settings'] tbody tr").Should().NotBeEmpty());
        page.FindAll("[aria-label='Your settings'] thead th").Select(static x => x.TextContent).Should().Equal("Setting", "Value");
    }

    [Fact]
    public async Task Separate_configs_add_the_role_column()
    {
        await using KafkaCatalogRig rig = new(
            o => o.AddCluster(
                "split",
                new ConsumerConfig { BootstrapServers = "consumer-broker:9092", GroupId = "app" },
                new AdminClientConfig { BootstrapServers = "admin-broker:9092" }),
            cluster: "split");
        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate("kafka/settings?cluster=split", intercepted: false);

        IRenderedComponent<KafkaSettingsPage> split = rig.Studio.Context.Render<KafkaSettingsPage>();

        split.WaitForAssertion(() => split.FindAll("[aria-label='Your settings'] thead th").Select(static x => x.TextContent).Should().Equal("Setting", "Value", "Role"));
        string[] servers = [.. split.FindAll("[aria-label='Your settings'] tbody tr")
            .Where(static x => x.QuerySelector("code")?.TextContent == "bootstrap.servers")
            .Select(static x => x.TextContent)];
        servers.Should().HaveCount(2, "a key with two values is two rows, each keyed on its role");
        servers.Should().Contain(static x => x.Contains("consumer-broker", StringComparison.Ordinal) && x.Contains("scans", StringComparison.Ordinal));
        servers.Should().Contain(static x => x.Contains("admin-broker", StringComparison.Ordinal) && x.Contains("metadata", StringComparison.Ordinal));
    }

    // ---- D55: the page is a report (UX3-CHROME 4)

    [Fact]
    public async Task The_pages_explanations_are_its_About_word_for_word_and_closed()
    {
        await using KafkaCatalogRig rig = Rig(o => o.AddCluster("settings", new ClientConfig { BootstrapServers = "broker-1:9092" }));

        IRenderedComponent<KafkaSettingsPage> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll("[aria-label='Your settings'] tbody tr").Should().NotBeEmpty());
        page.Find("h1.ms-page-title").TextContent.Trim().Should().Be("Cluster settings");
        IElement toggle = page.Find("button.ms-about-toggle");
        toggle.GetAttribute("data-ms-toggle").Should().Be("about:kafka/settings");
        toggle.GetAttribute("aria-expanded").Should().Be("false");
        IElement about = page.Find("#" + toggle.GetAttribute("aria-controls"));
        about.HasAttribute("hidden").Should().BeTrue("the About is rendered closed");
        about.QuerySelectorAll("p").Select(static x => x.TextContent.Trim()).Should().Equal(
            KafkaText.SettingsLead, KafkaText.ProfileHint, KafkaText.ConsumerGroupsHint, KafkaText.ClientsChangeLead);
        page.FindAll(".ms-muted").Where(static x => x.Closest(".ms-about") is null).Select(static x => x.TextContent)
            .Should().NotContain(x => x.Contains(KafkaText.SettingsLead, StringComparison.Ordinal) || x.Contains(KafkaText.ProfileHint, StringComparison.Ordinal),
                "nothing stands twice: what moved into the About is not on the page as well");
    }

    [Fact]
    public async Task The_settings_are_the_main_content_and_come_before_the_profile_the_capabilities_and_the_clients_table()
    {
        await using KafkaCatalogRig rig = Rig(o => o.AddCluster("settings", new ClientConfig { BootstrapServers = "broker-1:9092" }));

        IRenderedComponent<KafkaSettingsPage> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll("[aria-label='Your settings'] tbody tr").Should().NotBeEmpty());
        IElement main = page.FindAll("[data-ms-main]").Should().ContainSingle().Which;
        main.QuerySelector("[aria-label='Your settings']").Should().NotBeNull();
        main.QuerySelector("h2")!.TextContent.Should().Be("Your settings");

        page.FindAll("[role=region][aria-label]").Select(static x => x.GetAttribute("aria-label"))
            .Where(static x => x is "Your settings" or "Capabilities" or "What Data Studio's clients change")
            .Should().Equal("Your settings", "Capabilities", "What Data Studio's clients change");
    }

    [Fact]
    public async Task A_cluster_with_no_profile_still_says_so_in_a_visible_line_and_a_read_only_studio_says_which_option_did_it()
    {
        await using KafkaCatalogRig rig = Rig(o => o.AddCluster("settings", new ClientConfig { BootstrapServers = "broker-1:9092" }));
        rig.Studio.Context.ShellOptions.ReadOnly = true;

        IRenderedComponent<KafkaSettingsPage> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll("[aria-label='Your settings'] tbody tr").Should().NotBeEmpty());
        IElement warning = page.FindAll("p.ms-k-note-warning").Should().ContainSingle(static x => x.TextContent.Trim() == KafkaText.NoProfileWarning).Which;
        warning.Closest("details, [hidden], [popover], .ms-about").Should().BeNull("a notice that changes how to read the limits stays visible");
        IElement readOnly = page.FindAll("p.ms-muted").Single(static x => x.TextContent.Contains("turns every capability off", StringComparison.Ordinal));
        readOnly.Closest("details, [hidden], [popover], .ms-about").Should().BeNull();
    }

    [Fact]
    public async Task Why_a_setting_differs_is_a_note_beside_its_name_and_there_is_no_why_column()
    {
        await using KafkaCatalogRig rig = Rig(o => o.AddCluster("settings", new ClientConfig { BootstrapServers = "broker-1:9092" }));

        IRenderedComponent<KafkaSettingsPage> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll("[aria-label=\"What Data Studio's clients change\"] tbody tr").Should().NotBeEmpty());
        page.FindAll("[aria-label=\"What Data Studio's clients change\"] thead th").Select(static x => x.TextContent).Should().Equal("Setting", "Data Studio's value");

        IElement row = Row(page, "What Data Studio's clients change", "enable.auto.commit");
        IElement hint = row.QuerySelector("td:first-child .ms-hint")!;
        hint.QuerySelector("button")!.GetAttribute("aria-label").Should().Be(KafkaText.OverrideWhyLabel("enable.auto.commit"));
        hint.QuerySelector("[popover]")!.TextContent.Should().Contain("nothing is committed or stored", "the reason is the note, word for word");
        row.QuerySelector("td:last-child")!.TextContent.Should().NotContain("nothing is committed or stored");
    }

    /// <summary>UX3-POLISH-2 4/5: a dotted name wraps after a dot and never inside a word; the soft break reads and copies as nothing.</summary>
    [Fact]
    public async Task A_dotted_name_has_a_soft_break_after_each_dot_and_none_inside_a_word()
    {
        await using KafkaCatalogRig rig = new(
            engine: o => o.AddCluster("settings", new ClientConfig { BootstrapServers = "broker-1:9092", AllowAutoCreateTopics = false }),
            studio: o => o.Capabilities.SearchRecords = true,
            cluster: "settings");

        IRenderedComponent<KafkaSettingsPage> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll("[aria-label='Capabilities'] tbody tr").Should().HaveCount(4));

        // The host's own setting, the option behind a capability, and one of Data Studio's overrides.
        Row(page, "Your settings", "bootstrap.servers").QuerySelector("code.ms-k-setting-name")!.InnerHtml.Should().Be("bootstrap.<wbr>servers");
        page.Find("[aria-label='Capabilities'] tbody tr td:last-child code.ms-k-setting-name").InnerHtml.Should().Be("KafkaOptions.<wbr>Capabilities.<wbr>SearchRecords");
        Row(page, "What Data Studio's clients change", "enable.auto.commit").QuerySelector("code.ms-k-setting-name")!.InnerHtml.Should().Be("enable.<wbr>auto.<wbr>commit");

        // Every soft break stands straight after a dot, so no word is ever offered a break inside it.
        foreach (IElement name in page.FindAll("code.ms-k-setting-name"))
        {
            name.InnerHtml.Replace("<wbr>", string.Empty, StringComparison.Ordinal).Should().Be(name.TextContent, "the break is not text");
            System.Text.RegularExpressions.Regex.IsMatch(name.InnerHtml, @"(?<!\.)<wbr>").Should().BeFalse("a <wbr> follows a dot only");
        }
    }

    /// <summary>UX3-POLISH-2 4/5: each setting's explanation is a hint a keyboard and a touch screen reach, and no cell leans on a tooltip alone.</summary>
    [Fact]
    public async Task Every_explanation_on_the_page_is_a_hint_and_not_a_title_on_the_name()
    {
        await using KafkaCatalogRig rig = Rig(o => o.AddCluster("settings", new ClientConfig { BootstrapServers = "broker-1:9092" }));

        IRenderedComponent<KafkaSettingsPage> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll("[aria-label=\"What Data Studio's clients change\"] tbody tr").Should().NotBeEmpty());

        foreach (IElement row in page.FindAll("table tbody tr"))
        {
            foreach (IElement titled in row.QuerySelectorAll("[title]").Where(static x => !x.ClassList.Contains("ms-hint-button")))
            {
                titled.Should().BeNull("a setting's explanation is an InfoHint, never a title: found " + titled.OuterHtml);
            }
        }

        page.FindAll("[aria-label=\"What Data Studio's clients change\"] tbody tr .ms-hint").Should().NotBeEmpty();
    }
}
