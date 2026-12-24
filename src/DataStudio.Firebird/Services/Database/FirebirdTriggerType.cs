namespace DataStudio.Firebird.Services.Database;

/// <summary>What a trigger fires on, read from <c>RDB$TRIGGER_TYPE</c>.</summary>
/// <param name="Timing"><c>BEFORE</c>, <c>AFTER</c>, or <c>ON</c> for a trigger of the database.</param>
/// <param name="Events">The events, in the order the trigger names them.</param>
/// <param name="OnTable">Whether it is a trigger of a table or a view; otherwise of the database or of DDL statements.</param>
internal sealed record FirebirdTriggerType(string Timing, IReadOnlyList<string> Events, bool OnTable)
{
    /// <summary>What a type no version this reads writes is called.</summary>
    public const string Unknown = "unknown";

    private const long DatabaseBit = 0x2000;

    private const long DdlBit = 0x4000;

    private static readonly string[] Actions = ["INSERT", "UPDATE", "DELETE"];

    private static readonly string[] DatabaseEvents = ["CONNECT", "DISCONNECT", "TRANSACTION START", "TRANSACTION COMMIT", "TRANSACTION ROLLBACK"];

    /// <summary>The DDL events by the bit that names each; the bits with no name mark the kind of trigger.</summary>
    private static readonly (int Bit, string Event)[] DdlEvents =
    [
        (1, "CREATE TABLE"), (2, "ALTER TABLE"), (3, "DROP TABLE"),
        (4, "CREATE PROCEDURE"), (5, "ALTER PROCEDURE"), (6, "DROP PROCEDURE"),
        (7, "CREATE FUNCTION"), (8, "ALTER FUNCTION"), (9, "DROP FUNCTION"),
        (10, "CREATE TRIGGER"), (11, "ALTER TRIGGER"), (12, "DROP TRIGGER"),
        (16, "CREATE EXCEPTION"), (17, "ALTER EXCEPTION"), (18, "DROP EXCEPTION"),
        (19, "CREATE VIEW"), (20, "ALTER VIEW"), (21, "DROP VIEW"),
        (22, "CREATE DOMAIN"), (23, "ALTER DOMAIN"), (24, "DROP DOMAIN"),
        (25, "CREATE ROLE"), (26, "ALTER ROLE"), (27, "DROP ROLE"),
        (28, "CREATE INDEX"), (29, "ALTER INDEX"), (30, "DROP INDEX"),
        (31, "CREATE SEQUENCE"), (32, "ALTER SEQUENCE"), (33, "DROP SEQUENCE"),
        (34, "CREATE USER"), (35, "ALTER USER"), (36, "DROP USER"),
        (37, "CREATE COLLATION"), (38, "DROP COLLATION"), (39, "ALTER CHARACTER SET"),
        (40, "CREATE PACKAGE"), (41, "ALTER PACKAGE"), (42, "DROP PACKAGE"), (43, "CREATE PACKAGE BODY"), (44, "DROP PACKAGE BODY"),
        (45, "CREATE MAPPING"), (46, "ALTER MAPPING"), (47, "DROP MAPPING"),
    ];

    /// <summary>The bits <c>ANY DDL STATEMENT</c> sets among those above, which no list of events a user can write sets all of.</summary>
    private static readonly long AnyDdl = DdlEvents.Aggregate(0L, static (mask, x) => mask | (1L << x.Bit));

    /// <summary>The clause a declaration writes: <c>BEFORE INSERT OR UPDATE</c>, <c>ON CONNECT</c>.</summary>
    public string Clause => Timing + " " + string.Join(" OR ", Events);

    /// <summary>Decodes <paramref name="type" />.</summary>
    public static FirebirdTriggerType Decode(long type) => (type & (DatabaseBit | DdlBit)) switch
    {
        0 => Table(type),
        DatabaseBit => Database(type),
        DdlBit => Ddl(type),
        _ => new(Unknown, [Unknown], false),
    };

    /// <summary>
    /// A table trigger's type is one less than: the phase in the lowest bit, then up to three actions of two bits each (1 insert, 2 update, 3 delete).
    /// </summary>
    private static FirebirdTriggerType Table(long type)
    {
        long value = type + 1;
        List<string> events = [];

        for (int shift = 1; shift <= 5; shift += 2)
        {
            int action = (int) ((value >> shift) & 3);

            if (action > 0)
            {
                events.Add(Actions[action - 1]);
            }
        }

        return events.Count > 0 ? new((value & 1) == 0 ? "BEFORE" : "AFTER", events, true) : new(Unknown, [Unknown], true);
    }

    private static FirebirdTriggerType Database(long type)
    {
        long index = type - DatabaseBit;

        return index >= 0 && index < DatabaseEvents.Length ? new("ON", [DatabaseEvents[index]], false) : new(Unknown, [Unknown], false);
    }

    private static FirebirdTriggerType Ddl(long type)
    {
        string timing = (type & 1) == 0 ? "BEFORE" : "AFTER";

        if ((type & AnyDdl) == AnyDdl)
        {
            return new(timing, ["ANY DDL STATEMENT"], false);
        }

        string[] events = [.. DdlEvents.Where(x => (type & (1L << x.Bit)) != 0).Select(static x => x.Event)];

        return events.Length > 0 ? new(timing, events, false) : new(Unknown, [Unknown], false);
    }
}
