using Fisher;
using Fisher.Events;

using JasperFx.Events.Tags;
using JasperFx.MultiTenancy;

using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services.Events;

namespace DataStudio.Fisher.Services.Events;

/// <summary>
/// The store's DCB tag types as the kit's model, read from <c>StoreOptions</c> alone: no connection, no file. Fisher keeps tags in tag tables only (<c>fi_event_tag_&lt;suffix&gt;</c>), never inline.
/// </summary>
internal static class FisherEventTags
{
    /// <summary>The model of <paramref name="store" />'s tag types, with an aggregate name for the ones whose aggregate <paramref name="isVisible" /> admits.</summary>
    /// <param name="store">The store; only its options are read.</param>
    /// <param name="isVisible">The host's visibility rule for a document type, or <see langword="null" /> to hide nothing.</param>
    public static EventTagModel From(IDocumentStore store, Func<Type, bool>? isVisible = null)
    {
        ArgumentNullException.ThrowIfNull(store);

        EventGraph graph = store.Options.EventGraph;

        if (graph.TagTypes.Count == 0)
        {
            return EventTagModel.None;
        }

        string prefix = FisherSqlText.Prefix(store.Options.DatabaseSchemaName);
        List<EventTagTypeModel> types = [];

        foreach (ITagTypeRegistration registration in graph.TagTypes)
        {
            Type? aggregate = registration.AggregateType;

            types.Add(new EventTagTypeModel(
                registration.TagType.Name,
                registration.TableSuffix,
                registration.SimpleType,
                aggregate is not null && (isVisible is null || isVisible(aggregate)) ? aggregate.Name : null,
                prefix + "event_tag_" + registration.TableSuffix));
        }

        return new EventTagModel(EventTagStorage.TagTables, types, store.Options.Events.TenancyStyle == TenancyStyle.Conjoined);
    }
}
