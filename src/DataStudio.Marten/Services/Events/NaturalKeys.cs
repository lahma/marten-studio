using System.Globalization;

using JasperFx.Events.Aggregation;
using JasperFx.Events.Subscriptions;

using Marten;

using NpgsqlTypes;

namespace DataStudio.Marten.Services.Events;

/// <summary>Reads the store's natural keys, and parses a typed value against one.</summary>
/// <remarks>
/// <para>
/// A natural key is declared on an aggregate (<c>[NaturalKey]</c> on a member, <c>[NaturalKeySource]</c> or
/// <c>NaturalKeyFor(...).SetBy&lt;TEvent&gt;</c> for the events that set it), and Marten registers an inline
/// projection that keeps <c>mt_natural_key_&lt;aggregate&gt;</c> in step with the stream. The definition is
/// on the aggregate's projection - <c>IAggregateProjection.NaturalKeyDefinition</c>, JasperFx.Events 2.74.0
/// - and Marten's own feature schema walks exactly <c>Projections.All.OfType&lt;IAggregateProjection&gt;()</c>
/// for it, which is what <c>IReadOnlyEventStoreOptions.Projections()</c> returns.
/// </para>
/// <para>
/// The table shape (9.39.0 and 9.50.2): <c>natural_key_value</c> (<c>integer</c>, <c>bigint</c> or
/// <c>varchar(200)</c>) leading the primary key, <c>stream_id uuid</c> or <c>stream_key varchar(250)</c>,
/// <c>tenant_id</c> in the key under conjoined tenancy, and <c>is_archived</c>. Archival is a property of
/// the <em>stream</em>: nothing on Marten's write side copies it onto the lookup row (#5344), so the lookup
/// reads it off <c>mt_streams</c>, as Marten's own <c>FetchNaturalKeyPlan</c> does.
/// </para>
/// </remarks>
internal static class NaturalKeyCatalog
{
    /// <summary>The lookup tables' common prefix.</summary>
    public const string TablePrefix = "mt_natural_key_";

    /// <summary>The aggregates with a usable natural key, one per lookup table.</summary>
    /// <param name="options">The store's own options.</param>
    /// <param name="isVisible">
    /// <c>MartenOptions.IsDocumentTypeVisible</c>: an aggregate it hides has no natural key here - its key
    /// is not offered in the Streams box, not named in the placeholder, and not looked up.
    /// </param>
    public static IReadOnlyList<NaturalKeyModel> From(IReadOnlyStoreOptions options, Func<Type, bool>? isVisible = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<NaturalKeyModel> keys = [];
        HashSet<string> tables = new(StringComparer.Ordinal);

        foreach (ISubscriptionSource source in options.Events.Projections())
        {
            if (source is not IAggregateProjection { NaturalKeyDefinition: { } key } || !key.IsValid())
            {
                continue;
            }

            if (isVisible is not null && !isVisible(key.AggregateType))
            {
                continue;
            }

            string table = TablePrefix + key.AggregateType.Name.ToLowerInvariant();
            if (tables.Add(table))
            {
                keys.Add(new NaturalKeyModel(key.AggregateType.Name, key.Member.Name, key.InnerType, table));
            }
        }

        return keys;
    }

    /// <summary>
    /// The primitive a lookup table's <c>natural_key_value</c> holds, from its column type:
    /// <c>integer</c>, <c>bigint</c>, or text for <c>varchar(200)</c> and anything else.
    /// </summary>
    public static Type ClrTypeFor(NpgsqlDbType columnType) => columnType switch
    {
        NpgsqlDbType.Integer => typeof(int),
        NpgsqlDbType.Bigint => typeof(long),
        _ => typeof(string),
    };

    /// <summary>
    /// Parses a value typed into the Streams box against a key's primitive. A word is not a number, so an
    /// integer-keyed table is simply not asked about it.
    /// </summary>
    public static bool TryParse(Type innerType, string? text, out object? value)
    {
        ArgumentNullException.ThrowIfNull(innerType);

        string trimmed = (text ?? string.Empty).Trim();
        value = null;

        if (trimmed.Length == 0)
        {
            return false;
        }

        if (innerType == typeof(int))
        {
            if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
            {
                value = number;
                return true;
            }

            return false;
        }

        if (innerType == typeof(long))
        {
            if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number))
            {
                value = number;
                return true;
            }

            return false;
        }

        if (innerType == typeof(string))
        {
            value = trimmed;
            return true;
        }

        return false;
    }
}
