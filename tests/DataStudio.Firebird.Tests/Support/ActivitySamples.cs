using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Tests.Support;

/// <summary>Snapshots of the monitoring tables as a server would give them, for the tests that have no server.</summary>
internal static class ActivitySamples
{
    public static readonly DateTimeOffset ReadAt = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    /// <summary>An idle database on a SuperServer: nothing but the read's own connection.</summary>
    public static FirebirdActivitySnapshot Empty() => new()
    {
        ReadAt = ReadAt,
        Gap = new FirebirdTransactionGap(100, 101, 101, 101),
        SeesEveryConnection = true,
        KeptDatabaseWide = true,
        RecordReads = 500,
    };

    /// <summary>A database where one snapshot transaction has been open for three hours and holds cleanup back.</summary>
    public static FirebirdActivitySnapshot Busy() => Empty() with
    {
        Gap = new FirebirdTransactionGap(1_204_118, 1_204_331, 1_204_331, 1_398_020),
        ServerStarted = "2026-12-23 08:00:00.0000 UTC",
        Connections =
        [
            Connection(412, "APP_USER", "nightly-export") with { Active = true, Encrypted = true, CryptPlugin = "ChaCha64" },
            Connection(413, "APP_USER", "web"),
            Connection(414, "SYSDBA", "Data Studio 0123456789abcdef"),
            Connection(415, "APP_USER", "Data Studio", own: true),
        ],
        Transactions =
        [
            new FirebirdActivityTransaction(1_204_331, 412, true, 1, false, 1_204_331, new TimeSpan(3, 12, 0)),
            new FirebirdActivityTransaction(1_398_010, 413, false, 2, true, 1_398_010, TimeSpan.FromSeconds(5)),
            new FirebirdActivityTransaction(1_398_019, 415, true, 2, true, 1_398_019, TimeSpan.Zero),
        ],
        Statements = [new FirebirdActivityStatement(77, 412, false, TimeSpan.FromMinutes(4), "select * from ORDERS", null)],
        Tables = [new FirebirdTableReads("ORDERS", 400, 100), new FirebirdTableReads("CUSTOMERS", 10, 200)],
        RecordWaits = 3,
        RecordConflicts = 1,
    };

    public static FirebirdActivityConnection Connection(long id, string user, string program, bool own = false) =>
        new(id, user, null, program, "app01", "10.0.0.5", "TCPv4", TimeSpan.FromHours(4), false, false, null, 0, 0, own);
}
