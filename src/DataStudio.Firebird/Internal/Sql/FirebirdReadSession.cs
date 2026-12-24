using System.Data;
using System.Data.Common;

using FirebirdSql.Data.FirebirdClient;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>
/// One read of the studio's (D58): commands bound to the call's read-only transaction and its time limit, and what the server is. It gives neither the connection nor the
/// transaction, and nothing on it commits.
/// </summary>
/// <remarks>
/// No token of a caller's reaches the provider from here (see <see cref="FirebirdReader" />): the commands and the rows look at it, and at the read's own, before a
/// statement and before a row, and hand the provider none.
/// </remarks>
internal sealed class FirebirdReadSession
{
    private readonly FbConnection connection;
    private readonly FbTransaction transaction;
    private readonly Func<int> secondsLeft;
    private readonly CancellationToken limit;
    private readonly Action<FbCommand> running;
    private readonly List<FirebirdReadCommand> commands = [];

    internal FirebirdReadSession(
        FbConnection connection,
        FbTransaction transaction,
        Func<int> secondsLeft,
        Version serverVersion,
        Version odsVersion,
        Action<FbCommand> running,
        CancellationToken limit)
    {
        this.connection = connection;
        this.transaction = transaction;
        this.secondsLeft = secondsLeft;
        this.limit = limit;
        this.running = running;
        ServerVersion = serverVersion;
        OdsVersion = odsVersion;
    }

    /// <summary>The server's version.</summary>
    public Version ServerVersion { get; }

    /// <summary>The database's on-disk structure version.</summary>
    public Version OdsVersion { get; }

    /// <summary>Whether the server is of major version <paramref name="major" /> or later.</summary>
    /// <param name="major">The major version.</param>
    public bool IsAtLeast(int major) => ServerVersion.Major >= major;

    /// <summary>A command of this read, in its transaction and under its limit. The read disposes it.</summary>
    /// <param name="sql">The statement: the studio's own, or a visitor's that <see cref="FirebirdStatementCheck" /> passed.</param>
    public FirebirdReadCommand CreateCommand(string sql)
    {
        ArgumentException.ThrowIfNullOrEmpty(sql);

        FbCommand command = new(sql, connection, transaction);
        FirebirdReadCommand created = new(command, secondsLeft, running, limit);
        commands.Add(created);
        return created;
    }

    internal async ValueTask CloseAsync()
    {
        foreach (FirebirdReadCommand command in commands)
        {
            await command.CloseAsync().ConfigureAwait(false);
        }

        commands.Clear();
    }
}

/// <summary>
/// One command of a <see cref="FirebirdReadSession" />. It does not start once the read is to stop or the token given is cancelled, and there is no way from it to the
/// connection or the transaction. There is no way to run it for its effect either: it reads.
/// </summary>
internal sealed class FirebirdReadCommand
{
    private readonly FbCommand command;
    private readonly Func<int> secondsLeft;
    private readonly CancellationToken limit;
    private readonly Action<FbCommand> running;
    private DbDataReader? reader;

    internal FirebirdReadCommand(FbCommand command, Func<int> secondsLeft, Action<FbCommand> running, CancellationToken limit)
    {
        this.command = command;
        this.secondsLeft = secondsLeft;
        this.limit = limit;
        this.running = running;
    }

    /// <summary>Binds <paramref name="value" /> to <paramref name="name" />: how every value of the studio's own statements is carried (hard rule 4).</summary>
    /// <param name="name">The parameter's name as the statement spells it: <c>@name</c>.</param>
    /// <param name="value">The value, or <see langword="null" />.</param>
    public FirebirdReadCommand AddParameter(string name, object? value)
    {
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return this;
    }

    /// <summary>Runs the statement and gives its rows. They are closed with the read.</summary>
    /// <param name="cancellationToken">Looked at before the statement starts.</param>
    public async Task<FirebirdRows> ExecuteReaderAsync(CancellationToken cancellationToken)
    {
        Start(cancellationToken);
        reader = await command.ExecuteReaderAsync(CancellationToken.None).ConfigureAwait(false);
        return new FirebirdRows(reader, limit);
    }

    /// <summary>Runs the statement and gives every row of it, each as <paramref name="read" /> makes it: the one loop of the module's reads.</summary>
    /// <param name="read">What a row becomes.</param>
    /// <param name="cancellationToken">Looked at before the statement starts, and before every row.</param>
    public async Task<List<T>> ListAsync<T>(Func<FirebirdRows, T> read, CancellationToken cancellationToken)
    {
        FirebirdRows rows = await ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        List<T> list = [];

        while (await rows.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(read(rows));
        }

        return list;
    }

    /// <summary>Runs the statement and gives the first value of its first row.</summary>
    /// <param name="cancellationToken">Looked at before the statement starts.</param>
    public async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
    {
        Start(cancellationToken);
        return await command.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>The columns of the statement, which is prepared and not run: the name of each one's type, and what the provider reads it as.</summary>
    /// <param name="cancellationToken">Looked at before the statement is prepared.</param>
    public async Task<IReadOnlyList<(string TypeName, Type Type)>> ColumnTypesAsync(CancellationToken cancellationToken)
    {
        Start(cancellationToken);
        DbDataReader described = await command.ExecuteReaderAsync(CommandBehavior.SchemaOnly, CancellationToken.None).ConfigureAwait(false);

        await using (described.ConfigureAwait(false))
        {
            return [.. Enumerable.Range(0, described.FieldCount).Select(i => (described.GetDataTypeName(i), described.GetFieldType(i)))];
        }
    }

    /// <summary>The server's plan of the statement, which is prepared and never run.</summary>
    /// <param name="explained">Whether the explained form is asked for, which servers from 3.0 give.</param>
    /// <param name="cancellationToken">Looked at before the statement is prepared.</param>
    public async Task<string> PlanAsync(bool explained, CancellationToken cancellationToken)
    {
        Start(cancellationToken);
        await command.PrepareAsync(CancellationToken.None).ConfigureAwait(false);

        return explained
            ? await command.GetCommandExplainedPlanAsync(CancellationToken.None).ConfigureAwait(false)
            : await command.GetCommandPlanAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>What comes before every statement: neither token is cancelled, and the server is given what is left of the time limit (from 4.0; 3.0 ignores it).</summary>
    private void Start(CancellationToken cancellationToken)
    {
        limit.ThrowIfCancellationRequested();
        cancellationToken.ThrowIfCancellationRequested();
        command.CommandTimeout = secondsLeft();
        running(command);
    }

    internal async ValueTask CloseAsync()
    {
        try
        {
            if (reader is not null)
            {
                await reader.DisposeAsync().ConfigureAwait(false);
            }

            await command.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The read is over and its connection is closed next, which frees whatever a cancelled command left behind.
        }
    }
}
