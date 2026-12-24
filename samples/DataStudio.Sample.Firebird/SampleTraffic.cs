using FirebirdSql.Data.FirebirdClient;

namespace DataStudio.Sample.Firebird;

/// <summary>
/// What keeps the demo database busy while the sample runs, so that the Monitoring page has something to show: two connections reading, one updating, one scanning the largest
/// table, and one holding a transaction open for as long as the sample runs, behind which the updated rows' old versions pile up. <c>Sample:Traffic=false</c> leaves it out.
/// </summary>
/// <remarks>
/// Each job signs its connection with an application name of its own (the monitoring tables show it), and one that fails - a server restarted under it, say - waits and starts
/// again, so that the demo's traffic never takes the sample down.
/// </remarks>
internal sealed partial class SampleTraffic(SampleTrafficTarget target, ILogger<SampleTraffic> logger) : BackgroundService
{
    /// <summary>The job whose transaction stays open.</summary>
    public const string ExportJob = "nightly-export";

    private static readonly TimeSpan RestartDelay = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        KeepRunningAsync(ExportJob, HoldExportTransactionAsync, stoppingToken),
        KeepRunningAsync("balance-updater", UpdateBalancesAsync, stoppingToken),
        KeepRunningAsync("report-builder", ScanEventsAsync, stoppingToken),
        KeepRunningAsync("shop-web-1", (connection, token) => ReadOrdersAsync(connection, TimeSpan.FromMilliseconds(400), token), stoppingToken),
        KeepRunningAsync("shop-web-2", (connection, token) => ReadOrdersAsync(connection, TimeSpan.FromMilliseconds(900), token), stoppingToken));

    private async Task KeepRunningAsync(string job, Func<FbConnection, CancellationToken, Task> work, CancellationToken stoppingToken)
    {
        FbConnectionStringBuilder builder = new(target.ConnectionString) { ApplicationName = job, Pooling = false };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using FbConnection connection = new(builder.ConnectionString);
                await connection.OpenAsync(stoppingToken);
                await work(connection, stoppingToken);
            }
            catch (Exception) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                LogJobFailed(logger, exception, job);

                try
                {
                    await Task.Delay(RestartDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>A snapshot transaction that reads once and then stays open: what an export that somebody forgot looks like.</summary>
    private static async Task HoldExportTransactionAsync(FbConnection connection, CancellationToken cancellationToken)
    {
        FbTransactionOptions options = new()
        {
            TransactionBehavior = FbTransactionBehavior.Concurrency | FbTransactionBehavior.Read | FbTransactionBehavior.Wait,
        };

        await using FbTransaction transaction = await connection.BeginTransactionAsync(options, cancellationToken);

        await using (FbCommand name = new("select rdb$set_context('USER_TRANSACTION', 'job', '" + ExportJob + "') from rdb$database", connection, transaction))
        {
            await name.ExecuteScalarAsync(cancellationToken);
        }

        await using (FbCommand read = new("select count(*) from SALES_ORDER", connection, transaction))
        {
            await read.ExecuteScalarAsync(cancellationToken);
        }

        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
    }

    /// <summary>A few rows updated again and again, each update committed.</summary>
    private static async Task UpdateBalancesAsync(FbConnection connection, CancellationToken cancellationToken)
    {
        using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(250));
        int customer = 0;

        await using FbCommand update = new("update CUSTOMER_BALANCE set BALANCE = mod(BALANCE + 7, 900), UPDATED_AT = current_timestamp where CUSTOMER_ID between @from and @from + 4", connection);
        update.Parameters.Add("@from", FbDbType.BigInt);

        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            customer = (customer + 5) % 100;
            update.Parameters["@from"].Value = (long) customer + 1;
            await update.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    /// <summary>A full scan of the largest table with an expression no index helps, every few seconds.</summary>
    private static async Task ScanEventsAsync(FbConnection connection, CancellationToken cancellationToken)
    {
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(4));

        await using FbCommand scan = new(
            "select count(*) from EVENT_LOG where upper(PAYLOAD) similar to '%(APP|TILL)' and lower(PAYLOAD) containing 'event 1'",
            connection);
        scan.CommandTimeout = 120;

        do
        {
            await scan.ExecuteScalarAsync(cancellationToken);
        }
        while (await timer.WaitForNextTickAsync(cancellationToken));
    }

    private static async Task ReadOrdersAsync(FbConnection connection, TimeSpan every, CancellationToken cancellationToken)
    {
        using PeriodicTimer timer = new(every);
        long customer = 0;

        await using FbCommand orders = new("select count(*), coalesce(sum(TOTAL), 0) from V_ORDER_TOTALS where CUSTOMER_ID = @customer", connection);
        orders.Parameters.Add("@customer", FbDbType.BigInt);

        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            customer = (customer + 137) % DemoCustomers;
            orders.Parameters["@customer"].Value = customer + 1;

            await using System.Data.Common.DbDataReader reader = await orders.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
        }
    }

    private const long DemoCustomers = Demo.DemoData.Customers;

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "The sample's {Job} traffic failed and starts again in a few seconds.")]
    private static partial void LogJobFailed(ILogger logger, Exception exception, string job);
}

/// <summary>The database the sample's traffic keeps busy.</summary>
/// <param name="ConnectionString">The application's connection string.</param>
internal sealed record SampleTrafficTarget(string ConnectionString)
{
    /// <summary>Never the connection string: it holds a password.</summary>
    public override string ToString() => "SampleTrafficTarget";
}
