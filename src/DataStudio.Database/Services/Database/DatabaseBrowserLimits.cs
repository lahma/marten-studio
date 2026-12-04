namespace DataStudio.Database.Services.Database;

/// <summary>
/// The bounds a database module's reads and the kit's pages agree on, so that a screen can say "1000+" and a list "5000 shown" with the number the read used.
/// A module's own reads take them from here (the Postgres module's <c>DatabaseCatalog.ListCap</c>, <c>RelationshipQueries.DefaultInboundCap</c>, <c>TableRowQueryBuilder.MaxOffset</c> and <c>RelationshipQueries.DefaultForeignKeyCap</c> are these values).
/// </summary>
internal static class DatabaseBrowserLimits
{
    /// <summary>How many objects of one kind one list read takes.</summary>
    public const int ListCap = 5000;

    /// <summary>
    /// How many matching rows the inbound count looks at before it stops. One more than the number it will report, so that "there are more" is
    /// distinguishable from "there are exactly this many".
    /// </summary>
    public const int InboundCap = 1001;

    /// <summary>How far into a relation an offset-paged Rows tab may page.</summary>
    public const int MaxOffset = 10_000;

    /// <summary>
    /// One more than the largest page a read asks for, whatever the options say - the same ceiling the documents list has, so a page of rows is never a
    /// bigger read than a page of documents.
    /// </summary>
    public const int MaxPageSize = 500;

    /// <summary>How many foreign keys a read of a database's keys takes before it stops and says so.</summary>
    public const int ForeignKeyCap = 20_000;
}
