using System.Reflection;

namespace DataStudio.Kafka.Tests.Support;

/// <summary>
/// Ends the engine's batcher of a scan the way a batcher that died ends it: its channel completes and no final batch was ever written. The engine's scan never faults
/// (a failure is a <c>Failed</c> result), so no input makes this happen on purpose; a test reaches the one private token that stops the batcher, through the field path
/// from the page's own private state down to it, and names each step so that a rename fails the test loudly.
/// </summary>
internal static class DeadBatcher
{
    /// <summary>Cancels <c>KafkaScanHandle.batcherStop</c> of the handle held at <paramref name="path" /> below <paramref name="body" />.</summary>
    /// <param name="body">The page's body component.</param>
    /// <param name="path">The private fields from the body to the engine's handle: the run (<c>run</c>) or the segment (<c>segment</c>), then its <c>handle</c>.</param>
    public static void End(object body, params string[] path)
    {
        object current = body;

        foreach (string name in path.Append("batcherStop"))
        {
            FieldInfo field = Find(current.GetType(), name) ?? throw new InvalidOperationException($"{current.GetType().Name} has no field {name}.");
            current = field.GetValue(current) ?? throw new InvalidOperationException($"{current.GetType().Name}.{name} is null.");
        }

        ((CancellationTokenSource) current).Cancel();
    }

    private static FieldInfo? Find(Type type, string name)
    {
        for (Type? at = type; at is not null; at = at.BaseType)
        {
            if (at.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly) is { } field)
            {
                return field;
            }
        }

        return null;
    }
}
