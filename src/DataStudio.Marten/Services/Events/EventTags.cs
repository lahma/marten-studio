using JasperFx.Events.Tags;
using JasperFx.MultiTenancy;

using Marten;
using Marten.Events;

namespace DataStudio.Marten.Services.Events;

/// <summary>The names Marten gives the tables its DCB tags live in.</summary>
internal static class MartenEventTagNames
{
    /// <summary>The tag tables' common prefix, from Marten's <c>EventTagTable</c>.</summary>
    public const string TablePrefix = "mt_event_tag_";

    /// <summary>The DCB boundary-version side table, from Marten's <c>DcbTagVersionTable</c>.</summary>
    public const string VersionTable = "mt_dcb_tag_version";
}

/// <summary>Reads the store's DCB tag configuration off Marten's <c>EventGraph</c>: the half of the kit's <see cref="EventTagModel" /> only a Marten store can answer.</summary>
internal static class MartenEventTagModelExtensions
{
    extension(EventTagModel)
    {
        /// <summary>Reads the store's tag configuration.</summary>
        /// <param name="options">The store's own options; nothing is guessed.</param>
        /// <param name="isVisible">
        /// <c>MartenOptions.IsDocumentTypeVisible</c>: a tag type associated with an aggregate it hides keeps
        /// its table and its filter - a tag is not that aggregate's state - but the aggregate's name is not shown.
        /// </param>
        public static EventTagModel From(IReadOnlyStoreOptions options, Func<Type, bool>? isVisible = null)
        {
            ArgumentNullException.ThrowIfNull(options);

            if (options.Events is not EventGraph graph || graph.TagTypes.Count == 0)
            {
                return EventTagModel.None;
            }

            List<EventTagTypeModel> types = [];
            foreach (ITagTypeRegistration registration in graph.TagTypes)
            {
                Type? aggregate = registration.AggregateType;

                types.Add(new EventTagTypeModel(
                    registration.TagType.Name,
                    registration.TableSuffix,
                    registration.SimpleType,
                    aggregate is not null && (isVisible is null || isVisible(aggregate)) ? aggregate.Name : null)
                {
                    Table = MartenEventTagNames.TablePrefix + registration.TableSuffix,
                });
            }

            return new EventTagModel(
                graph.DcbStorageMode == DcbStorageMode.HStore ? EventTagStorage.HStore : EventTagStorage.TagTables,
                types,
                options.Events.TenancyStyle == TenancyStyle.Conjoined);
        }
    }
}
