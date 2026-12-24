using System.Globalization;

using FirebirdSql.Data.FirebirdClient;
using FirebirdSql.Data.Services;

namespace DataStudio.Sample.Firebird.Demo;

/// <summary>Makes the demo databases when they are not there, and leaves alone what is not the sample's.</summary>
internal static class DemoSeeder
{
    /// <summary>The page size of the databases the sample makes.</summary>
    private const int PageSize = 8192;

    /// <summary>The largest network packet, which is also the size of a blob's segment: the large blob goes in a quarter of the round trips.</summary>
    private const int PacketSize = 32_767;

    /// <summary>
    /// Alterations of <c>LEGACY_SETTINGS</c> that each add a record format: a column added and a column dropped, a hundred times. A table may have 255.
    /// </summary>
    private const int ColumnsAddedAndDropped = 100;

    /// <summary>Makes the main database and seeds it, unless it is the sample's already.</summary>
    /// <param name="connectionString">The owner's connection string.</param>
    /// <param name="events">The rows of the largest table.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>Whether the database is the sample's: <see langword="false" /> when it holds tables the sample did not make, and nothing was written.</returns>
    public static async Task<bool> EnsureMainAsync(string connectionString, int events, CancellationToken cancellationToken)
    {
        await using FbConnection connection = await OpenOrCreateAsync(connectionString, cancellationToken);

        if (await StateAsync(connection, cancellationToken) is { } state)
        {
            return state;
        }

        // The load writes some hundred thousand pages, and each one is flushed to the disk while forced writes are on: they are off until the rows are in, then as they were.
        await SetForcedWritesAsync(connectionString, false, cancellationToken);

        string path = connection.Database;
        int slash = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
        string externalFile = path[..(slash + 1)] + "price_feed.dat";
        int major = await MajorVersionAsync(connection, cancellationToken);

        await ExecuteAllAsync(connection, DemoSchema.Core(externalFile), cancellationToken);

        if (major >= 4)
        {
            await ExecuteAllAsync(connection, DemoSchema.SinceFirebird4, cancellationToken);
        }

        await DemoData.WriteAsync(connection, events, cancellationToken);
        await WriteExternalRowsAsync(connection, cancellationToken);

        if (major >= 4)
        {
            await DemoData.WriteSinceFirebird4Async(connection, cancellationToken);
        }

        await ExecuteAllAsync(connection, DemoSchema.Indexes, cancellationToken);

        if (major >= 5)
        {
            await ExecuteAsync(connection, DemoSchema.PartialIndex, cancellationToken);
        }

        await RefreshStatisticsAsync(connection, cancellationToken);
        await ExecuteAllAsync(connection, DemoSchema.Programs, cancellationToken);
        await AlterManyTimesAsync(connection, cancellationToken);
        await ExecuteAllAsync(connection, DemoSchema.Finish, cancellationToken);
        await SetForcedWritesAsync(connectionString, true, cancellationToken);
        await ExecuteAsync(connection, "comment on database is '" + DemoSchema.Marker + "'", cancellationToken);

        return true;
    }

    /// <summary>Makes the second, small database, unless it is there.</summary>
    /// <returns>Whether the database is the sample's.</returns>
    public static async Task<bool> EnsureReportingAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using FbConnection connection = await OpenOrCreateAsync(connectionString, cancellationToken);

        if (await StateAsync(connection, cancellationToken) is { } state)
        {
            return state;
        }

        await ExecuteAllAsync(connection, DemoSchema.Reporting, cancellationToken);
        await DemoData.WriteReportingAsync(connection, cancellationToken);
        await ExecuteAsync(connection, "comment on database is '" + DemoSchema.Marker + "'", cancellationToken);

        return true;
    }

    /// <summary>Grants <paramref name="user" /> select, and nothing else, on every table and view of the database, in one round trip.</summary>
    /// <param name="connectionString">The owner's connection string.</param>
    /// <param name="user">A regular identifier, a constant of the sample's.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    public static async Task GrantSelectAsync(string connectionString, string user, CancellationToken cancellationToken)
    {
        await using FbConnection connection = await OpenAsync(connectionString, cancellationToken);
        await ExecuteAsync(
            connection,
            $"""
            execute block as
            declare NAME varchar(63);
            begin
              for select trim(rdb$relation_name) from rdb$relations where coalesce(rdb$system_flag, 0) = 0 into :NAME do
                execute statement 'grant select on "' || replace(NAME, '"', '""') || '" to user {user}';
            end
            """.Replace("\r\n", "\n", StringComparison.Ordinal),
            cancellationToken);
    }

    /// <summary>
    /// <see langword="true" /> for a database the sample made, <see langword="false" /> for one with tables of somebody else's, and <see langword="null" /> for an empty one,
    /// which the sample may seed.
    /// </summary>
    private static async Task<bool?> StateAsync(FbConnection connection, CancellationToken cancellationToken)
    {
        await using FbCommand marker = new("select rdb$description from rdb$database", connection);

        if (await marker.ExecuteScalarAsync(cancellationToken) is string said && said == DemoSchema.Marker)
        {
            return true;
        }

        await using FbCommand relations = new("select count(*) from rdb$relations where coalesce(rdb$system_flag, 0) = 0", connection);

        return Convert.ToInt64(await relations.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) == 0 ? null : false;
    }

    /// <summary>The external table's rows, when the server lets this database write its file; a server that does not is not a failure of the demo.</summary>
    private static async Task WriteExternalRowsAsync(FbConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            await ExecuteAsync(
                connection,
                """
                execute block as
                declare I int = 1;
                begin
                  while (I <= 20) do
                  begin
                    insert into EXT_PRICE_FEED (SKU, PRICE, EOL)
                    values ('SKU-' || lpad(cast(:I as varchar(10)), 5, '0'), cast(5 + mod(:I * 13, 190) + 0.50 as varchar(12)), ascii_char(10));
                    I = I + 1;
                  end
                end
                """,
                cancellationToken);
        }
        catch (FbException exception)
        {
            Console.WriteLine("Data Studio Firebird sample: the external table stays empty (" + exception.Message.ReplaceLineEndings(" ") + ").");
        }
    }

    /// <summary>The indexes made before the rows (keys and unique ones) still say the selectivity of an empty table.</summary>
    private static Task RefreshStatisticsAsync(FbConnection connection, CancellationToken cancellationToken) =>
        ExecuteAsync(
            connection,
            """
            execute block as
            declare NAME varchar(63);
            begin
              for select trim(rdb$index_name) from rdb$indices where coalesce(rdb$system_flag, 0) = 0 and coalesce(rdb$index_inactive, 0) = 0 into :NAME do
                execute statement 'set statistics index "' || replace(NAME, '"', '""') || '"';
            end
            """,
            cancellationToken);

    /// <summary>
    /// Each alteration is committed, and each makes a new record format. Rows written between them keep old ones alive. The server runs the loop itself, each statement in a
    /// transaction of its own, so that two hundred alterations are one round trip.
    /// </summary>
    private static async Task AlterManyTimesAsync(FbConnection connection, CancellationToken cancellationToken)
    {
        await ExecuteAsync(connection, "insert into LEGACY_SETTINGS (SETTING_KEY, SETTING_VALUE) values ('currency', 'EUR')", cancellationToken);
        await ExecuteAsync(
            connection,
            string.Create(
                CultureInfo.InvariantCulture,
                $"""
                execute block as
                declare I int = 1;
                begin
                  while (I <= {ColumnsAddedAndDropped}) do
                  begin
                    execute statement 'alter table LEGACY_SETTINGS add OPTION_' || :I || ' varchar(10)' with autonomous transaction;
                    execute statement 'alter table LEGACY_SETTINGS drop OPTION_' || :I with autonomous transaction;
                    I = I + 1;
                  end
                end
                """),
            cancellationToken);
        await ExecuteAsync(connection, "insert into LEGACY_SETTINGS (SETTING_KEY, SETTING_VALUE) values ('rounding', 'half-even')", cancellationToken);
    }

    /// <summary>Forced writes are a property of the database, set through the server's services; a login that may not set them leaves them as they are.</summary>
    private static async Task SetForcedWritesAsync(string connectionString, bool on, CancellationToken cancellationToken)
    {
        try
        {
            FbConfiguration configuration = new() { ConnectionString = connectionString };
            await configuration.SetForcedWritesAsync(on, cancellationToken);
        }
        catch (FbException exception)
        {
            Console.WriteLine("Data Studio Firebird sample: forced writes are left as they are (" + exception.Message.ReplaceLineEndings(" ") + ").");
        }
    }

    private static async Task<FbConnection> OpenAsync(string connectionString, CancellationToken cancellationToken)
    {
        FbConnectionStringBuilder builder = new(connectionString) { Pooling = false, PacketSize = PacketSize };

        if (string.IsNullOrEmpty(builder.Charset) || string.Equals(builder.Charset, "NONE", StringComparison.OrdinalIgnoreCase))
        {
            builder.Charset = "UTF8";
        }

        FbConnection connection = new(builder.ConnectionString);

        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task<FbConnection> OpenOrCreateAsync(string connectionString, CancellationToken cancellationToken)
    {
        try
        {
            return await OpenAsync(connectionString, cancellationToken);
        }
        catch (FbException missing)
        {
            FbConnectionStringBuilder builder = new(connectionString) { Pooling = false, Charset = "UTF8" };

            try
            {
                await FbConnection.CreateDatabaseAsync(builder.ConnectionString, PageSize, forcedWrites: true, overwrite: false, cancellationToken);
            }
            catch (FbException exception)
            {
                throw new InvalidOperationException(
                    "The database " + builder.Database + " could not be opened (" + missing.Message.ReplaceLineEndings(" ") + ") and could not be created ("
                    + exception.Message.ReplaceLineEndings(" ") + ").",
                    exception);
            }

            return await OpenAsync(connectionString, cancellationToken);
        }
    }

    private static async Task<int> MajorVersionAsync(FbConnection connection, CancellationToken cancellationToken)
    {
        await using FbCommand command = new("select rdb$get_context('SYSTEM', 'ENGINE_VERSION') from rdb$database", connection);
        string version = (string) (await command.ExecuteScalarAsync(cancellationToken))!;

        return Version.Parse(version).Major;
    }

    private static async Task ExecuteAllAsync(FbConnection connection, IReadOnlyList<string> statements, CancellationToken cancellationToken)
    {
        foreach (string statement in statements)
        {
            await ExecuteAsync(connection, statement, cancellationToken);
        }
    }

    /// <summary>One statement, committed on its own.</summary>
    private static async Task ExecuteAsync(FbConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using FbCommand command = new(sql, connection);
        command.CommandTimeout = 600;

        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (FbException exception)
        {
            throw new InvalidOperationException("The demo statement failed: " + exception.Message.ReplaceLineEndings(" ") + Environment.NewLine + sql, exception);
        }
    }
}
