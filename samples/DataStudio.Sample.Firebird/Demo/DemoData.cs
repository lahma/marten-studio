using System.Globalization;
using System.Security.Cryptography;

using FirebirdSql.Data.FirebirdClient;

namespace DataStudio.Sample.Firebird.Demo;

/// <summary>
/// The demo's rows. The many are written by the server, in <c>EXECUTE BLOCK</c> loops, so that two hundred thousand of them take seconds; the few that PSQL cannot write - arrays,
/// a large blob - are sent from here. Every value comes of the row's number, so two runs make the same database.
/// </summary>
internal static class DemoData
{
    /// <summary>The customers of the main database.</summary>
    public const int Customers = 2_000;

    private const int Products = 200;
    private const int Orders = 10_000;
    private const int EventsPerBlock = 50_000;

    /// <summary>The large blob is a chunk of this size, doubled <see cref="Doublings" /> times: 20 MB.</summary>
    private const int ChunkBytes = 20 * 1024;

    private const int Doublings = 10;

    /// <summary>Writes the rows of the main database, the largest table last.</summary>
    /// <param name="connection">An open connection of the owner's.</param>
    /// <param name="events">The rows of <c>EVENT_LOG</c>.</param>
    /// <param name="cancellationToken">Cancels the writing.</param>
    public static async Task WriteAsync(FbConnection connection, int events, CancellationToken cancellationToken)
    {
        foreach (string block in Blocks(events))
        {
            await ExecuteAsync(connection, block, cancellationToken);
        }

        await WriteArraysAsync(connection, cancellationToken);
        await WriteMediaAsync(connection, cancellationToken);
    }

    /// <summary>What Firebird 4.0 added has its rows too.</summary>
    public static Task WriteSinceFirebird4Async(FbConnection connection, CancellationToken cancellationToken) =>
        ExecuteAsync(
            connection,
            """
            execute block as
            declare I int = 0;
            declare BASE timestamp with time zone = timestamp '2026-01-01 09:00:00 Europe/Helsinki';
            begin
              while (I < 500) do
              begin
                insert into EXCHANGE_RATE (PAIR, QUOTED_AT, RATE, SPREAD, VOLUME, MARKET_CLOSES)
                values (case mod(:I, 3) when 0 then 'EURUSD' when 1 then 'EURSEK' else 'GBPEUR' end,
                        dateadd(:I hour to :BASE),
                        cast('1.0876543210987654321098765432109876' as decfloat(34)) + cast(mod(:I, 97) as decfloat(34)) / 10000,
                        cast('0.000125' as decfloat(16)) * (1 + mod(:I, 5)),
                        case when :I = 7 then cast('170141183460469231731687303715884105727' as int128) else cast(:I as int128) * 1000000000000 end,
                        time '17:30:00 Europe/London');
                I = I + 1;
              end
            end
            """,
            cancellationToken);

    /// <summary>The rows of the small reporting database.</summary>
    public static Task WriteReportingAsync(FbConnection connection, CancellationToken cancellationToken) =>
        ExecuteAsync(
            connection,
            """
            execute block as
            declare I int = 0;
            begin
              insert into REGION (CODE, NAME) values ('NO', 'Nordics');
              insert into REGION (CODE, NAME) values ('CE', 'Central Europe');
              insert into REGION (CODE, NAME) values ('UK', 'British Isles');
              while (I < 90) do
              begin
                insert into DAILY_SALES (SALES_DAY, REGION_CODE, ORDER_COUNT, REVENUE)
                select dateadd(-:I day to current_date), CODE, 10 + mod(:I * 7, 40), (10 + mod(:I * 7, 40)) * 41.50 from REGION;
                I = I + 1;
              end
            end
            """,
            cancellationToken);

    private static IEnumerable<string> Blocks(int events)
    {
        yield return """
            execute block as
            begin
              insert into COUNTRY (CODE, NAME, CURRENCY) values ('FI', 'Finland', 'EUR');
              insert into COUNTRY (CODE, NAME, CURRENCY) values ('SE', 'Sweden', 'SEK');
              insert into COUNTRY (CODE, NAME, CURRENCY) values ('DE', 'Germany', 'EUR');
              insert into COUNTRY (CODE, NAME, CURRENCY) values ('EE', 'Estonia', 'EUR');
              insert into COUNTRY (CODE, NAME, CURRENCY) values ('GB', 'United Kingdom', 'GBP');
              insert into COUNTRY (CODE, NAME, CURRENCY) values ('FR', 'France', 'EUR');
            end
            """;

        yield return Text(
            """
            execute block as
            declare I int = 1;
            begin
              while (I <= {0}) do
              begin
                insert into CUSTOMER (ID, EXTERNAL_ID, NAME, EMAIL, COUNTRY_CODE, REFERRED_BY, IS_ACTIVE, NOTES, CREATED_AT)
                values (:I,
                        char_to_uuid('00000000-0000-4000-8000-' || lpad(cast(:I as varchar(12)), 12, '0')),
                        case mod(:I, 8) when 0 then 'Aino' when 1 then 'Björn' when 2 then 'Chloé' when 3 then 'Dieter' when 4 then 'Elin' when 5 then 'Fiona' when 6 then 'Gunnar' else 'Héloïse' end
                          || ' ' || case mod(:I, 7) when 0 then 'Virtanen' when 1 then 'Lindqvist' when 2 then 'Müller' when 3 then 'Tamm' when 4 then 'Smith' when 5 then 'Dubois' else 'Nyström' end,
                        'customer' || :I || '@example.com',
                        case mod(:I, 6) when 0 then 'FI' when 1 then 'SE' when 2 then 'DE' when 3 then 'EE' when 4 then 'GB' else 'FR' end,
                        case when :I > 10 and mod(:I, 3) = 0 then :I / 10 else null end,
                        mod(:I, 17) <> 0,
                        case when mod(:I, 40) = 0 then 'Prefers delivery in the morning. ' || rpad('Called about a late parcel. ', 600, 'Called about a late parcel. ') else null end,
                        dateadd(-mod(:I * 37, 900) day to current_timestamp));
                I = I + 1;
              end
            end
            """,
            Customers);

        // The identity goes on from above the numbers given here. Firebird 3 and 4 count "restart with" differently, and a gap is harmless.
        yield return "alter table CUSTOMER alter column ID restart with 100000";

        yield return Text(
            """
            execute block as
            declare I int = 1;
            begin
              while (I <= {0}) do
              begin
                insert into PRODUCT (SKU, NAME, UNIT_PRICE, STOCK, DESCRIPTION)
                values ('SKU-' || lpad(cast(:I as varchar(10)), 5, '0'),
                        case mod(:I, 5) when 0 then 'Kettle' when 1 then 'Lantern' when 2 then 'Rucksack' when 3 then 'Compass' else 'Blanket' end || ' ' || :I,
                        5 + mod(:I * 13, 190) + 0.50,
                        mod(:I * 7, 300),
                        case when mod(:I, 10) = 0 then 'A sturdy piece of equipment, tested north of the Arctic Circle.' else null end);
                I = I + 1;
              end
            end
            """,
            Products);

        yield return Text(
            """
            execute block as
            declare I int = 1;
            declare N smallint;
            declare WANTED smallint;
            begin
              while (I <= {0}) do
              begin
                insert into SALES_ORDER (ID, CUSTOMER_ID, STATUS, ORDERED_AT, NOTE)
                values (:I,
                        1 + mod(:I * 31, {1}),
                        case mod(:I, 10) when 0 then 'OPEN' when 1 then 'CANCELLED' when 2 then 'PAID' else 'SHIPPED' end,
                        dateadd(-mod(:I * 53, 525600) minute to current_timestamp),
                        case when mod(:I, 25) = 0 then 'Leave it at the back door' else null end);

                N = 1;
                WANTED = 1 + mod(:I, 4);
                while (N <= WANTED) do
                begin
                  insert into ORDER_LINE (ORDER_ID, LINE_NO, SKU, QUANTITY)
                  values (:I, :N, 'SKU-' || lpad(cast(1 + mod(:I * 3 + :N * 29, {2}) as varchar(10)), 5, '0'), 1 + mod(:I + :N, 3));
                  N = N + 1;
                end

                I = I + 1;
              end
            end
            """,
            Orders,
            Customers,
            Products);

        yield return "alter sequence SEQ_SALES_ORDER restart with 100000";

        yield return """
            execute block as
            declare O bigint;
            declare L smallint;
            declare Q integer;
            begin
              for select l.ORDER_ID, l.LINE_NO, l.QUANTITY from ORDER_LINE l join SALES_ORDER o on o.ID = l.ORDER_ID
                  where o.STATUS = 'SHIPPED' into :O, :L, :Q do
              begin
                insert into SHIPMENT_LINE (ORDER_ID, LINE_NO, SHIPMENT_NO, SHIPPED_AT, QUANTITY, CARRIER)
                values (:O, :L, 1, dateadd(-mod(:O, 400) day to current_timestamp), :Q,
                        case mod(:O, 3) when 0 then 'Posti' when 1 then 'PostNord' else 'DHL' end);
              end
            end
            """;

        yield return """
            execute block as
            declare O bigint;
            declare T decimal(18, 2);
            declare N bigint = 1000;
            begin
              for select o.ID, sum(l.LINE_TOTAL) from SALES_ORDER o join ORDER_LINE l on l.ORDER_ID = o.ID
                  where o.STATUS in ('PAID', 'SHIPPED') and mod(o.ID, 2) = 0 group by o.ID into :O, :T do
              begin
                N = N + 1;
                insert into INVOICE (INVOICE_NO, ORDER_ID, NET, ISSUED_ON) values (:N, :O, :T, dateadd(-mod(:O, 400) day to current_date));
              end
            end
            """;

        yield return "alter sequence SEQ_INVOICE_NUMBER restart with 100000";

        yield return """
            execute block as
            begin
              insert into CUSTOMER_BALANCE (CUSTOMER_ID, BALANCE, UPDATED_AT) select ID, mod(ID * 17, 900), current_timestamp from CUSTOMER where ID <= 100;

              insert into AUDIT_NOTE (NOTED_AT, AUTHOR, NOTE) values (current_timestamp, current_user, 'Prices reviewed for the winter');
              insert into AUDIT_NOTE (NOTED_AT, AUTHOR, NOTE) values (current_timestamp, current_user, 'Prices reviewed for the winter');
              insert into AUDIT_NOTE (NOTED_AT, AUTHOR, NOTE) values (current_timestamp, current_user, 'Carrier contract renewed');

              insert into TICKET (SUBJECT, OPENED_AT) values ('Parcel arrived open', dateadd(-3 day to current_timestamp));
              insert into TICKET (SUBJECT, OPENED_AT) values ('Invoice sent twice', dateadd(-2 day to current_timestamp));
              insert into TICKET (SUBJECT, OPENED_AT) values ('Wrong size delivered', dateadd(-1 day to current_timestamp));

              insert into "VehicleFleet" ("PlateNumber", "Model", "Mileage", "InService", "DriverId") values ('ABC-123', 'Van', 84211, true, 12);
              insert into "VehicleFleet" ("PlateNumber", "Model", "Mileage", "InService", "DriverId") values ('XYZ-789', 'Cargo bike', 1203, true, null);
              insert into "VehicleFleet" ("PlateNumber", "Model", "Mileage", "InService", "DriverId") values ('OLD-001', 'Truck', 401220, false, null);
            end
            """;

        for (int from = 1; from <= events; from += EventsPerBlock)
        {
            yield return Text(
                """
                execute block as
                declare I int = {0};
                begin
                  while (I <= {1}) do
                  begin
                    insert into EVENT_LOG (ID, CUSTOMER_ID, KIND, OCCURRED_AT, PAYLOAD)
                    values (:I,
                            1 + mod(:I * 37, {2}),
                            case mod(:I, 5) when 0 then 'viewed' when 1 then 'ordered' when 2 then 'paid' when 3 then 'shipped' else 'returned' end,
                            dateadd(-mod(:I * 13, 525600) minute to current_timestamp),
                            'Customer ' || (1 + mod(:I * 37, {2})) || ' event ' || :I || ' from the ' || case mod(:I, 3) when 0 then 'web shop' when 1 then 'app' else 'till' end);
                    I = I + 1;
                  end
                end
                """,
                from,
                Math.Min(events, from + EventsPerBlock - 1),
                Customers);
        }
    }

    /// <summary>Arrays have no literal and no PSQL form, so the first products get theirs from here.</summary>
    private static async Task WriteArraysAsync(FbConnection connection, CancellationToken cancellationToken)
    {
        await using FbTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using FbCommand command = new("update PRODUCT set TAGS = @tags, SIZES = @sizes where SKU = @sku", connection, transaction);
        command.Parameters.Add("@tags", FbDbType.Array);
        command.Parameters.Add("@sizes", FbDbType.Array);
        command.Parameters.Add("@sku", FbDbType.VarChar);

        for (int i = 1; i <= 25; i++)
        {
            command.Parameters["@tags"].Value = new[] { "outdoor", i % 2 == 0 ? "winter" : "summer", "gift" };
            command.Parameters["@sizes"].Value = new[] { i, i + 2, i + 4, i + 8 };
            command.Parameters["@sku"].Value = "SKU-" + i.ToString("D5", CultureInfo.InvariantCulture);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Binary blobs, one of them of 20 MB, with a checksum as 16 octets.</summary>
    /// <remarks>
    /// The large one is made by the server, which doubles a chunk sent once: sending 20 MB segment by segment takes half a minute over a container's port.
    /// </remarks>
    private static async Task WriteMediaAsync(FbConnection connection, CancellationToken cancellationToken)
    {
        (string Name, string Type, int Bytes)[] assets =
        [
            ("spring catalogue.pdf", "application/pdf", 48 * 1024),
            ("kettle.png", "image/png", 6 * 1024),
        ];

        Random random = new(20);

        await using FbTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using FbCommand command = new(
            """insert into "Media Asset" ("File Name", "ContentType", "Content", "Checksum", "UploadedAt") values (@name, @type, @content, @checksum, current_timestamp)""",
            connection,
            transaction);
        command.Parameters.Add("@name", FbDbType.VarChar);
        command.Parameters.Add("@type", FbDbType.VarChar);
        command.Parameters.Add("@content", FbDbType.Binary);
        command.Parameters.Add("@checksum", FbDbType.Binary);

        foreach ((string name, string type, int bytes) in assets)
        {
            byte[] content = new byte[bytes];
            random.NextBytes(content);

            command.Parameters["@name"].Value = name;
            command.Parameters["@type"].Value = type;
            command.Parameters["@content"].Value = content;
            command.Parameters["@checksum"].Value = SHA256.HashData(content)[..16];
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        byte[] chunk = new byte[ChunkBytes];
        random.NextBytes(chunk);

        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        for (int i = 0; i < 1 << Doublings; i++)
        {
            hash.AppendData(chunk);
        }

        await using FbCommand large = new(
            Text(
                """
                execute block (CHUNK blob sub_type binary = @chunk, CHECKSUM char(16) character set octets = @checksum) as
                declare CONTENT blob sub_type binary;
                declare I int = 0;
                begin
                  CONTENT = CHUNK;
                  while (I < {0}) do
                  begin
                    CONTENT = CONTENT || CONTENT;
                    I = I + 1;
                  end
                  insert into "Media Asset" ("File Name", "ContentType", "Content", "Checksum", "UploadedAt")
                  values ('warehouse walkthrough.mp4', 'video/mp4', :CONTENT, :CHECKSUM, current_timestamp);
                end
                """,
                Doublings),
            connection,
            transaction);
        large.Parameters.Add("@chunk", FbDbType.Binary).Value = chunk;
        large.Parameters.Add("@checksum", FbDbType.Binary).Value = hash.GetHashAndReset()[..16];
        await large.ExecuteNonQueryAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    private static string Text(string format, params object[] values) => string.Format(CultureInfo.InvariantCulture, format, values);

    private static async Task ExecuteAsync(FbConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using FbCommand command = new(sql, connection);
        command.CommandTimeout = 600;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
