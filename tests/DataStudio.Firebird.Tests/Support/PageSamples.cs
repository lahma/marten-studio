using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Tests.Support;

/// <summary>What the overview, the connection page and the storage page read, as each server answers it.</summary>
internal static class PageSamples
{
    public static readonly DateTimeOffset ReadAt = new(2026, 12, 24, 9, 30, 0, TimeSpan.Zero);

    public static FirebirdPageRead<T> Read<T>(T facts)
        where T : class => new(facts, null, null, ReadAt);

    public static FirebirdPageRead<T> Refused<T>(string why)
        where T : class => new(null, why, null, ReadAt);

    public static FirebirdPageRead<T> Failed<T>(string why)
        where T : class => new(null, null, why, ReadAt);

    public static Version Server(int major) => major switch
    {
        3 => new Version(3, 0, 14),
        4 => new Version(4, 0, 7),
        _ => new Version(5, 0, 4),
    };

    public static FirebirdOverviewFacts Overview(int major) => new(
        Server(major),
        new Version(major == 3 ? 12 : 13, major == 5 ? 1 : 0),
        "/data/orders.fdb",
        8192,
        1_048_576,
        3,
        "APPOWNER",
        new DateTime(2026, 12, 20, 8, 15, 0),
        "UTF8",
        new FirebirdTransactionGap(1_204_118, 1_204_331, 1_204_331, 1_398_020),
        [("tables", 12), ("views", 1), ("functions", 3), ("triggers", 4), ("sequences", 2), ("types", 0), ("packages", 1), ("exceptions", 0)]);

    public static FirebirdSessionFacts Session(int major, int triggers = 0) => new(
        Server(major),
        "APP",
        null,
        "Srp256",
        "TCPv4",
        "FirebirdClient 10.3.4",
        major >= 4 ? true : null,
        major >= 4 ? false : null,
        triggers);

    public static FirebirdStorageSettingsRow Settings(int major, long pages = 1000) => new(
        "/data/orders.fdb", 8192, pages, 2048, 20000, true, true, 60, 0, major >= 4 ? 0 : null);

    public static FirebirdStorageFacts Storage(int major, long pages = 1000) => new(
        Server(major),
        Settings(major, pages),
        new FirebirdListed<FirebirdIndexSelectivityRow>(
            [
                new("IX_ORDERS_STATE", "ORDERS", false, false, 0.5),
                new("PK_ORDERS", "ORDERS", true, false, 0.000001),
                new("IX_ORDERS_OLD", "ORDERS", false, true, null),
            ],
            false),
        new FirebirdListed<FirebirdFormatRow>([new("ORDERS", 12), new("LINES", 1)], false),
        new FirebirdListed<FirebirdPointerPagesRow>([new("ORDERS", 3), new("LINES", 1)], true));
}
