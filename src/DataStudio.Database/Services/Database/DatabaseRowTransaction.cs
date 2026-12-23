using System.Data.Common;
using System.Globalization;

using DataStudio.Database.Internal.Sql;
using DataStudio.Database.Services.Query;

namespace DataStudio.Database.Services.Database;

/// <summary>A statement's command, bound and not yet run.</summary>
/// <param name="Execute">Runs it and gives its reader.</param>
/// <param name="Owned">What is disposed after that reader, or <see langword="null" /> where the call that made the command disposes it itself.</param>
internal readonly record struct RowCommand(Func<CancellationToken, Task<DbDataReader>> Execute, IAsyncDisposable? Owned = null)
{
    /// <summary>A provider's own command, disposed after its reader.</summary>
    /// <param name="command">The command.</param>
    public static RowCommand Of(DbCommand command) => new(command.ExecuteReaderAsync, command);
}

/// <summary>
/// The reads of one guarded call over a <see cref="DbDataReader" />: a page's rows (key, locator, sort value and cells, under the read's byte budget), one cell, a row's key
/// values and a scalar. It is one flow for every engine; what a module supplies is its command, how it reads a value and, for the reference checks, how one check is kept from
/// failing the others.
/// </summary>
/// <remarks>
/// <b>The loop hands its token to the reader, as any reader of the BCL takes one.</b> A module whose provider cannot be stopped by a token gives it a command and a reader that
/// keep the token to themselves; the loop still stops between rows.
/// </remarks>
/// <typeparam name="TCell">Where one cell's expressions are in the select list.</typeparam>
internal abstract class DatabaseRowTransaction<TCell> : IDatabaseRowTransaction
{
    /// <summary>A command for <paramref name="statement" />, on this call's connection and transaction, with its parameters bound.</summary>
    /// <param name="statement">The statement.</param>
    protected abstract RowCommand CreateCommand(RowSqlStatement<TCell> statement);

    /// <summary>A key column's or a locator's value as the text a cursor and a row's address carry.</summary>
    /// <param name="reader">The reader, on the row.</param>
    /// <param name="ordinal">The value's ordinal.</param>
    protected abstract string ReadKeyText(DbDataReader reader, int ordinal);

    /// <summary>A sort value's or a referencing value's text, or <see langword="null" /> for a NULL.</summary>
    /// <param name="reader">The reader, on the row.</param>
    /// <param name="ordinal">The value's ordinal.</param>
    protected abstract string? ReadValueText(DbDataReader reader, int ordinal);

    /// <summary>One cell of a page or of a row.</summary>
    /// <param name="reader">The reader, on the row.</param>
    /// <param name="cell">Where the cell's expressions are.</param>
    /// <param name="caps">The read's caps.</param>
    /// <param name="overBudget">Whether the read's byte budget is spent, so the cell keeps only <see cref="TableRowCaps.OverBudget" /> bytes.</param>
    protected abstract SqlCell ReadGridCell(DbDataReader reader, TCell cell, TableRowCaps caps, bool overBudget);

    /// <summary>One cell whole, into <paramref name="shell" />, from the statement <see cref="IDatabaseRowSource.BuildCell" /> built.</summary>
    /// <param name="reader">The reader, on the row.</param>
    /// <param name="cell">Where the cell's expressions are.</param>
    /// <param name="shell">The answer's frame.</param>
    /// <param name="cap">How many bytes to keep.</param>
    protected abstract TableCellValue ReadWholeCell(DbDataReader reader, TCell cell, TableCellValue shell, int cap);

    /// <inheritdoc />
    public async Task<RowPageRead> ReadRowsAsync(IRowStatement statement, TableRowCaps caps, CancellationToken cancellationToken)
    {
        RowSqlStatement<TCell> built = Built(statement);
        RowSqlLayout<TCell> layout = built.Layout;
        List<TableRow> rows = [];
        List<string?> sortValues = [];
        TableRowService.CellBudget budget = new(caps);

        RowCommand command = CreateCommand(built);
        await using IAsyncDisposable? owned = command.Owned;
        await using DbDataReader reader = await command.Execute(cancellationToken).ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();

            Dictionary<string, string>? key = null;

            if (layout.KeyOrdinals.Count > 0)
            {
                key = new Dictionary<string, string>(StringComparer.Ordinal);

                for (int i = 0; i < layout.KeyOrdinals.Count; i++)
                {
                    key[layout.KeyColumns[i]] = ReadKeyText(reader, layout.KeyOrdinals[i]);
                }
            }

            string? locator = layout.LocatorOrdinal >= 0 ? ReadKeyText(reader, layout.LocatorOrdinal) : null;

            // A NULL sort value is a NULL, not a key: the cursor says "from a NULL" by having none.
            sortValues.Add(layout.SortOrdinal >= 0 ? ReadValueText(reader, layout.SortOrdinal) : null);

            SqlCell[] cells = new SqlCell[layout.Cells.Count];

            for (int i = 0; i < cells.Length; i++)
            {
                cells[i] = budget.Keep(ReadGridCell(reader, layout.Cells[i], caps, budget.OverBudget));
            }

            rows.Add(new TableRow(key, locator, cells));
        }

        return new RowPageRead(rows, sortValues, budget.Shortened);
    }

    /// <inheritdoc />
    public async Task<TableCellValue> ReadCellAsync(IRowStatement statement, TableCellValue shell, int cap, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(shell);

        RowSqlStatement<TCell> built = Built(statement);

        RowCommand command = CreateCommand(built);
        await using IAsyncDisposable? owned = command.Owned;
        await using DbDataReader reader = await command.Execute(cancellationToken).ConfigureAwait(false);

        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadWholeCell(reader, built.Layout.Cells[0], shell, cap)
            : shell with { Found = false, Reason = "There is no row with that key - it may have been deleted or changed." };
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, string?>?> ReadKeyAsync(IRowStatement statement, IReadOnlyList<string> wanted, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wanted);

        RowSqlStatement<TCell> built = Built(statement);

        RowCommand command = CreateCommand(built);
        await using IAsyncDisposable? owned = command.Owned;
        await using DbDataReader reader = await command.Execute(cancellationToken).ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        Dictionary<string, string?> values = new(StringComparer.Ordinal);

        for (int i = 0; i < wanted.Count; i++)
        {
            // A NULL is a NULL: the references of a row say "points at nothing" by it.
            values[wanted[i]] = ReadValueText(reader, built.Layout.ValueOrdinals[i]);
        }

        return values;
    }

    /// <inheritdoc />
    public async Task<T> ScalarAsync<T>(IRowStatement statement, CancellationToken cancellationToken)
    {
        RowCommand command = CreateCommand(Built(statement));
        await using IAsyncDisposable? owned = command.Owned;
        await using DbDataReader reader = await command.Execute(cancellationToken).ConfigureAwait(false);

        object? value = await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? reader.GetValue(0) : null;

        return (T) Convert.ChangeType(value!, typeof(T), CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    public abstract Task<(bool Ok, T Value, TableRowError? Error)> TryScalarAsync<T>(
        IRowStatement statement,
        DatabaseGate gate,
        ReferenceBudget budget,
        CancellationToken cancellationToken);

    /// <inheritdoc />
    public abstract Task<bool> IsAboveThresholdAsync(string schema, string name, long threshold, CancellationToken cancellationToken);

    /// <inheritdoc />
    public abstract Task<(bool Ok, bool Value, TableRowError? Error)> TryIsAboveThresholdAsync(
        string schema,
        string name,
        long threshold,
        DatabaseGate gate,
        ReferenceBudget budget,
        CancellationToken cancellationToken);

    /// <summary>Whether <paramref name="statement" /> answers a row at all: how a bounded probe is asked.</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="cancellationToken">A token.</param>
    protected async Task<bool> HasRowAsync(RowSqlStatement<TCell> statement, CancellationToken cancellationToken)
    {
        RowCommand command = CreateCommand(statement);
        await using IAsyncDisposable? owned = command.Owned;
        await using DbDataReader reader = await command.Execute(cancellationToken).ConfigureAwait(false);

        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    private static RowSqlStatement<TCell> Built(IRowStatement statement) => (RowSqlStatement<TCell>) statement;
}
