using System.Globalization;

namespace DataStudio.Kafka.Core;

internal static partial class KafkaEngineText
{
    /// <summary>How a value in the Confluent wire format reads in a match.</summary>
    /// <param name="schemaId">The schema id.</param>
    public static string WireFormatSchemaId(int schemaId) => string.Create(CultureInfo.InvariantCulture, $"Confluent wire format, schema id {schemaId}");
}
