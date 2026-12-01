using System.Reflection;

using Dekaf.Admin;
using Dekaf.Consumer;

using DataStudio.Kafka.Dekaf.Wire;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// The read-only check fails closed (360-C decision 6): every setting of Dekaf's <c>ConsumerOptions</c> and <c>AdminClientOptions</c> is classified as connection, override, harmless or refuse, and this class fails on
/// a setting that is not, so a later Dekaf that adds a write path cannot slip past a check that only knows today's. It reads the options types by reflection, in test code only.
/// </summary>
public class DekafCallbackClassificationTests
{
    private const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance;
    private const BindingFlags Internal = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private static string[] Names(Type type, BindingFlags flags) =>
        [.. type.GetProperties(flags).Where(static x => x.GetIndexParameters().Length == 0).Select(static x => x.Name).Order(StringComparer.Ordinal)];

    [Fact]
    public void Every_public_setting_of_the_consumer_options_is_classified()
    {
        string[] unclassified = [.. Names(typeof(ConsumerOptions), Public).Except(DekafCallbackCheck.ConsumerClasses.Keys, StringComparer.Ordinal)];

        unclassified.Should().BeEmpty("a ConsumerOptions setting that is in no class of DekafCallbackCheck.ConsumerClasses is a setting a callback could set that the check has never judged: classify it as connection, override, harmless or refuse. Unclassified: " + string.Join(", ", unclassified));
    }

    [Fact]
    public void Every_internal_setting_of_the_consumer_options_is_classified()
    {
        string[] unclassified = [.. Names(typeof(ConsumerOptions), Internal).Except(DekafCallbackCheck.ConsumerInternalClasses.Keys, StringComparer.Ordinal)];

        unclassified.Should().BeEmpty("the internal members of ConsumerOptions are what a builder can reach beyond its public surface (Interceptors is one): classify each. Unclassified: " + string.Join(", ", unclassified));
    }

    [Fact]
    public void Every_public_and_internal_setting_of_the_admin_options_is_classified()
    {
        string[] publicOnes = [.. Names(typeof(AdminClientOptions), Public).Except(DekafCallbackCheck.AdminClasses.Keys, StringComparer.Ordinal)];
        string[] internalOnes = [.. Names(typeof(AdminClientOptions), Internal).Except(DekafCallbackCheck.AdminInternalClasses.Keys, StringComparer.Ordinal)];

        publicOnes.Should().BeEmpty("an AdminClientOptions setting no class names: " + string.Join(", ", publicOnes));
        internalOnes.Should().BeEmpty("an internal AdminClientOptions member no class names: " + string.Join(", ", internalOnes));
    }

    [Fact]
    public void A_name_in_a_class_is_a_setting_dekaf_still_has()
    {
        // The other direction: a setting Dekaf removed or renamed is taken off the list, so the list does not keep a name that no longer guards anything.
        DekafCallbackCheck.ConsumerClasses.Keys.Except(Names(typeof(ConsumerOptions), Public), StringComparer.Ordinal).Should().BeEmpty();
        DekafCallbackCheck.ConsumerInternalClasses.Keys.Except(Names(typeof(ConsumerOptions), Internal), StringComparer.Ordinal).Should().BeEmpty();
        DekafCallbackCheck.AdminClasses.Keys.Except(Names(typeof(AdminClientOptions), Public), StringComparer.Ordinal).Should().BeEmpty();
        DekafCallbackCheck.AdminInternalClasses.Keys.Except(Names(typeof(AdminClientOptions), Internal), StringComparer.Ordinal).Should().BeEmpty();
    }

    [Fact]
    public void The_classification_table_as_it_ends_has_the_settings_that_refuse_a_cluster()
    {
        // What makes a read write, read other than what was asked, or cost more than D41 bounds, and cannot be undone by a later builder call.
        DekafCallbackCheck.ConsumerClasses.Where(static x => x.Value == DekafPropertyClass.Refuse).Select(static x => x.Key).Order(StringComparer.Ordinal)
            .Should().Equal("AutoOffsetResetNewPartitions", "AutoOffsetResetNewPartitionsDuration", "BootstrapServers", "GroupId", "GroupInstanceId", "RecordFilter");
        DekafCallbackCheck.ConsumerInternalClasses.Where(static x => x.Value == DekafPropertyClass.Refuse).Select(static x => x.Key).Should().Equal("Interceptors");
        DekafCallbackCheck.AdminClasses.Where(static x => x.Value == DekafPropertyClass.Refuse).Select(static x => x.Key).Order(StringComparer.Ordinal)
            .Should().Equal("BootstrapControllers", "BootstrapServers");
    }

    [Fact]
    public void The_copy_of_the_admin_options_names_every_setting()
    {
        // The copy is an explicit initializer, so a setting a later Dekaf adds is dropped silently unless it is named there. Every public setting is given a value that is not the default, and the copy must carry it (the
        // request timeout is the engine's, set by the copy).
        AdminClientOptions source = NonDefault();
        AdminClientOptions copy = DekafCallbackCheck.Copy(source, requestTimeoutMs: 1234);
        List<string> notCarried = [];

        foreach (PropertyInfo property in typeof(AdminClientOptions).GetProperties(Public))
        {
            if (property.Name == nameof(AdminClientOptions.RequestTimeoutMs))
            {
                continue;
            }

            if (DekafCallbackCheck.Differs(property.GetValue(source), property.GetValue(copy)))
            {
                notCarried.Add(property.Name);
            }
        }

        copy.RequestTimeoutMs.Should().Be(1234);
        notCarried.Should().BeEmpty("DekafCallbackCheck.Copy must name every AdminClientOptions setting; not carried: " + string.Join(", ", notCarried));
    }

    /// <summary>Options with every public setting set to something other than its default, found by reflection so that a setting a later Dekaf adds is covered without an edit.</summary>
    private static AdminClientOptions NonDefault()
    {
        AdminClientOptions defaults = new();
        AdminClientOptions result = new();

        // An init accessor is a plain method at run time, so each is invoked on the fresh instance.
        foreach (PropertyInfo property in typeof(AdminClientOptions).GetProperties(Public))
        {
            property.SetValue(result, Other(property.PropertyType, property.GetValue(defaults), property.Name));
        }

        return result;
    }

    private static object? Other(Type type, object? current, string name)
    {
        if (type == typeof(bool))
        {
            return !(bool) current!;
        }

        if (type == typeof(int))
        {
            return (int) current! + 7;
        }

        if (type == typeof(TimeSpan))
        {
            return (TimeSpan) current! + TimeSpan.FromSeconds(3);
        }

        if (type == typeof(string))
        {
            return "other-" + name;
        }

        if (type == typeof(IReadOnlyList<string>))
        {
            return (IReadOnlyList<string>) ["other-" + name + ":9092"];
        }

        if (type.IsEnum)
        {
            return Enum.GetValues(type).Cast<object>().First(x => !Equals(x, current));
        }

        if (type == typeof(IReadOnlyList<global::Dekaf.Telemetry.ApplicationTelemetryMetric>))
        {
            // The application metrics: one metric, so a copy that drops them differs from the source (Differs compares elements).
            return (IReadOnlyList<global::Dekaf.Telemetry.ApplicationTelemetryMetric>) [new("other-metric", global::Dekaf.Telemetry.ApplicationTelemetryMetricKind.Counter, static () => 1d)];
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
        {
            return current;
        }

        if (typeof(Delegate).IsAssignableFrom(type))
        {
            return DelegateOf(type);
        }

        return type.IsClass ? System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type) : current;
    }

    private static Delegate DelegateOf(Type delegateType)
    {
        MethodInfo invoke = delegateType.GetMethod("Invoke")!;
        System.Linq.Expressions.ParameterExpression[] parameters = [.. invoke.GetParameters().Select(static x => System.Linq.Expressions.Expression.Parameter(x.ParameterType))];

        return System.Linq.Expressions.Expression.Lambda(delegateType, System.Linq.Expressions.Expression.Default(invoke.ReturnType), parameters).Compile();
    }
}
