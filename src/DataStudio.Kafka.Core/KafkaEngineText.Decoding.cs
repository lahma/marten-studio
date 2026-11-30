using System.Globalization;

namespace DataStudio.Kafka.Core;

internal static partial class KafkaEngineText
{
    /// <summary>
    /// The kind of a value in the Confluent wire format, as the pages say it. The module compares a value's format against it to say the kind once, so the module reads this member and spells it
    /// nowhere.
    /// </summary>
    public const string WireFormat = "Confluent wire format";

    /// <summary>How a value in the Confluent wire format reads in a match.</summary>
    /// <param name="schemaId">The schema id.</param>
    public static string WireFormatSchemaId(int schemaId) => string.Create(CultureInfo.InvariantCulture, $"{WireFormat}, schema id {schemaId}");

    /// <summary>The name of a key format the host did not declare, as the record page shows it.</summary>
    /// <param name="format">The key format's name.</param>
    public static string KeyFormatAssumed(string format) => format + " (assumed)";

    /// <summary>The format of a value that is null.</summary>
    public const string ValueFormatTombstone = "Tombstone";

    /// <summary>The format of a value of no bytes.</summary>
    public const string ValueFormatEmpty = "Empty (0 bytes)";

    /// <summary>The format of a value that is JSON.</summary>
    public const string ValueFormatJson = "JSON";

    /// <summary>The format of a value that is text.</summary>
    public const string ValueFormatText = "Text";

    /// <summary>The format of a value that is neither, shown in hex.</summary>
    public const string ValueFormatBinary = "Binary";

    /// <summary>The format of a CloudEvent in structured mode.</summary>
    public const string ValueFormatCloudEventStructured = "CloudEvents (structured)";

    /// <summary>The format of a CloudEvent in structured mode with no data.</summary>
    public const string ValueFormatCloudEventNoData = "CloudEvents (structured), no data";

    /// <summary>The format of a CloudEvent in binary mode: its data's own format follows.</summary>
    /// <param name="dataFormat">The data's format.</param>
    public static string ValueFormatCloudEventBinary(string dataFormat) => "CloudEvents (binary), " + dataFormat;

    /// <summary>The format of a CloudEvent in structured mode, naming what of it was read.</summary>
    /// <param name="what">What was read: one of the <c>CloudEventData…</c> members.</param>
    public static string ValueFormatCloudEventStructuredOf(string what) => "CloudEvents (structured), " + what;

    /// <summary>What of a structured CloudEvent was read: its data, as text.</summary>
    public const string CloudEventDataAsText = "data as text";

    /// <summary>What of a structured CloudEvent was read: its data, as JSON.</summary>
    public const string CloudEventDataAsJson = "data as JSON";

    /// <summary>What of a structured CloudEvent was read: its <c>data_base64</c>.</summary>
    public const string CloudEventBase64 = "data_base64";

    /// <summary>What of a structured CloudEvent was read: its <c>data_base64</c>, as JSON.</summary>
    public const string CloudEventBase64AsJson = "data_base64 as JSON";

    /// <summary>What of a structured CloudEvent was read: its <c>data_base64</c>, as text.</summary>
    public const string CloudEventBase64AsText = "data_base64 as text";

    /// <summary>What of a structured CloudEvent was read: its <c>data_base64</c>, as binary.</summary>
    public const string CloudEventBase64AsBinary = "data_base64 as binary";
}
