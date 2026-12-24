using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>The four transaction numbers of a database, which are the whole database's and name nobody.</summary>
/// <param name="OldestTransaction">The oldest interesting transaction: what a sweep moves.</param>
/// <param name="OldestActive">The oldest transaction that is still running.</param>
/// <param name="OldestSnapshot">What cleanup of old record versions waits behind.</param>
/// <param name="NextTransaction">The number the next transaction takes.</param>
internal sealed record FirebirdTransactionGap(long OldestTransaction, long OldestActive, long OldestSnapshot, long NextTransaction)
{
    /// <summary>How many transactions cleanup waits behind.</summary>
    public long Waiting => Math.Max(0, NextTransaction - OldestSnapshot);
}

/// <summary>One connection of another process, or one of the studio's own.</summary>
/// <param name="Id">The connection's id.</param>
/// <param name="User">The user.</param>
/// <param name="Role">The role, or <see langword="null" /> for none.</param>
/// <param name="Program">The client program, as the client said it.</param>
/// <param name="Host">The client's machine.</param>
/// <param name="Address">The client's address.</param>
/// <param name="Protocol">The network protocol, or <see langword="null" /> for a connection without a network.</param>
/// <param name="Age">How long it has been connected.</param>
/// <param name="Active">Whether it is running something.</param>
/// <param name="Encrypted">Whether the wire is encrypted; <see langword="null" /> where the server does not say (3.0).</param>
/// <param name="CryptPlugin">What encrypts the wire.</param>
/// <param name="RecordWaits">How often it waited for a record another transaction held.</param>
/// <param name="RecordConflicts">How often it ran into a record another transaction had changed.</param>
/// <param name="Own">Whether it is the connection this read was made on.</param>
internal sealed record FirebirdActivityConnection(
    long Id,
    string? User,
    string? Role,
    string? Program,
    string? Host,
    string? Address,
    string? Protocol,
    TimeSpan? Age,
    bool Active,
    bool? Encrypted,
    string? CryptPlugin,
    long RecordWaits,
    long RecordConflicts,
    bool Own)
{
    /// <summary>Whether it is one of the studio's: listed, marked, and left out of the counts.</summary>
    public bool Studio => Own || FirebirdActivityAnalysis.IsStudio(Program);
}

/// <summary>One open transaction.</summary>
/// <param name="Id">The transaction's number.</param>
/// <param name="ConnectionId">Its connection.</param>
/// <param name="Active">Whether it is running something.</param>
/// <param name="Isolation">
/// <c>MON$ISOLATION_MODE</c>: 0 consistency, 1 snapshot, 2 read committed with record versions, 3 read committed without, 4 read committed with read consistency.
/// </param>
/// <param name="ReadOnly">Whether it was started read-only.</param>
/// <param name="OldestActive">The oldest transaction that was running when it started.</param>
/// <param name="Age">How long it has been open.</param>
internal sealed record FirebirdActivityTransaction(long Id, long ConnectionId, bool Active, int Isolation, bool ReadOnly, long OldestActive, TimeSpan Age)
{
    /// <summary>
    /// Whether it can hold cleanup back. Only a read-only transaction of mode 2 or 3 holds nothing: the server counts it committed from its start. A read-only one
    /// of mode 4 holds as a snapshot does, and that is what every read committed transaction of Firebird 4.0 and later is under the server's default
    /// <c>ReadConsistency = 1</c>. The rule reads the transaction's own mode, never the server's version: with that setting off, a newer server gives 2 and 3 again.
    /// </summary>
    public bool CanHoldCleanup => !(ReadOnly && Isolation is 2 or 3);

    /// <summary>
    /// The number cleanup waits behind because of it. A transaction of mode 0, 1 or 4 waits behind the oldest one that was running when it began, which may have
    /// committed since; one of mode 2 or 3 waits behind its own number alone.
    /// </summary>
    public long Pin => Isolation is not (2 or 3) && OldestActive > 0 ? Math.Min(Id, OldestActive) : Id;
}

/// <summary>One statement that is running, of another connection.</summary>
/// <param name="Id">The statement's id.</param>
/// <param name="ConnectionId">Its connection.</param>
/// <param name="Stalled">Whether it waits for its client to fetch.</param>
/// <param name="Age">How long it has been running.</param>
/// <param name="Text">Its text, cut.</param>
/// <param name="Note">Why the text is not all of it.</param>
internal sealed record FirebirdActivityStatement(long Id, long ConnectionId, bool Stalled, TimeSpan? Age, string Text, string? Note);

/// <summary>A running statement's plan.</summary>
/// <param name="ConnectionId">The connection that runs it.</param>
/// <param name="Plan">The explained plan, empty when the server keeps none.</param>
internal sealed record FirebirdRunningPlan(long ConnectionId, string Plan);

/// <summary>The records read of one table since the server opened the database.</summary>
/// <param name="Name">The table.</param>
/// <param name="Sequential">Read one after another.</param>
/// <param name="Indexed">Read through an index.</param>
internal sealed record FirebirdTableReads(string Name, long Sequential, long Indexed);

/// <summary>What <c>MON$DATABASE</c> says of how the database is kept, which is the whole database's and names nobody.</summary>
/// <param name="SweepInterval">After how many transactions of difference the server sweeps by itself; zero for never.</param>
/// <param name="ForcedWrites">Whether a write waits until it is on disk.</param>
/// <param name="ReadOnly">Whether the database is read-only.</param>
/// <param name="BackupState">0 normal, 1 stalled (changes go to a delta file), 2 merging the delta back.</param>
internal sealed record FirebirdDatabaseState(long SweepInterval, bool ForcedWrites, bool ReadOnly, int BackupState);

/// <summary>How the connection this read was made on reached the server, as the server sees it.</summary>
/// <param name="Protocol">The network protocol, or <see langword="null" /> for a connection without a network.</param>
/// <param name="Address">The address the server sees.</param>
/// <param name="Encrypted">Whether the wire is encrypted; <see langword="null" /> where the server does not say (3.0).</param>
internal sealed record FirebirdOwnWire(string? Protocol, string? Address, bool? Encrypted);

/// <summary>One snapshot of the monitoring tables, as the source's login sees them.</summary>
internal sealed record FirebirdActivitySnapshot
{
    /// <summary>How the database is kept.</summary>
    public FirebirdDatabaseState? State { get; init; }

    /// <summary>How the read's own connection reached the server; <see langword="null" /> where the login is shown no row of its own.</summary>
    public FirebirdOwnWire? OwnWire { get; init; }

    /// <summary>When it was read.</summary>
    public required DateTimeOffset ReadAt { get; init; }

    /// <summary>The database's transaction numbers.</summary>
    public required FirebirdTransactionGap Gap { get; init; }

    /// <summary>Whether the login is shown every connection, and not only its own user's.</summary>
    public required bool SeesEveryConnection { get; init; }

    /// <summary>Whether the server keeps reads of the whole database: SuperServer does, Classic and SuperClassic count per connection.</summary>
    public required bool KeptDatabaseWide { get; init; }

    /// <summary>Records read in the whole database.</summary>
    public long RecordReads { get; init; }

    /// <summary>How often a transaction of the database waited for a record.</summary>
    public long RecordWaits { get; init; }

    /// <summary>How often a transaction of the database ran into a changed record.</summary>
    public long RecordConflicts { get; init; }

    /// <summary>When the server started its own attachments to the database, as it says it; <see langword="null" /> where the login sees none.</summary>
    public string? ServerStarted { get; init; }

    /// <summary>The connections, the longest connected first.</summary>
    public IReadOnlyList<FirebirdActivityConnection> Connections { get; init; } = [];

    /// <summary>Whether there are more connections than are listed.</summary>
    public bool MoreConnections { get; init; }

    /// <summary>The open transactions, the oldest first.</summary>
    public IReadOnlyList<FirebirdActivityTransaction> Transactions { get; init; } = [];

    /// <summary>Whether there are more transactions than are listed.</summary>
    public bool MoreTransactions { get; init; }

    /// <summary>The running statements, the longest running first.</summary>
    public IReadOnlyList<FirebirdActivityStatement> Statements { get; init; } = [];

    /// <summary>Whether there are more running statements than are listed.</summary>
    public bool MoreStatements { get; init; }

    /// <summary>The tables read, those with the most sequential reads first.</summary>
    public IReadOnlyList<FirebirdTableReads> Tables { get; init; } = [];

    /// <summary>Whether more tables were read than are listed.</summary>
    public bool MoreTables { get; init; }
}

/// <summary>What anybody the source policy admits is shown of a database's activity: the transaction numbers, and whether the rest would be shown.</summary>
/// <param name="Refusal">Why nothing is shown, when nothing is.</param>
/// <param name="Reason">What to say of it.</param>
/// <param name="Access">Whether the details would be read, or <see langword="null" /> when nobody was asked.</param>
/// <param name="Gap">The transaction numbers.</param>
/// <param name="MeasuredAt">When they were read.</param>
internal sealed record FirebirdActivitySummary(
    DatabaseRefusal Refusal,
    string? Reason,
    ActivityAccess? Access,
    FirebirdTransactionGap? Gap,
    DateTimeOffset? MeasuredAt)
{
    /// <summary>Whether the page is not available at all: the capability is off, or a master switch is on.</summary>
    public bool Off => Access is { CapabilityEnabled: false };
}

/// <summary>The connections, transactions, statements and table reads, or why not.</summary>
/// <param name="Refusal">Why not.</param>
/// <param name="Reason">What to say of it.</param>
/// <param name="Snapshot">What was read.</param>
internal sealed record FirebirdActivityDetails(DatabaseRefusal Refusal, string? Reason, FirebirdActivitySnapshot? Snapshot);

/// <summary>What the page holds of one read.</summary>
/// <param name="Summary">What the source policy alone admits.</param>
/// <param name="Details">The lists, when they were asked for.</param>
/// <param name="Before">The snapshot before this one of the same database, which what grew is counted from.</param>
internal sealed record FirebirdActivityView(FirebirdActivitySummary Summary, FirebirdActivityDetails? Details, FirebirdActivitySnapshot? Before);

/// <summary>The plan the engine keeps of one running statement, or why there is none.</summary>
/// <param name="StatementId">The statement.</param>
/// <param name="Refusal">Why not.</param>
/// <param name="Reason">What to say instead of a plan.</param>
/// <param name="Plan">The explained plan.</param>
internal sealed record FirebirdStatementPlan(long StatementId, DatabaseRefusal Refusal, string? Reason, string? Plan);
