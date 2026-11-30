using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Dekaf.Wire;

using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.Logging;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>Dekaf's client lines have an event of their own (D49: one template per event), at Debug and with the properties 9656 has, and the template names Dekaf and not librdkafka.</summary>
public class DekafClientLoggersTests
{
    [Fact]
    public void A_dekaf_line_is_event_9682_at_debug_and_says_dekaf_and_never_librdkafka()
    {
        CapturingLoggerProvider logs = new();
        using ILoggerFactory host = logs.CreateFactory();
        DekafClientLoggers loggers = new(new KafkaEngineLoggers(host));

        loggers.For("main", "scan").CreateLogger("Dekaf.Consumer.KafkaConsumer").LogInformation("assigned two partitions");

        CapturedLogEntry entry = logs.Entries.Should().ContainSingle().Subject;
        entry.EventId.Id.Should().Be(9682);
        entry.Level.Should().Be(LogLevel.Debug);
        entry.Message.Should().Be("Dekaf (main, scan) Dekaf.Consumer.KafkaConsumer: assigned two partitions");
        entry.Message.Should().NotContain("librdkafka");
    }

    [Fact]
    public void The_workstation_gc_warning_is_still_dropped()
    {
        CapturingLoggerProvider logs = new();
        using ILoggerFactory host = logs.CreateFactory();

        new DekafClientLoggers(new KafkaEngineLoggers(host)).For("main", "scan").CreateLogger("Dekaf.Consumer").LogWarning("The process uses Workstation GC");

        logs.Entries.Should().BeEmpty();
    }
}
