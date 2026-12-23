using System.Text;

using JasperFx.Events;

namespace DataStudio.StoreKit.Services.Events;

/// <summary>
/// How every page counts a store's event types and writes one's name, so that the Overview, the Configuration and the Event types pages cannot disagree and no page shows a CLR arity.
/// </summary>
/// <remarks>
/// An event type is the name the store keeps beside each event, and two registered CLR types may share one: Fisher stores every <c>Compacted&lt;T&gt;</c> as <c>compacted`1</c>. The Event types page lists one row per
/// name, so the counts count names too, not registrations. The name is an identity (a filter, a link, a colour) and stays as it is stored;
/// only what a person reads drops the arity. A recorded .NET type name in a tooltip is left as recorded: it is there to be matched against the store.
/// </remarks>
internal static class EventTypeNames
{
    /// <summary>What every list says of a stream that was started with no aggregate type.</summary>
    public const string NoAggregateType = "no aggregate type";

    /// <summary>The number of event types among <paramref name="known" />: the distinct names they are stored under, which is what the Event types page lists.</summary>
    /// <param name="known">The registered event types.</param>
    public static int Count(IEnumerable<IEventType> known)
    {
        ArgumentNullException.ThrowIfNull(known);

        return known.Select(static x => x.EventTypeName).Distinct(StringComparer.Ordinal).Count();
    }

    /// <summary>
    /// <paramref name="name" /> as a person reads it: a CLR generic arity (a backtick and a number) is left out, so <c>compacted`1</c> is <c>compacted</c>. A name with none is returned as it is.
    /// </summary>
    /// <param name="name">The stored event type name.</param>
    public static string Display(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (!name.Contains('`', StringComparison.Ordinal))
        {
            return name;
        }

        StringBuilder readable = new(name.Length);

        for (int index = 0; index < name.Length; index++)
        {
            if (name[index] == '`' && index + 1 < name.Length && char.IsAsciiDigit(name[index + 1]))
            {
                while (index + 1 < name.Length && char.IsAsciiDigit(name[index + 1]))
                {
                    index++;
                }

                continue;
            }

            readable.Append(name[index]);
        }

        return readable.ToString();
    }
}
