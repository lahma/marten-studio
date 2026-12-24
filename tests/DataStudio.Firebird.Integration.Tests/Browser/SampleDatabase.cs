using System.Globalization;

using FirebirdSql.Data.FirebirdClient;

namespace DataStudio.Firebird.Integration.Tests.Browser;

/// <summary>
/// The test's own view of the sample's databases, to hold the walk to "a read never writes": what the sequences stand at, how many rows the tables hold and how many relations
/// there are. Its connections ask for no database triggers, so that looking writes nothing either.
/// </summary>
/// <param name="host">The sample server's host.</param>
/// <param name="port">Its port.</param>
internal sealed class SampleDatabase(string host, int port)
{
    private const string Demo = "/var/lib/firebird/data/demo.fdb";

    /// <summary>The sample server, from the <c>host:port</c> the sample's banner says.</summary>
    public static SampleDatabase At(string address)
    {
        int colon = address.LastIndexOf(':');
        return new SampleDatabase(address[..colon], int.Parse(address.AsSpan(colon + 1), CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// One line that changes when anything the walk could reach was written. <c>CONNECTION_LOG</c> is left out of the row counts, since the console's login fires the trigger
    /// that writes it (D58); what it must not hold is a row of the studio's connections as the owner, which turn the database's triggers off.
    /// </summary>
    public async Task<string> StateAsync() =>
        await ScalarAsync(
            """
            select gen_id(SEQ_SALES_ORDER, 0) || '/' || gen_id(SEQ_INVOICE_NUMBER, 0) || '/' || gen_id(SEQ_INVOICE_PREVIEW, 0) || '/' || gen_id(SEQ_TICKET_POSITION, 0)
              || '/' || (select count(*) from CUSTOMER) || '/' || (select count(*) from SALES_ORDER) || '/' || (select count(*) from INVOICE)
              || '/' || (select count(*) from AUDIT_NOTE) || '/' || (select count(*) from SCHEMA_LOG)
              || '/' || (select count(*) from rdb$relations) || '/' || (select count(*) from rdb$formats)
              || '/' || (select count(*) from CONNECTION_LOG where USER_NAME = 'DEMO' and CLIENT_PROCESS = 'Data Studio')
            from rdb$database
            """);

    private async Task<string> ScalarAsync(string sql)
    {
        FbConnectionStringBuilder builder = new()
        {
            DataSource = host,
            Port = port,
            Database = Demo,
            UserID = "DEMO",
            Password = "demo",
            Charset = "UTF8",
            Pooling = false,
            NoDatabaseTriggers = true,
        };

        await using FbConnection connection = new(builder.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using FbCommand command = new(sql, connection);
        return Convert.ToString(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken), CultureInfo.InvariantCulture)!;
    }
}
