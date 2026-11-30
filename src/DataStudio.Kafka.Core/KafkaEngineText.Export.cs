using System.Globalization;

using DataStudio.Kafka.Core.Scanning;

namespace DataStudio.Kafka.Core;

internal static partial class KafkaEngineText
{
    /// <summary>What a value that has no text to save says (D-M5 2.3).</summary>
    public const string NoValueText = "This value has no text to save";

    /// <summary>The refusal of a value export of more than one record.</summary>
    public const string ValueFromOneRecord = "A value is saved from one record.";

    /// <summary>The refusal of a value over the export limit, by the setting a host would raise.</summary>
    /// <param name="length">The value's length in bytes.</param>
    /// <param name="maxBytes">The most bytes a file may hold.</param>
    public static string ValueTooLarge(long length, long maxBytes) => string.Create(
        CultureInfo.InvariantCulture,
        $"This value is {KafkaRecordRead.Bytes(length)}, more than KafkaOptions.Limits.MaxExportBytes ({KafkaRecordRead.Bytes(maxBytes)})");
}
