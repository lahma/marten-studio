namespace DataStudio.Database.Services.Query;

/// <summary>
/// The rows of one statement of a SQL console, turned into the console's model: its columns named and its rows read up to the row cap. A module says how its driver does
/// each step.
/// </summary>
/// <remarks>
/// One row past the cap is asked for only to say "capped", and none of its cells is read. Running the statement, the guarded session it runs in, the time it took and
/// what its errors say are the module's own, around <see cref="ReadAsync" />.
/// </remarks>
internal abstract class ConsoleCursor
{
    /// <summary>How many columns the result has.</summary>
    protected abstract int FieldCount { get; }

    /// <summary>Reads the columns and then the rows of a statement that is already running.</summary>
    /// <param name="maxRows">The row cap.</param>
    /// <param name="cancellationToken">The token the driver's steps are given.</param>
    public async ValueTask<ConsoleRows> ReadAsync(int maxRows, CancellationToken cancellationToken)
    {
        int count = FieldCount;
        SqlResultColumn[] columns = new SqlResultColumn[count];

        for (int i = 0; i < count; i++)
        {
            columns[i] = Column(i);
        }

        List<IReadOnlyList<SqlCell>> rows = [];
        bool truncated = false;

        while (await NextAsync(cancellationToken).ConfigureAwait(false))
        {
            if (rows.Count >= maxRows)
            {
                truncated = true;
                break;
            }

            rows.Add(await ReadRowAsync(columns, rows.Count, cancellationToken).ConfigureAwait(false));
        }

        return new ConsoleRows(columns, rows, truncated);
    }

    /// <summary>The name and type of the column at <paramref name="ordinal" />.</summary>
    protected abstract SqlResultColumn Column(int ordinal);

    /// <summary>Moves to the next row; <see langword="false" /> when there is none, or when the driver stopped and the module says why afterwards.</summary>
    protected abstract ValueTask<bool> NextAsync(CancellationToken cancellationToken);

    /// <summary>The cell at <paramref name="ordinal" /> of the row the driver is on, formatted and capped.</summary>
    protected abstract ValueTask<SqlCell> ReadCellAsync(int ordinal, SqlResultColumn column, CancellationToken cancellationToken);

    /// <summary>The row the driver is on: each of its cells. A module overrides it for what it reads of a row as a whole.</summary>
    /// <param name="columns">The result's columns.</param>
    /// <param name="index">The row's place in the result, from zero.</param>
    /// <param name="cancellationToken">The token.</param>
    protected virtual async ValueTask<SqlCell[]> ReadRowAsync(IReadOnlyList<SqlResultColumn> columns, int index, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(columns);

        SqlCell[] cells = new SqlCell[columns.Count];

        for (int i = 0; i < cells.Length; i++)
        {
            cells[i] = await ReadCellAsync(i, columns[i], cancellationToken).ConfigureAwait(false);
        }

        return cells;
    }
}

/// <summary>What a <see cref="ConsoleCursor" /> read.</summary>
/// <param name="Columns">The result's columns.</param>
/// <param name="Rows">The rows, at most as many as the cap.</param>
/// <param name="Truncated">Whether there was a row past the cap.</param>
internal readonly record struct ConsoleRows(IReadOnlyList<SqlResultColumn> Columns, IReadOnlyList<IReadOnlyList<SqlCell>> Rows, bool Truncated);
