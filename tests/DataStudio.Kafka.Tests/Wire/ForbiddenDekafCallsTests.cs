using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;

using Dekaf.Admin;
using Dekaf.Consumer;

using DataStudio.Kafka.Dekaf;

using DekafConsumerBuilder = Dekaf.ConsumerBuilder<byte[], byte[]>;
using DekafKafka = Dekaf.Kafka;
using DekafTopicPartition = Dekaf.TopicPartition;
using DekafTopicPartitionOffset = Dekaf.TopicPartitionOffset;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// AGENTS.md hard rule 17 at the IL, the Dekaf twin of <c>ForbiddenConfluentCallsTests</c>: DataStudio.Kafka.Dekaf never calls an API of Dekaf that creates, alters, deletes, commits,
/// subscribes, stores an offset, seeks, produces, begins a transaction, joins or names a group, adds an interceptor, sends a single-topic metadata request
/// (<c>DescribeTopicsAsync</c> creates the topic under Dekaf's defaults, SPIKE-310 Q1) or assigns without explicit offsets. Dekaf's <c>IAdminClient</c> carries its mutating calls on the same
/// interface as its reads, so this is the fence that keeps the facade a facade. The compiled methods are read (<c>GetMethodBody()</c>, then <c>Module.ResolveMethod</c> on each <c>call</c>,
/// <c>callvirt</c>, <c>newobj</c>, <c>ldftn</c> and <c>ldvirtftn</c> token, and <c>Module.ResolveMember</c> on each <c>ldtoken</c>), so a call in a lambda, a closure or an async state machine is
/// found, and so is a method group converted to a delegate; a comment that mentions a call is not. A token that cannot be resolved fails the test. The reflection entry points that could reach
/// a method by a name this scan never sees are closed by <c>Kafka_Dekaf_calls_no_reflection_entry_point</c>.
/// </summary>
public class ForbiddenDekafCallsTests
{
    /// <summary>Every name that writes, joins, seeks or lists groups, by the name of the member on any Dekaf type.</summary>
    private static readonly Regex ForbiddenNames = new(
        "^(Delete|Alter|IncrementalAlter|Elect|Remove|Update|Abort|Fence|Unregister|Expire|Renew|Commit|Store|Produce|Send|Subscribe|Unsubscribe|Seek|InitTransactions|BeginTransaction"
        + "|CreateTopics|CreatePartitions|CreateAcls|CreateDelegationToken|CreateProducer|CreateTransactional|AddRaftVoter|AddInterceptor|AddOffsets"
        + "|DescribeTopicsAsync|ListConsumerGroups|ListGroups|GetCommitted|WithGroup|WithOffsetCommit|WithEnableAutoCommit|WithInterceptor|WithAutoCommit|Unassign|Assign$)",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Dictionary<short, OpCode> OpCodesByValue = BuildOpCodes();

    [Fact]
    public void Kafka_Dekaf_calls_no_forbidden_dekaf_api()
    {
        List<string> found = [.. Offenders(typeof(DekafDriver).Assembly.GetTypes())];

        found.Should().BeEmpty("hard rule 17: a read never writes. Found: " + string.Join("; ", found));
    }

    /// <summary>
    /// Every Dekaf method or constructor the driver calls, by <c>Type.Member</c>, property accessors apart: a call to anything else fails <c>Kafka_Dekaf_calls_only_the_dekaf_members_it_uses_today</c>, so
    /// a new member (<c>ForceTerminateTransactionAsync</c>, <c>RegisterMetricForSubscription</c>, a mutating admin call, a builder option that changes what a client does) is a decision a reviewer
    /// sees in this list, and not a name a pattern had to think of. D37's overrides are what these calls are: the reads the wire makes and the builder settings of the consumer.
    /// </summary>
    private static readonly string[] AllowedDekafMembers =
    [
        "AdminClient.DescribeConfigsAsync",
        "AdminClient.DescribeConsumerGroupsAsync",
        "AdminClient.DescribeTopicPartitionsAsync",
        "AdminClient.DisposeAsync",
        "AdminClient.ListConsumerGroupOffsetsAsync",
        "AdminClient.ListOffsetsAsync",
        "ClusterMetadata.GetBrokers",
        "ClusterMetadata.GetPartitionLeader",
        "ClusterMetadata.GetTopics",
        "CompressionCodecRegistry.IsSupported",
        "ConfigResource.Topic",
        "ConnectionPool.DisposeAsync",
        "ConsumeRawBatch.GetEnumerator",
        "ConsumeRawBatch.TryGetNextOffset",
        "ConsumerBuilder`2.BuildAsync",
        "ConsumerBuilder`2.UseTls",
        "ConsumerBuilder`2.WithAllowAutoCreateTopics",
        "ConsumerBuilder`2.WithAutoOffsetReset",
        "ConsumerBuilder`2.WithBootstrapResolveTimeout",
        "ConsumerBuilder`2.WithBootstrapServers",
        "ConsumerBuilder`2.WithClientId",
        "ConsumerBuilder`2.WithDefaultApiTimeout",
        "ConsumerBuilder`2.WithFetchMaxBytes",
        "ConsumerBuilder`2.WithIsolationLevel",
        "ConsumerBuilder`2.WithLoggerFactory",
        "ConsumerBuilder`2.WithMaxPartitionFetchBytes",
        "ConsumerBuilder`2.WithPartitionEof",
        "ConsumerBuilder`2.WithQueuedMaxMessagesKbytes",
        "ConsumerBuilder`2.WithSaslPlain",
        "ConsumerBuilder`2.WithSaslScramSha256",
        "ConsumerBuilder`2.WithSaslScramSha512",
        "Enumerator.MoveNext",
        "IConsumerPartitions.IncrementalAssign",
        "IConsumerPartitions.IncrementalUnassign",
        "IConsumerPartitions.Pause",
        "IConsumerPartitions.Resume",
        "IConsumerPositions.GetPosition",
        "IKafkaConsumer`2.CloseAsync",
        "IKafkaConsumer`2.ConsumeRawBatchAsync",
        "Kafka.CreateConsumer",
        "Lz4CompressionExtensions.AddLz4",
        "MetadataManager.DisposeAsync",
        "MetadataManager.InitializeAsync",
        "MetadataManager.RefreshMetadataAsync",
        "SnappyCompressionExtensions.AddSnappy",
        "ZstdCompressionExtensions.AddZstd",
    ];

    [Fact]
    public void Kafka_Dekaf_calls_only_the_dekaf_members_it_uses_today()
    {
        string[] used = [.. CalledDekafMethods(typeof(DekafDriver).Assembly.GetTypes()).Where(static x => !x.IsSpecialName).Select(Member).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        used.Except(AllowedDekafMembers, StringComparer.Ordinal).Should().BeEmpty(
            "hard rule 17: the driver names only the Dekaf members this list names. Add a member here only after reading what it sends.");
        AllowedDekafMembers.Except(used, StringComparer.Ordinal).Should().BeEmpty("a member nobody calls is taken off the list");
    }

    [Fact]
    public void The_allow_list_catches_a_member_that_is_not_on_it()
    {
        // Anti-vacuity: the fixture's calls are on no list, and the scan names every one of them.
        string[] used = [.. CalledDekafMethods(WithNested(typeof(Fixture))).Where(static x => !x.IsSpecialName).Select(Member).Distinct(StringComparer.Ordinal)];

        used.Except(AllowedDekafMembers, StringComparer.Ordinal).Should().Contain(static x => x.EndsWith(".DeleteConsumerGroupsAsync", StringComparison.Ordinal))
            .And.Contain(static x => x.EndsWith(".ForceTerminateTransactionAsync", StringComparison.Ordinal))
            .And.Contain(static x => x.EndsWith(".RegisterMetricForSubscription", StringComparison.Ordinal));
    }

    [Fact]
    public void No_method_token_of_Kafka_Dekaf_goes_unresolved()
    {
        List<string> unresolved = [];

        _ = CalledMethodsOf(typeof(DekafDriver).Assembly.GetTypes(), unresolved).ToList();

        unresolved.Should().BeEmpty("a token the scan could not resolve is a call it did not see");
    }

    [Fact]
    public void Kafka_Dekaf_calls_no_reflection_entry_point()
    {
        List<string> found = [.. ReflectionOffenders(typeof(DekafDriver).Assembly.GetTypes())];

        found.Should().BeEmpty("a forbidden Dekaf method could be reached through reflection, which the scan above cannot see. Found: " + string.Join("; ", found));
    }

    [Fact]
    public void The_scan_reads_the_methods_it_is_meant_to_read()
    {
        // Anti-vacuity: the scan sees at least the Dekaf calls the driver really makes.
        List<string> calls = [.. CalledDekafMethods(typeof(DekafDriver).Assembly.GetTypes()).Select(Format)];

        calls.Should().Contain(static x => x.Contains("ListOffsetsAsync", StringComparison.Ordinal));
        calls.Should().Contain(static x => x.Contains("DescribeTopicPartitionsAsync", StringComparison.Ordinal));
        calls.Should().Contain(static x => x.Contains("DescribeConfigsAsync", StringComparison.Ordinal));
        calls.Should().Contain(static x => x.Contains("DescribeConsumerGroupsAsync", StringComparison.Ordinal));
        calls.Should().Contain(static x => x.Contains("ListConsumerGroupOffsetsAsync", StringComparison.Ordinal));
        calls.Should().Contain(static x => x.Contains("RefreshMetadataAsync", StringComparison.Ordinal), "the fresh metadata of D38");
    }

    [Fact]
    public void The_scan_finds_each_kind_of_forbidden_call_in_a_fixture()
    {
        List<string> found = [.. Offenders(WithNested(typeof(Fixture)))];

        foreach (string expected in new[]
        {
            "DeleteConsumerGroupsAsync", "DescribeTopicsAsync", "Assign(", "Seek(", "CommitAsync", "CreateProducer", "WithGroupId", "StoreOffset", "CreateTopicsAsync", "AlterConsumerGroupOffsetsAsync",
        })
        {
            found.Should().Contain(x => x.Contains(expected, StringComparison.Ordinal), "the fixture calls " + expected);
        }

        found.Should().NotContain(static x => x.Contains("IncrementalAssign", StringComparison.Ordinal), "an assign with explicit offsets is the one the reader makes");
        found.Should().NotContain(static x => x.Contains("ListOffsetsAsync", StringComparison.Ordinal), "a read is not forbidden");
    }

    [Fact]
    public void A_method_group_alone_is_found()
    {
        // Only the delegate conversion reaches CommitAsync here: the fixture never calls it.
        List<string> found = [.. Offenders([typeof(MethodGroupFixture)])];

        found.Should().Contain(static x => x.Contains("CommitAsync", StringComparison.Ordinal));
    }

    [Fact]
    public void A_method_named_only_by_an_expression_tree_is_found()
    {
        List<string> found = [.. Offenders([typeof(ExpressionFixture)])];

        found.Should().Contain(static x => x.Contains("CommitAsync", StringComparison.Ordinal));
    }

    /// <summary>A type and every type nested in it: an async method's body is in its state machine.</summary>
    private static IEnumerable<Type> WithNested(Type type) =>
        new[] { type }.Concat(type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SelectMany(WithNested));

    private static IEnumerable<string> Offenders(IEnumerable<Type> types)
    {
        foreach (MethodBase call in CalledDekafMethods(types))
        {
            if (IsForbidden(call))
            {
                yield return Format(call);
            }
        }
    }

    private static bool IsForbidden(MethodBase call)
    {
        string name = call.IsConstructor ? ".ctor" : call.Name;
        string type = call.DeclaringType!.Name;

        // A producer, a producer builder, or a transaction, by the type; and a name that writes, joins or seeks, by the member.
        if (type.Contains("Producer", StringComparison.Ordinal) || type.Contains("Transaction", StringComparison.Ordinal) || ForbiddenNames.IsMatch(name))
        {
            return true;
        }

        // An assign without explicit offsets would let Dekaf fetch the committed ones, which needs a group (and there is none): only IncrementalAssign(offsets) is made.
        return name == "IncrementalAssign" && !call.GetParameters().Any(static x => IsOffsets(x.ParameterType));
    }

    private static bool IsOffsets(Type type) =>
        type == typeof(DekafTopicPartitionOffset)
        || (type.IsGenericType && type.GetGenericArguments().Any(static x => x == typeof(DekafTopicPartitionOffset)));

    /// <summary>Every method or constructor of Dekaf a type's methods call, take a delegate to, or name with <c>ldtoken</c>.</summary>
    private static IEnumerable<MethodBase> CalledDekafMethods(IEnumerable<Type> types) =>
        CalledMethodsOf(types, []).Where(static x => x.DeclaringType?.Assembly.GetName().Name?.StartsWith("Dekaf", StringComparison.Ordinal) == true);

    private static IEnumerable<MethodBase> CalledMethodsOf(IEnumerable<Type> types, List<string> unresolved)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (Type type in types)
        {
            foreach (MethodBase method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                foreach (MethodBase called in CalledMethods(method, unresolved))
                {
                    yield return called;
                }
            }
        }
    }

    private static IEnumerable<string> ReflectionOffenders(IEnumerable<Type> types)
    {
        foreach (MethodBase call in CalledMethodsOf(types, []))
        {
            Type declaring = call.DeclaringType!;
            string name = call.Name;
            bool isReflection =
                (name == "Invoke" && typeof(MethodBase).IsAssignableFrom(declaring))
                || (name == "DynamicInvoke" && typeof(Delegate).IsAssignableFrom(declaring))
                || (name == "CreateDelegate" && (typeof(Delegate).IsAssignableFrom(declaring) || typeof(MethodInfo).IsAssignableFrom(declaring)))
                || (name == "InvokeMember" && typeof(Type).IsAssignableFrom(declaring))
                || (name is "GetMethod" or "GetMethods" && typeof(Type).IsAssignableFrom(declaring))
                || (name == "Compile" && typeof(System.Linq.Expressions.LambdaExpression).IsAssignableFrom(declaring))
                || (name == "CreateInstance" && declaring == typeof(Activator));

            if (isReflection)
            {
                yield return declaring.Name + "." + name + " (" + Format(call) + ")";
            }
        }
    }

    private static string Member(MethodBase method) => method.DeclaringType!.Name + "." + (method.IsConstructor ? "ctor" : method.Name);

    private static string Format(MethodBase method) =>
        method.DeclaringType!.Name + "." + (method.IsConstructor ? "ctor" : method.Name) + "(" + string.Join(", ", method.GetParameters().Select(static x => Name(x.ParameterType))) + ")";

    private static string Name(Type type) =>
        type.IsGenericType ? type.Name + "<" + string.Join(", ", type.GetGenericArguments().Select(Name)) + ">" : type.Name;

    internal static IEnumerable<MethodBase> CalledMethods(MethodBase method, List<string> unresolved)
    {
        byte[]? il = method.GetMethodBody()?.GetILAsByteArray();

        if (il is null)
        {
            yield break;
        }

        Type[]? typeArguments = method.DeclaringType is { IsGenericType: true } ? method.DeclaringType.GetGenericArguments() : null;
        Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        int position = 0;

        while (position < il.Length)
        {
            OpCode opCode = il[position] == 0xFE
                ? OpCodesByValue[(short) (0xFE00 | il[position + 1])]
                : OpCodesByValue[il[position]];
            position += opCode.Size;

            int operandSize = opCode.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
                _ => 4,
            };

            bool isCall = opCode == OpCodes.Call || opCode == OpCodes.Callvirt || opCode == OpCodes.Newobj || opCode == OpCodes.Ldftn || opCode == OpCodes.Ldvirtftn;

            if (isCall || opCode == OpCodes.Ldtoken)
            {
                MethodBase? resolved = null;
                int token = BitConverter.ToInt32(il, position);

                try
                {
                    resolved = isCall
                        ? method.Module.ResolveMethod(token, typeArguments, methodArguments)
                        : method.Module.ResolveMember(token, typeArguments, methodArguments) as MethodBase;
                }
                catch (ArgumentException)
                {
                    unresolved.Add(method.DeclaringType?.FullName + "." + method.Name + " token 0x" + token.ToString("X8", System.Globalization.CultureInfo.InvariantCulture));
                }

                if (resolved is not null)
                {
                    yield return resolved;
                }
            }

            position += operandSize;
        }
    }

    private static Dictionary<short, OpCode> BuildOpCodes()
    {
        Dictionary<short, OpCode> result = [];

        foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is OpCode opCode)
            {
                result[opCode.Value] = opCode;
            }
        }

        return result;
    }

    /// <summary>What the scan has to find. Never called.</summary>
    private static class Fixture
    {
        public static async Task Calls(IAdminClient admin, IKafkaConsumer<byte[], byte[]> consumer, DekafConsumerBuilder builder, DekafTopicPartition partition)
        {
            await admin.DeleteConsumerGroupsAsync([]);
            await admin.DescribeTopicsAsync([]);
            await admin.CreateTopicsAsync([]);
            await admin.AlterConsumerGroupOffsetsAsync("g", []);
            await ((AdminClient) admin).ForceTerminateTransactionAsync("t");
            _ = builder.RegisterMetricForSubscription(default!);
            consumer.Partitions.Assign(partition);
            consumer.Positions.Seek(new DekafTopicPartitionOffset("t", 0, 0));
            await consumer.CommitAsync();
            consumer.StoreOffset(new DekafTopicPartitionOffset("t", 0, 0));
            _ = DekafKafka.CreateProducer<byte[], byte[]>();
            _ = builder.WithGroupId("g");

            // Allowed: the one assign the reader makes, and a read.
            consumer.Partitions.IncrementalAssign([new DekafTopicPartitionOffset("t", 0, 0)]);
            await admin.ListOffsetsAsync([]);
        }
    }

    /// <summary>A delegate to a forbidden method with no direct call to it. Never called.</summary>
    private static class MethodGroupFixture
    {
        public static Func<ValueTask> Group(IKafkaConsumer<byte[], byte[]> consumer)
        {
            Func<CancellationToken, ValueTask> commit = consumer.CommitAsync;
            return () => commit(CancellationToken.None);
        }
    }

    /// <summary>A method named only by an expression tree, which loads its handle with ldtoken and never calls it. Never called.</summary>
    private static class ExpressionFixture
    {
        public static System.Linq.Expressions.Expression<Func<IKafkaConsumer<byte[], byte[]>, ValueTask>> Tree() => c => c.CommitAsync(CancellationToken.None);
    }
}
