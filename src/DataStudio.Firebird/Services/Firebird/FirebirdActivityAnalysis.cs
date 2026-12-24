using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>What one table's records read grew by between two reads.</summary>
/// <param name="Sequential">Read one after another.</param>
/// <param name="Indexed">Read through an index.</param>
internal sealed record FirebirdReadGrowth(long Sequential, long Indexed);

/// <summary>What a snapshot says once its parts are put together: whose a connection is, who holds cleanup back, and what grew since the read before.</summary>
internal static class FirebirdActivityAnalysis
{
    /// <summary>How long a transaction is open before it is a finding: longer than any request or batch ordinarily takes, and than any read of the studio's.</summary>
    internal static readonly TimeSpan LongHeld = TimeSpan.FromMinutes(10);

    /// <summary>A transaction open for less than this is at work as a request or a batch is, so nobody is told to end its connection.</summary>
    internal static readonly TimeSpan Passing = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Whether a client program is one of the studio's own: its application name, alone or followed by a space and an ending of the connection's own.
    /// </summary>
    /// <param name="program">What the client said it is.</param>
    public static bool IsStudio(string? program) =>
        program is not null
        && (string.Equals(program, FirebirdReadConnectionString.ApplicationName, StringComparison.Ordinal)
            || program.StartsWith(FirebirdReadConnectionString.ApplicationName + " ", StringComparison.Ordinal));

    /// <summary>
    /// The transaction cleanup waits behind, or <see langword="null" /> when none of the listed ones explains the database's oldest snapshot: the one whose number to
    /// wait behind is lowest, and only when that is at or below the oldest snapshot. One above it holds nothing back, and is what is left when the list was cut before
    /// the real one. A server that shows a login its own user's transactions alone shows too little to say who is oldest, so there the transaction's own number has to
    /// be. A connection's name is not looked at: a client says what it likes of itself, and a holder must not hide behind it.
    /// </summary>
    /// <param name="transactions">The open transactions the server showed.</param>
    /// <param name="gap">The database's four numbers.</param>
    /// <param name="seesEveryConnection">Whether the server showed every connection.</param>
    public static FirebirdActivityTransaction? Holder(IReadOnlyList<FirebirdActivityTransaction> transactions, FirebirdTransactionGap gap, bool seesEveryConnection)
    {
        ArgumentNullException.ThrowIfNull(transactions);
        ArgumentNullException.ThrowIfNull(gap);

        return transactions
            .Where(x => x.CanHoldCleanup && (seesEveryConnection ? x.Pin : x.Id) <= gap.OldestSnapshot)
            .OrderBy(static x => x.Pin)
            .ThenByDescending(static x => x.Age)
            .FirstOrDefault();
    }

    /// <summary>
    /// The transaction of <paramref name="snapshot" /> that cleanup waits behind, or <see langword="null" /> when that is a read of the studio's own
    /// (<see cref="HeldByStudio" />): nobody has to act on it, and the transaction behind it is not what holds cleanup back.
    /// </summary>
    /// <param name="snapshot">What the server showed.</param>
    public static FirebirdActivityTransaction? Holder(FirebirdActivitySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return HeldByStudio(snapshot) ? null : Holder(snapshot.Transactions, snapshot.Gap, snapshot.SeesEveryConnection);
    }

    /// <summary>
    /// Whether the transaction cleanup waits behind is a read of the studio's own. One ends within the query timeout, and from Firebird 4.0, with the default
    /// ReadConsistency, holds cleanup back while it runs, as a snapshot does. A transaction open for longer than <see cref="LongHeld" /> is nobody's read of the
    /// studio's, whatever its program calls itself, so a client cannot hide behind the name.
    /// </summary>
    /// <param name="snapshot">What the server showed.</param>
    public static bool HeldByStudio(FirebirdActivitySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return Holder(snapshot.Transactions, snapshot.Gap, snapshot.SeesEveryConnection) is { } holder
            && holder.Age <= LongHeld
            && snapshot.Connections.Any(x => x.Studio && x.Id == holder.ConnectionId);
    }

    /// <summary>
    /// What each table's reads grew by between <paramref name="before" /> and <paramref name="now" />, or <see langword="null" /> when there is nothing to compare: no
    /// read before, or a server that opened the database again in between (it started its own attachments again, or a counter went down). A table the read before
    /// did not list had read nothing by then, unless that list was cut.
    /// </summary>
    /// <param name="before">The read before.</param>
    /// <param name="now">This read.</param>
    public static IReadOnlyDictionary<string, FirebirdReadGrowth>? Growth(FirebirdActivitySnapshot? before, FirebirdActivitySnapshot now)
    {
        ArgumentNullException.ThrowIfNull(now);

        if (before is null
            || !string.Equals(before.ServerStarted, now.ServerStarted, StringComparison.Ordinal)
            || now.RecordReads < before.RecordReads)
        {
            return null;
        }

        Dictionary<string, FirebirdTableReads> then = before.Tables.ToDictionary(static x => x.Name, StringComparer.Ordinal);
        Dictionary<string, FirebirdReadGrowth> growth = new(StringComparer.Ordinal);

        foreach (FirebirdTableReads table in now.Tables)
        {
            if (!then.TryGetValue(table.Name, out FirebirdTableReads? earlier))
            {
                if (before.MoreTables)
                {
                    continue;
                }

                earlier = new FirebirdTableReads(table.Name, 0, 0);
            }

            if (table.Sequential < earlier.Sequential || table.Indexed < earlier.Indexed)
            {
                return null;
            }

            growth.Add(table.Name, new FirebirdReadGrowth(table.Sequential - earlier.Sequential, table.Indexed - earlier.Indexed));
        }

        return growth;
    }
}
