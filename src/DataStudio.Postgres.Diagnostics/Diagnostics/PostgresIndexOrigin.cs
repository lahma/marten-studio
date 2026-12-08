namespace DataStudio.Postgres;

/// <summary>Where an index comes from: who declared it, and so who may change it. May gain members; treat an unknown value as <see cref="Undeclared" />.</summary>
public enum PostgresIndexOrigin
{
    /// <summary>The primary key.</summary>
    PrimaryKey = 0,

    /// <summary>One the source's library adds to a table by itself (Marten's <c>mt_doc_type</c> for a hierarchy, <c>mt_deleted</c> for soft deletes, <c>tenant_id</c>).</summary>
    Structural = 1,

    /// <summary>One a document type declares: <c>Index</c>, <c>Duplicate</c>, <c>UniqueIndex</c>, a GIN index.</summary>
    Declared = 2,

    /// <summary>One the event store's configuration declares.</summary>
    EventStore = 3,

    /// <summary>One a projection's or an extended table's definition declares.</summary>
    Managed = 4,

    /// <summary>One the configuration tells the source's migration to leave alone.</summary>
    Ignored = 5,

    /// <summary>One nobody declares: the source's next schema apply drops it.</summary>
    Undeclared = 6,

    /// <summary>One on a table the host's own migrations own: nothing reconciles it, and only whoever owns the schema changes it.</summary>
    Host = 7,

    /// <summary>One on a table a Marten store manages that the studio has no configuration of: that store's next apply decides it.</summary>
    StoreManaged = 8,
}
