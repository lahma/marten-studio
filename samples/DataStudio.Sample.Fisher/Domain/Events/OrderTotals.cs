using Fisher.Projections.Flattened;

namespace DataStudio.Sample.Fisher.Domain.Events;

/// <summary>The tag an order's events are tagged with: the customer the order belongs to, the way a dynamic consistency boundary is drawn across streams.</summary>
public readonly record struct CustomerTag(Guid Value);

/// <summary>
/// A flat table projection: one plain relational row per order stream, for a report or a BI tool, with columns instead of a document. Its table carries no <c>fi_</c> prefix, because
/// its shape is the projection's and not Fisher's - which is the shape the studio's Storage page has to tell apart from the tables Fisher owns.
/// </summary>
public sealed class OrderTotalsProjection : FlatTableProjection
{
    /// <summary>The table's name.</summary>
    public const string TableName = "order_totals";

    /// <summary>Declares the table and what each event does to its row.</summary>
    public OrderTotalsProjection() : base(TableName)
    {
        Table.AddColumn("id", "TEXT").AsPrimaryKey();
        Table.AddColumn("customer", "TEXT");
        Table.AddColumn("item_count", "INTEGER");

        Project<OrderPlaced>(map =>
        {
            map.Map(x => x.Customer, "customer");
            map.SetValue("item_count", 0);
        });

        Project<ItemAdded>(map => map.Increment("item_count"));

        Delete<OrderVoided>();
    }
}
