namespace DataStudio.Kafka.Core;

internal static partial class KafkaEngineText
{
    /// <summary>The detail of a member place whose group could not be read (<c>KafkaMemberPlace.Detail</c>, which a host reads in its health-check data).</summary>
    /// <param name="groupId">The consumer group.</param>
    /// <param name="problem">What the engine says of the error (<c>KafkaAccessText</c>).</param>
    public static string MemberGroupNotRead(string groupId, string problem) => $"consumer group {groupId} could not be read: {problem}";

    /// <summary>The detail of a member place that is not a member of the group.</summary>
    /// <param name="groupId">The consumer group.</param>
    /// <param name="state">The group's state, as the broker says it.</param>
    /// <param name="members">How many members the group has.</param>
    public static string MemberNotAMember(string groupId, string state, int members) => $"not a member of consumer group {groupId} ({state}, {members} member(s))";

    /// <summary>The detail of a member place that is taking partitions over.</summary>
    /// <param name="partitions">How many partitions the broker has in mind for the member.</param>
    /// <param name="groupId">The consumer group.</param>
    public static string MemberTakingOver(int partitions, string groupId) => $"taking over {partitions} partition(s) in consumer group {groupId}";

    /// <summary>The detail of a member place that has records waiting.</summary>
    /// <param name="waiting">How many records are waiting.</param>
    /// <param name="partitions">How many partitions the member owns.</param>
    /// <param name="groupId">The consumer group.</param>
    public static string MemberBehind(long waiting, int partitions, string groupId) => $"{waiting} record(s) waiting on its {partitions} partition(s) in consumer group {groupId}";

    /// <summary>The detail of a member place whose partition's offsets could not be read.</summary>
    /// <param name="topic">The topic.</param>
    /// <param name="partition">The partition.</param>
    /// <param name="problem">What the engine says of the error (<c>KafkaAccessText</c>).</param>
    public static string MemberOffsetsNotRead(string topic, int partition, string problem) => $"the offsets of {topic} partition {partition} could not be read: {problem}";

    /// <summary>The detail of a member place whose partition's end offset is not known.</summary>
    /// <param name="topic">The topic.</param>
    /// <param name="partition">The partition.</param>
    public static string MemberEndOffsetUnknown(string topic, int partition) => $"the end offset of {topic} partition {partition} is not known";

    /// <summary>The detail of a member place whose partition has no first offset and no commit.</summary>
    /// <param name="topic">The topic.</param>
    /// <param name="partition">The partition.</param>
    public static string MemberFirstOffsetUnknown(string topic, int partition) =>
        $"the first offset of {topic} partition {partition} is not known, and the group has committed none";
}
