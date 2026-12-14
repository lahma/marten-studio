using System.Text;

using Bunit;

using Confluent.Kafka;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Drivers;
using DataStudio.Kafka.Core.Predicates;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Services;
using DataStudio.Kafka.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>The inline record detail and the helpers behind it (D-UI decisions 14 to 16): a masked field reads redacted, nothing copied is wrong, and no credential is ever in a command.</summary>
public class KafkaRecordDetailTests
{
    private const string Secret = "hunter2-S3NT1NEL";

    private static CancellationToken Ct => Xunit.TestContext.Current.CancellationToken;

    private static async Task<KafkaMatch> ReadAsync(KafkaSearchRig rig, string topic, long offset)
    {
        KafkaRecordPageResult read = await rig.Records().ReadAsync(rig.Entry, topic, 0, offset, Ct);
        return read.Should().BeOfType<KafkaRecordPageResult.Read>().Subject.Value.Record!;
    }

    private static IRenderedComponent<DataStudio.Kafka.Components.Shared.KafkaRecordDetail> Render(KafkaSearchRig rig, KafkaMatch match, string? kcat = null) =>
        rig.Studio.Context.Render<DataStudio.Kafka.Components.Shared.KafkaRecordDetail>(p => p
            .Add(x => x.Model, match)
            .Add(x => x.Cluster, rig.Entry.Key)
            .Add(x => x.Kcat, kcat));

    [Fact]
    public async Task A_masked_header_reads_redacted_by_its_rule()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Topic("orders", t => t.Redact(r => r.Header("customer-email"))));
        rig.Topic("orders");
        rig.Produce("orders", 0, 1, "k1", "v1", ("customer-email", Secret), ("correlation-id", "c-1"));

        IRenderedComponent<DataStudio.Kafka.Components.Shared.KafkaRecordDetail> detail = Render(rig, await ReadAsync(rig, "orders", 0));

        detail.Markup.Should().Contain("••• (redacted by header customer-email)").And.NotContain(Secret);
        detail.Find("span.ms-k-redacted").TextContent.Should().Be("••• (redacted by header customer-email)");
        detail.Markup.Should().Contain("c-1");
        detail.Markup.Should().Contain("Reading values is not available here.").And.NotContain("KafkaOptions");
    }

    /// <summary>UX3-FINAL 4: a header's name cell carries the class that never breaks it and keeps its column as narrow as the name, and its value cell the class that wraps. The record has no CloudEvents attributes, so the second table's heading and cells are held by the stylesheet test and in the browser.</summary>
    [Fact]
    public async Task A_headers_name_cell_never_breaks_and_its_value_cell_wraps()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Topic("orders", t => { }));
        rig.Topic("orders");
        rig.Produce("orders", 0, 1, "k1", "v1", ("correlation-id", "c-1"), ("message-type", "Orders.Placed"));

        IRenderedComponent<DataStudio.Kafka.Components.Shared.KafkaRecordDetail> detail = Render(rig, await ReadAsync(rig, "orders", 0));

        IReadOnlyList<AngleSharp.Dom.IElement> rows = detail.FindAll("[aria-label='Headers'] tbody tr");
        rows.Should().NotBeEmpty();
        foreach (AngleSharp.Dom.IElement row in rows)
        {
            row.Children[0].ClassList.Should().Contain("ms-k-attr-name");
            row.Children[1].ClassList.Should().Contain("ms-k-attr-value");
        }
    }

    /// <summary>The note stands in a hint beside Copy as, word for word, and the group that holds both is described by it (D55: a note about one control).</summary>
    private static void AssertNoteBesideCopyAs(IRenderedComponent<DataStudio.Kafka.Components.Shared.KafkaRecordDetail> detail)
    {
        AngleSharp.Dom.IElement group = detail.Find(".ms-k-detail-copy-group");
        group.QuerySelector(".ms-k-copy-menu")!.TextContent.Should().Contain("Copy as");
        AngleSharp.Dom.IElement note = group.QuerySelector(".ms-hint-popover")!;
        note.TextContent.Trim().Should().Be(KafkaText.CopyLiteralTooLong);
        note.Id.Should().EndWith("-note");
        group.GetAttribute("role").Should().Be("group", "the menu and its note are one group a screen reader enters");
        group.GetAttribute("aria-describedby").Should().Be(note.Id);
        group.QuerySelector(".ms-hint-button")!.GetAttribute("aria-label").Should().Be(KafkaText.CopyLiteralTooLongLabel);
        detail.FindAll("p.ms-k-copy-note").Should().BeEmpty("the standing paragraph became the hint");
    }

    /// <summary>Without a note, Copy as stands alone: its span is no group, so a screen reader does not announce a group of one button.</summary>
    [Fact]
    public async Task Without_a_note_copy_as_is_not_announced_as_a_group()
    {
        await using KafkaSearchRig rig = new();
        rig.Topic("orders");
        rig.Produce("orders", 0, 1, "k1", "v1");

        IRenderedComponent<DataStudio.Kafka.Components.Shared.KafkaRecordDetail> detail = Render(rig, await ReadAsync(rig, "orders", 0));

        AngleSharp.Dom.IElement group = detail.Find(".ms-k-detail-copy-group");
        group.QuerySelector(".ms-k-copy-menu")!.TextContent.Should().Contain("Copy as");
        group.QuerySelector(".ms-hint-popover").Should().BeNull("a short literal needs no note");
        group.HasAttribute("role").Should().BeFalse();
        group.HasAttribute("aria-label").Should().BeFalse();
        group.HasAttribute("aria-describedby").Should().BeFalse();
    }

    private static string ValueRow(IRenderedComponent<DataStudio.Kafka.Components.Shared.KafkaRecordDetail> detail) =>
        string.Join(' ', detail.Find("dt:contains('Value') + dd").TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public async Task The_value_row_names_the_format_once_when_the_kind_says_the_same_thing()
    {
        await using KafkaSearchRig rig = new();
        rig.Topic("orders");
        rig.Produce("orders", 0, 1, "k1", """{"a":1}""");
        rig.Produce("orders", 0, 2, "k2", "plain words");

        KafkaMatch json = await ReadAsync(rig, "orders", 0);
        KafkaMatch text = await ReadAsync(rig, "orders", 1);

        ValueRow(Render(rig, json)).Should().Be("JSON, 7 B", "the kind is Json and the format is JSON: one word, said once");
        ValueRow(Render(rig, text)).Should().Be("Text, 11 B");
        KafkaMatchView.ValueSummary(json).Should().Be("JSON, 7 B");
    }

    [Fact]
    public async Task The_value_row_names_the_kind_and_the_format_when_they_differ()
    {
        await using KafkaSearchRig rig = new();
        rig.Topic("orders");
        rig.Produce(
            "orders", 0, 1, "k1", """{"a":1}""",
            ("ce_specversion", "1.0"), ("ce_type", "order.placed"), ("ce_source", "/orders"), ("ce_id", "e-1"));

        KafkaMatch match = await ReadAsync(rig, "orders", 0);

        match.ValueFormat.Should().NotBe(match.ValueKind.ToString(), "a CloudEvents value's format says more than its kind");
        ValueRow(Render(rig, match)).Should().Be(match.ValueKind + ", " + match.ValueFormat + ", 7 B");
    }

    [Fact]
    public async Task An_empty_value_reads_empty_and_its_size()
    {
        await using KafkaSearchRig rig = new();
        rig.Topic("orders");
        rig.Produce("orders", 0, 1, "k1", string.Empty);

        KafkaMatch empty = await ReadAsync(rig, "orders", 0);

        empty.ValueKind.Should().Be(DataStudio.Kafka.Core.Decoding.KafkaValueKind.Empty);
        ValueRow(Render(rig, empty)).Should().Be("Empty, 0 B", "the format only repeats the kind and its zero length");
    }

    [Fact]
    public async Task A_cloud_event_with_no_data_reads_its_kind_its_format_and_its_envelopes_size()
    {
        await using KafkaSearchRig rig = new(payloads: true);
        rig.Topic("orders");
        rig.Produce("orders", 0, 1, "k1", """{"specversion":"1.0","type":"order.placed","source":"/orders","id":"e-1"}""", ("content-type", "application/cloudevents+json"));

        KafkaMatch noData = await ReadAsync(rig, "orders", 0);

        noData.ValueKind.Should().Be(DataStudio.Kafka.Core.Decoding.KafkaValueKind.Empty);
        noData.ValueLength.Should().BeGreaterThan(0, "the length is the envelope's, not zero");
        string row = ValueRow(Render(rig, noData));
        row.Should().Be("Empty, CloudEvents (structured), no data, " + noData.ValueLength + " B", "the format says more than the kind, so both are said, as before the Empty special case");
        KafkaMatchView.ValueSummary(noData).Should().Be(row);
    }

    [Fact]
    public async Task A_schema_registry_value_reads_by_the_name_a_person_uses_and_never_by_the_enum_identifier()
    {
        await using KafkaSearchRig rig = new();
        rig.Topic("orders");

        // A zero byte, a schema id (7) and a payload: the Confluent wire format.
        rig.Cluster.Produce("orders", 0, Encoding.UTF8.GetBytes("k1"), [0, 0, 0, 0, 7, 1, 2, 3], [], KafkaSearchRig.T0.ToUnixTimeMilliseconds() + 1000);

        KafkaMatch framed = await ReadAsync(rig, "orders", 0);

        framed.ValueKind.Should().Be(DataStudio.Kafka.Core.Decoding.KafkaValueKind.ConfluentWireFormat);
        string row = ValueRow(Render(rig, framed));
        row.Should().Be("Confluent wire format, schema id 7, 8 B", "the kind's name is the format's first words: said once, and the schema id is not a value");
        row.Should().NotContain("ConfluentWireFormat");
        KafkaMatchView.ValueSummary(framed).Should().Be(row);
    }

    [Fact]
    public async Task A_null_key_reads_null_and_a_tombstone_reads_tombstone()
    {
        await using KafkaSearchRig rig = new();
        rig.Topic("orders");
        rig.Produce("orders", 0, 1, null, null);

        IRenderedComponent<DataStudio.Kafka.Components.Shared.KafkaRecordDetail> detail = Render(rig, await ReadAsync(rig, "orders", 0));

        detail.Find("span.ms-k-null").TextContent.Should().Be("null");
        detail.Find(".ms-k-tombstone").TextContent.Should().Be("tombstone");
    }

    [Fact]
    public async Task Omitted_headers_are_counted()
    {
        await using KafkaSearchRig rig = new();
        rig.Topic("orders");
        rig.Produce("orders", 0, 1, "k", "v", [.. Enumerable.Range(0, 70).Select(static i => ("h" + i, (string?) "x"))]);

        IRenderedComponent<DataStudio.Kafka.Components.Shared.KafkaRecordDetail> detail = Render(rig, await ReadAsync(rig, "orders", 0));

        detail.Markup.Should().Contain("6 more headers were not kept.");
        detail.FindAll("table[aria-label='Headers'] tbody tr, [aria-label='Headers'] tbody tr").Should().HaveCount(64);
    }

    [Fact]
    public async Task Copy_as_key_is_absent_for_a_redacted_or_cut_key()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Topic("masked", t => t.Redact(r => r.Key())));
        rig.Topic("masked");
        rig.Topic("plain");
        rig.Topic("long");
        rig.Produce("masked", 0, 1, "k-secret", "v");
        rig.Produce("plain", 0, 1, "order-42", "v");
        rig.Produce("long", 0, 1, new string('k', 2_000), "v");

        KafkaMatch masked = await ReadAsync(rig, "masked", 0);
        KafkaMatch plain = await ReadAsync(rig, "plain", 0);
        KafkaMatch cut = await ReadAsync(rig, "long", 0);

        KafkaMatchView.KeyPredicate(masked).Should().BeNull();
        KafkaMatchView.KeyPredicate(cut).Should().BeNull("a cut key would copy a different value");
        cut.Key.Truncated.Should().BeTrue();
        KafkaMatchView.KeyPredicate(plain).Should().Be("key = 'order-42'");
        PredicateParser.Parse(KafkaMatchView.KeyPredicate(plain)).IsValid.Should().BeTrue("a copied predicate parses");

        Render(rig, masked).Markup.Should().NotContain("Predicate for this key");
        IRenderedComponent<DataStudio.Kafka.Components.Shared.KafkaRecordDetail> menu = Render(rig, plain);
        menu.Markup.Should().Contain("Predicate for this key");
    }

    [Fact]
    public async Task A_key_longer_than_a_search_literal_is_refused_with_its_reason()
    {
        await using KafkaSearchRig rig = new();
        rig.Topic("long");
        rig.Produce("long", 0, 1, new string('k', 1_001), "v");

        KafkaMatch match = await ReadAsync(rig, "long", 0);

        match.Key.Truncated.Should().BeFalse("the match keeps up to 1 KB of key");
        KafkaMatchView.KeyPredicate(match).Should().BeNull();
        KafkaMatchView.KeyTooLongForPredicate(match).Should().BeTrue();
        AssertNoteBesideCopyAs(Render(rig, match));
    }

    [Fact]
    public async Task A_correlation_header_longer_than_a_search_literal_is_refused_with_its_reason()
    {
        await using KafkaSearchRig rig = new();
        rig.Topic("orders");
        rig.Produce("orders", 0, 1, "k", "v", ("correlation-id", new string('c', 1_001)));

        KafkaMatch match = await ReadAsync(rig, "orders", 0);

        KafkaMatchView.Chips(match).Should().BeEmpty("no chip would be a search the parser reads");
        KafkaMatchView.HasLiteralTooLong(match).Should().BeTrue();
        AssertNoteBesideCopyAs(Render(rig, match));
    }

    [Fact]
    public async Task The_kcat_line_has_no_credential()
    {
        await using KafkaSearchRig rig = new(engine: o => o.AddCluster(
            "secured",
            new ClientConfig
            {
                BootstrapServers = "broker-1.example:9093,broker-2.example:9093",
                SecurityProtocol = SecurityProtocol.SaslSsl,
                SaslMechanism = SaslMechanism.Plain,
                SaslUsername = "svc-orders",
                SaslPassword = Secret,
            }));

        KafkaClusterSettingsView view = rig.Engine.Provider.GetRequiredService<IKafkaClusterSettingsReader>()
            .Read(rig.Engine.Provider.GetRequiredService<KafkaClusterRegistry>().Get("secured"));

        string command = KafkaMatchView.Kcat("orders.v1", 3, 1200, view);

        command.Should().StartWith("kcat -C -b 'broker-1.example:9093,broker-2.example:9093' -t 'orders.v1' -p 3 -o 1200 -c 1 -J");
        command.Should().Contain("-X security.protocol=").And.Contain("-X sasl.mechanism=");
        command.Should().NotContain(Secret).And.NotContain("svc-orders");
        command.Should().EndWith(KafkaText.KcatCredentialsHint);
    }

    [Fact]
    public void Without_settings_the_bootstrap_is_a_variable_and_a_quote_is_escaped()
    {
        KafkaMatchView.Kcat("o'rders", 0, 5, null).Should().Contain("-b \"$BOOTSTRAP\"").And.Contain("-t 'o'\\''rders'");
    }

    [Fact]
    public async Task Chips_skip_redacted_fields()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Topic("orders", t => t.Redact(r => r.Header("tenant-id"))));
        rig.Topic("orders");
        rig.Produce(
            "orders",
            0,
            1,
            "k",
            "v",
            ("Correlation-Id", "0123456789012345678901234567890123456789"),
            ("tenant-id", Secret),
            ("saga-id", null));

        KafkaMatch match = await ReadAsync(rig, "orders", 0);
        IReadOnlyList<KafkaChip> chips = KafkaMatchView.Chips(match);

        chips.Should().ContainSingle("a masked header and a null one never become a chip");
        KafkaChip chip = chips[0];
        chip.Display.Should().Be("Correlation-Id 012345678901234567890123…");
        chip.Value.Should().Be("0123456789012345678901234567890123456789", "the whole value is the chip's title");
        chip.Predicate.Should().Be("header.Correlation-Id = '0123456789012345678901234567890123456789'");
        PredicateParser.Parse(chip.Predicate).IsValid.Should().BeTrue();
        chips.Select(static x => x.Predicate).Should().NotContain(static x => x.Contains(Secret, StringComparison.Ordinal));
    }

    private const string TraceParent = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";

    [Theory]
    [InlineData("traceparent")]
    [InlineData("ce_traceparent")]
    [InlineData("parent-id")]
    [InlineData("Traceparent")]
    public async Task The_trace_chip_names_the_header_it_came_from_and_finds_the_record(string header)
    {
        await using KafkaSearchRig rig = new();
        rig.Topic("orders");
        rig.Produce("orders", 0, 1, "k0", "v", ("correlation-id", "c-0"));
        rig.Produce("orders", 0, 2, "k1", "v", (header, TraceParent));
        rig.Produce("orders", 0, 3, "k2", "v", ("traceparent", "00-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa-00f067aa0ba902b7-01"));

        KafkaMatch match = await ReadAsync(rig, "orders", 1);
        KafkaChip trace = KafkaMatchView.Chips(match).Should().ContainSingle(static x => x.Name == "trace").Subject;

        trace.Predicate.Should().Be($"header.{header} ^= '00-4bf92f3577b34da6a3ce929d0e0e4736'");
        PredicateParser.Parse(trace.Predicate).IsValid.Should().BeTrue();

        // The chip's own search, run on the broker, finds the record it came from - and not the other trace.
        KafkaSearchService search = rig.Search();
        KafkaSearchPlanResult.Planned plan = (KafkaSearchPlanResult.Planned) await search.PlanAsync(rig.Input(["orders"], trace.Predicate), Ct);
        plan.Value.Plan.IsValid.Should().BeTrue();
        await using KafkaSearchRun run = ((KafkaSearchStartResult.Running) await search.StartAsync(plan.Value, confirmed: true, Ct)).Run;
        (_, List<KafkaMatch> found) = await KafkaSearchRig.DrainAsync(run);

        found.Should().ContainSingle().Which.Offset.Should().Be(1);
    }

    [Fact]
    public async Task A_trace_whose_header_was_not_kept_has_no_chip()
    {
        await using KafkaSearchRig rig = new();
        rig.Topic("orders");

        // 64 headers are kept; the engine reads the trace from all of them, but the traceparent is the 70th.
        rig.Produce("orders", 0, 1, "k", "v", [.. Enumerable.Range(0, 69).Select(static i => ("h" + i, (string?) "x")), ("traceparent", (string?) TraceParent)]);

        KafkaMatch match = await ReadAsync(rig, "orders", 0);

        match.Trace.Should().NotBeNull();
        match.Headers.Should().NotContain(static x => x.Name == "traceparent");
        KafkaMatchView.Chips(match).Should().NotContain(static x => x.Name == "trace", "a chip for a header that is not there would find nothing");
    }

    [Fact]
    public async Task A_binary_header_is_not_a_chip()
    {
        await using KafkaSearchRig rig = new();
        rig.Topic("orders");
        rig.Cluster.Produce("orders", 0, Encoding.UTF8.GetBytes("k"), Encoding.UTF8.GetBytes("v"), [new DataStudio.Kafka.Core.Wire.WireHeader("correlation-id", [0xFF, 0xFE, 0x01])], KafkaSearchRig.T0.ToUnixTimeMilliseconds());

        KafkaMatch match = await ReadAsync(rig, "orders", 0);

        KafkaMatchView.Chips(match).Should().BeEmpty("a hex rendering of bytes is not a literal that finds them");
    }
}
