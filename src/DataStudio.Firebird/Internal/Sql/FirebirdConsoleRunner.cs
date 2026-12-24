using System.Data.Common;
using System.Diagnostics;
using System.Globalization;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Services.Database;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>
/// One run of the SQL console, or of its Explain button, as one read of <see cref="FirebirdReader" /> (D58): the reach map read in the statement's own transaction, the
/// statement check, the plan of the prepared statement, its rows, and what the monitoring tables say it read.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing of the visitor's is sent before the check has passed it</b>, and nothing at all when the map could not be read. The statement is sent as typed, with no
/// parameter added, and prepared once: Explain stops there and runs nothing.
/// </para>
/// <para>
/// <b>What the statement read</b> is asked of <c>MON$</c> once, after the rows: the first such read of a transaction fixes what every later one of it sees. The other
/// commands of this read are disposed before the statement is prepared, so that what is counted is the statement's alone, and it is still prepared when it is counted. The
/// studio reads <c>MON$</c> here itself, for its own connection; a visitor's statement that names one of those tables stays refused by the check. The figures never cost
/// a result: a login that cannot read them, and any other failure of that read, the time limit passing there included, gives the rows without them and no error.
/// </para>
/// </remarks>
internal static class FirebirdConsoleRunner
{
    /// <summary>Runs <paramref name="statement" />, or explains it.</summary>
    /// <param name="reader">The module's one way to read.</param>
    /// <param name="database">The database, with the console's login when the host set one.</param>
    /// <param name="hasConsoleLogin">Whether it has, which what the catalog cannot judge is left to.</param>
    /// <param name="statement">The statement as typed.</param>
    /// <param name="explain">Whether only its plan is asked for.</param>
    /// <param name="limits">The row cap and the cell caps.</param>
    /// <param name="noneCharacterSet">The host's option: what the bytes of <c>NONE</c> are read as.</param>
    /// <param name="cancellationToken">The visitor's.</param>
    /// <exception cref="OperationCanceledException">The visitor cancelled.</exception>
    public static Task<ConsoleOutcome> RunAsync(
        FirebirdReader reader,
        FirebirdDatabase database,
        bool hasConsoleLogin,
        string statement,
        bool explain,
        ConsoleLimits limits,
        string? noneCharacterSet,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(limits);

        // As the row browser reads them: the option, else what the host's own connection string says.
        FirebirdNoneText none = FirebirdNoneText.For(noneCharacterSet, database.Settings.CharacterSet);

        return reader.ReadAsync(
            database,
            async (session, token) =>
            {
                if (await RefusalAsync(session, statement, hasConsoleLogin, database.Settings.IsEmbedded, token).ConfigureAwait(false) is { } refusal)
                {
                    return new ConsoleOutcome([], [], false, TimeSpan.Zero, [], null) { Rejection = refusal };
                }

                // The reach check's statements are freed, so that what the monitoring tables count is the visitor's alone.
                await session.CloseAsync().ConfigureAwait(false);

                Stopwatch watch = Stopwatch.StartNew();

                try
                {
                    return await ExecuteAsync(session, statement, explain, limits, none, watch, token, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (!token.IsCancellationRequested && exception is not OperationCanceledException)
                {
                    // The statement's own failure, as a value. What stops a read is let through to the reader, which says what it was.
                    return new ConsoleOutcome([], [], false, watch.Elapsed, [], FirebirdConsoleErrors.From(exception, statement, session.ServerVersion))
                    {
                        ConnectionFailed = FirebirdConsoleErrors.IsConnectionLost(exception),
                    };
                }
            },
            cancellationToken);
    }

    /// <summary>Why the statement may not be sent, or <see langword="null" />: the check over the map this transaction reads.</summary>
    private static async Task<SqlRejection?> RefusalAsync(
        FirebirdReadSession session,
        string statement,
        bool hasConsoleLogin,
        bool inProcess,
        CancellationToken token)
    {
        FirebirdReachMap map;

        try
        {
            map = await FirebirdReachQueries.ReadMapAsync(session, token).ConfigureAwait(false);
        }
        catch (Exception exception) when (!token.IsCancellationRequested && exception is not OperationCanceledException)
        {
            // A map that could not be read is no map at all: the statement is refused, never judged by less.
            return new SqlRejection(
                FirebirdConsoleErrors.CatalogUnreadableReason,
                FirebirdWords.ConsoleCatalogUnreadable(StudioHostFailure.Words(exception, FirebirdText.Instance)),
                null,
                0);
        }

        FirebirdCheckResult check = FirebirdStatementCheck.Check(statement, map, hasConsoleLogin, inProcess);

        return check.Allowed ? null : new SqlRejection(check.Refusal.ToString(), check.Message, check.Token, check.Position);
    }

    private static async Task<ConsoleOutcome> ExecuteAsync(
        FirebirdReadSession session,
        string statement,
        bool explain,
        ConsoleLimits limits,
        FirebirdNoneText none,
        Stopwatch watch,
        CancellationToken token,
        CancellationToken visitor)
    {
        FirebirdReadCommand command = session.CreateCommand(statement);

        // Prepared, and not run.
        string plan = await command.PlanAsync(explained: true, token).ConfigureAwait(false) ?? string.Empty;
        bool cut = FirebirdPlanText.IsCut(plan);

        if (explain)
        {
            watch.Stop();

            if (cut && (await ReadStatementAsync(Monitoring(session, withPlan: true), withPlan: true, token, visitor).ConfigureAwait(false)).Plan is { } whole)
            {
                (plan, cut) = (whole, false);
            }

            return new ConsoleOutcome([], [], false, watch.Elapsed, [], null) { PlanTree = FirebirdPlanText.Parse(plan, cut), PlanCut = cut };
        }

        IReadOnlyList<(string TypeName, Type Type)> columns = await command.ColumnTypesAsync(token).ConfigureAwait(false);
        string[] bindings = session.IsAtLeast(4)
            ? [.. columns.SelectMany(static x => FirebirdConsoleStatements.Bindings(x.TypeName, x.Type)).Distinct(StringComparer.Ordinal)]
            : [];

        if (bindings.Length > 0)
        {
            foreach (string binding in bindings)
            {
                await session.CreateCommand(binding).ExecuteReaderAsync(token).ConfigureAwait(false);
            }

            // A statement is answered as it was prepared, and only the one that runs may be left when the monitoring tables count.
            await session.CloseAsync().ConfigureAwait(false);
            command = session.CreateCommand(statement);
        }

        DbDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        ConsoleRows read = await new Cursor(reader, columns, limits.Cells, none).ReadAsync(limits.MaxRows, token).ConfigureAwait(false);

        // The rows are read: from here on only the visitor's own cancel loses them.
        visitor.ThrowIfCancellationRequested();
        watch.Stop();

        (ConsoleReads? reads, string? full) = await ReadStatementAsync(Monitoring(session, cut), cut, token, visitor).ConfigureAwait(false);

        if (cut && full is not null)
        {
            (plan, cut) = (full, false);
        }

        return new ConsoleOutcome(read.Columns, read.Rows, read.Truncated, watch.Elapsed, [], null)
        {
            PlanTree = FirebirdPlanText.Parse(plan, cut),
            PlanBesideRows = true,
            PlanCut = cut,
            Reads = reads,
        };
    }

    /// <summary>The rows of the statement. Their reader looks at the token before each row and hands the provider none (D58).</summary>
    private sealed class Cursor(DbDataReader reader, IReadOnlyList<(string TypeName, Type Type)> columns, ConsoleCellCaps caps, FirebirdNoneText none) : ConsoleCursor
    {
        protected override int FieldCount => reader.FieldCount;

        // The name of the column's own type, not of the text the server was asked for. Sixteen bytes are CHAR to the provider, whichever of the two they are.
        protected override SqlResultColumn Column(int ordinal) => new(
            reader.GetName(ordinal),
            FirebirdConsoleCells.TypeName(columns[ordinal].Type == typeof(Guid) ? reader.GetDataTypeName(ordinal) : columns[ordinal].TypeName));

        protected override ValueTask<bool> NextAsync(CancellationToken cancellationToken) => new(reader.ReadAsync(cancellationToken));

        protected override ValueTask<SqlCell> ReadCellAsync(int ordinal, SqlResultColumn column, CancellationToken cancellationToken) =>
            new(FirebirdConsoleCells.ReadAsync(reader, ordinal, column.TypeName, columns[ordinal].Type == typeof(Guid) && column.TypeName == "CHAR", caps, none));
    }

    /// <summary>The statement that reads the monitoring tables, not yet sent.</summary>
    private static Func<CancellationToken, Task<DbDataReader>> Monitoring(FirebirdReadSession session, bool withPlan) =>
        async token => await session
            .CreateCommand(withPlan ? FirebirdConsoleStatements.ReadsWithPlan : FirebirdConsoleStatements.Reads)
            .ExecuteReaderAsync(token)
            .ConfigureAwait(false);

    /// <summary>
    /// The one read of the monitoring tables: what this connection's statement read and, when asked, its whole plan. Nothing of either when it fails, however it does,
    /// unless the visitor cancelled.
    /// </summary>
    /// <param name="monitoring">Sends the statement that reads them.</param>
    /// <param name="withPlan">Whether the whole plan was asked for.</param>
    /// <param name="token">The read's, which the time limit cancels too.</param>
    /// <param name="visitor">The visitor's own.</param>
    /// <exception cref="OperationCanceledException">The visitor cancelled.</exception>
    internal static async Task<(ConsoleReads? Reads, string? Plan)> ReadStatementAsync(
        Func<CancellationToken, Task<DbDataReader>> monitoring,
        bool withPlan,
        CancellationToken token,
        CancellationToken visitor)
    {
        try
        {
            DbDataReader rows = await monitoring(token).ConfigureAwait(false);

            List<ConsoleTableReads> tables = [];
            long? fetches = null;
            long pages = 0;
            string? plan = null;

            while (await rows.ReadAsync(token).ConfigureAwait(false))
            {
                if (fetches is null)
                {
                    fetches = Number(rows, FirebirdConsoleStatements.ReadsFetches);
                    pages = Number(rows, FirebirdConsoleStatements.ReadsPages);

                    if (withPlan && !rows.IsDBNull(FirebirdConsoleStatements.ReadsPlan))
                    {
                        plan = rows.GetString(FirebirdConsoleStatements.ReadsPlan);
                    }
                }

                if (!rows.IsDBNull(FirebirdConsoleStatements.ReadsTable))
                {
                    ConsoleTableReads table = new(
                        rows.GetString(FirebirdConsoleStatements.ReadsTable),
                        Number(rows, FirebirdConsoleStatements.ReadsSequential),
                        Number(rows, FirebirdConsoleStatements.ReadsIndexed));

                    if (table.Sequential > 0 || table.Indexed > 0)
                    {
                        tables.Add(table);
                    }
                }
            }

            ConsoleReads? reads = fetches is { } counted
                ? new ConsoleReads(
                    FirebirdWords.ConsoleReads(counted, pages),
                    FirebirdWords.ConsoleReadsTableLabel,
                    FirebirdWords.ConsoleReadsTableHeader,
                    FirebirdWords.ConsoleReadsSequentialHeader,
                    FirebirdWords.ConsoleReadsIndexedHeader,
                    tables)
                : null;

            return (reads, string.IsNullOrWhiteSpace(plan) ? null : plan);
        }
        catch (Exception) when (!visitor.IsCancellationRequested)
        {
            return (null, null);
        }
    }

    /// <summary>A count, which arrives as text where the visitor's statement had a computed number (<see cref="FirebirdConsoleStatements.Bindings" />).</summary>
    private static long Number(DbDataReader rows, int ordinal) =>
        rows.IsDBNull(ordinal) ? 0
        : rows.GetFieldType(ordinal) == typeof(string) ? long.Parse(rows.GetString(ordinal), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)
        : rows.GetInt64(ordinal);
}
