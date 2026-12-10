namespace DataStudio.Marten.Services;

/// <summary>
/// What the Marten module says of a store's columns beyond the catalog's reading: how Marten fills a document table's id, read from the
/// store's configuration and never from the rows. Constants, so nothing needs masking.
/// </summary>
internal static class MartenColumnTypeText
{
    /// <summary>The badge of a <c>Guid</c> id Marten fills with its sequential generator.</summary>
    public const string SequentialIdLabel = "sequential";

    /// <summary>The sentence behind <see cref="SequentialIdLabel" />.</summary>
    public const string SequentialIdTitle =
        "Marten gives a document stored without an id a sequential Guid (JasperFx's SequentialGuid: a 100 ns timestamp, a random worker id and a counter, in Postgres uuid order). "
        + "It carries no RFC 9562 version, so uuid_extract_version() says nothing true about it. A document stored with an id of its own keeps that id. Read from StoreOptions, not from the rows.";

    /// <summary>The badge of a <c>Guid</c> id Marten fills with <c>Guid.NewGuid()</c>.</summary>
    public const string RandomIdLabel = "v4";

    /// <summary>The sentence behind <see cref="RandomIdLabel" />.</summary>
    public const string RandomIdTitle =
        "Marten gives a document stored without an id Guid.NewGuid(): version 4, random (the type's IdStrategy is GuidIdGeneration). "
        + "A document stored with an id of its own keeps that id. Read from StoreOptions, not from the rows.";
}
