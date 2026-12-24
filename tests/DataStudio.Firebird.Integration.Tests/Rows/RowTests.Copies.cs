using System.Collections.Concurrent;
using System.Globalization;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird.Integration.Tests.Rows;

/// <summary>
/// What a person copies: the statement of a row, for every type a key can have, as the only key column and inside a composite key. Each is checked as the console checks
/// it and run on a connection of its own; one of each table also goes through the console's own service. In the values, a string is SQL and every other value is bound.
/// </summary>
public abstract partial class RowTests
{
    [FirebirdFact]
    public async Task The_copied_statement_of_a_row_finds_that_row()
    {
        TestDatabase database = await server.CreateDatabaseAsync("copied");
        List<(string Type, object[] Values)> types = KeyTypes(server.Major);
        await SeedCopiesAsync(database.Owner, types);

        await using ConsoleHost console = await ConsoleHost.CreateAsync(database.Owner);
        using SemaphoreSlim consoleTurn = new(1);
        ConcurrentQueue<string> wrong = new();

        // The set a NONE column is read in decides how its statement is written, so those tables are read in two.
        IEnumerable<(int Type, string? None)> reads =
        [
            .. Enumerable.Range(0, types.Count).Select(static x => (x, (string?) null)),
            .. Enumerable.Range(0, types.Count).Where(x => types[x].Type.EndsWith("NONE", StringComparison.Ordinal)).Select(static x => (x, (string?) "WIN1252")),
        ];

        // A few at once: each row is its own reads.
        await Parallel.ForEachAsync(reads, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = Token }, async (read, _) =>
        {
            (string type, object[] values) = types[read.Type];
            await using RowStudio studio = await RowStudio.OpenAsync(database.Owner, options => options.NoneCharacterSet = read.None);

            foreach (string table in new[] { "S" + read.Type.ToString(CultureInfo.InvariantCulture), "C" + read.Type.ToString(CultureInfo.InvariantCulture) })
            {
                await CopyEveryRowAsync(
                    new Copying(studio, console, consoleTurn, database.Owner, wrong), table, type + " " + (read.None ?? "default") + " " + table, values);
            }
        });

        string.Join('\n', wrong.Order(StringComparer.Ordinal)).Should().BeEmpty();
    }

    /// <summary>What the copies of one table are tried with.</summary>
    private sealed record Copying(RowStudio Studio, ConsoleHost Console, SemaphoreSlim ConsoleTurn, string ConnectionString, ConcurrentQueue<string> Wrong);

    private static async Task CopyEveryRowAsync(Copying copying, string table, string what, object[] values)
    {
        (RowStudio studio, ConsoleHost console, SemaphoreSlim consoleTurn, string connectionString, ConcurrentQueue<string> wrong) = copying;
        bool consoleRan = false;
        FirebirdSqlText text = FirebirdSqlText.Instance;
        List<TableRow> rows = await WalkAsync(studio, table, new TableRowRequest());
        rows.Should().HaveCount(values.Length, what);

        foreach (TableRow row in rows)
        {
            // SEQ is the last column of both tables, and says which value the row was given.
            string seq = row.Cells[^1].Text;
            object value = values[int.Parse(seq, CultureInfo.InvariantCulture)];
            bool unwritable = value is float single && !float.IsFinite(single) || value is double wide && (!double.IsFinite(wide) || double.IsSubnormal(wide));
            string named = what + " row " + seq + " (" + Convert.ToString(value, CultureInfo.InvariantCulture) + ")";

            TableRowDetail detail = await studio.Rows.GetRowAsync(studio.Scope, Schema, table, row.Key!, Token);

            if (!detail.Found)
            {
                // A NaN equals nothing, itself included: no address opens its row.
                if (!(value is float f && float.IsNaN(f)) && !(value is double d && double.IsNaN(d)))
                {
                    wrong.Enqueue(named + ": the row page did not open it " + detail.Error?.Sentence);
                }

                continue;
            }

            string? statement = text.RowStatementOf(
                Schema, table, SqlKeyColumn.Of([.. row.Key!], [.. detail.Columns.Select(static x => x.Name)], detail.Cells));

            if (statement is null || unwritable)
            {
                if (statement is not null || !unwritable)
                {
                    wrong.Enqueue(named + ": " + (statement ?? "no statement"));
                }

                continue;
            }

            // The database holds tables alone, so the map of what reaches is empty.
            FirebirdCheckResult check = FirebirdStatementCheck.Check(statement, FirebirdReach.Close(FirebirdReachRows.Empty), hasConsoleLogin: false);

            if (!check.Allowed)
            {
                wrong.Enqueue(named + ": " + statement + " | " + check.Message);
                continue;
            }

            string? found = await FoundAsync(connectionString, statement, seq);

            if (found is null && !consoleRan)
            {
                consoleRan = true;
                // Only SEQ: the provider cannot read every type, so the console cannot show every row whole.
                await consoleTurn.WaitAsync(Token);
                SqlConsoleResult result;

                try
                {
                    result = await console.RunAsync("select SEQ from (" + statement + ")", cancellationToken: Token);
                }
                finally
                {
                    consoleTurn.Release();
                }

                found = result.Succeeded && result.Rows.Count == 1 && result.Rows[0][^1].Text == seq
                    ? null
                    : "the console: " + result.Rejection?.Message + result.Error + " " + result.Rows.Count.ToString(CultureInfo.InvariantCulture) + " rows";
            }

            if (found is not null)
            {
                wrong.Enqueue(named + ": " + statement + " | " + found);
            }
        }
    }

    /// <summary><see langword="null" /> where the statement finds the row <paramref name="seq" /> and no other, else what it did.</summary>
    private static async Task<string?> FoundAsync(string connectionString, string statement, string seq)
    {
        try
        {
            // The studio's connections say UTF8, and so does this one. A statement that fails can leave the provider's connection unusable.
            await using FbConnection connection = new(connectionString);
            await connection.OpenAsync(Token);
            // The provider cannot read every type it can compare, so only SEQ is read here; the console reads the statement whole.
            await using FbCommand command = new("select SEQ from (" + statement + ")", connection);
            await using FbDataReader reader = await command.ExecuteReaderAsync(Token);
            List<string> found = [];

            while (await reader.ReadAsync(Token))
            {
                found.Add(Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture)!);
            }

            return found.Count == 1 && found[0] == seq ? null : "found " + (found.Count == 0 ? "nothing" : string.Join(",", found));
        }
        catch (FbException exception)
        {
            return exception.Message.ReplaceLineEndings(" ");
        }
    }

    /// <summary>Every type a key can have, with its smallest and largest value, and an empty string and a quote where it holds one.</summary>
    private static List<(string Type, object[] Values)> KeyTypes(int major)
    {
        List<(string Type, object[] Values)> types =
        [
            ("smallint", ["-32768", "0", "32767"]),
            ("integer", ["-2147483648", "0", "2147483647"]),
            // Not the type's smallest value: beside 0, Firebird 5.0.4's own index loses it from a strict comparison.
            ("bigint", ["-9223372036854775807", "0", "9223372036854775807"]),
            ("numeric(18,4)", ["-99999999999999.9999", "0.0001", "99999999999999.9999"]),
            ("decimal(4,2)", ["-99.99", "0.01", "99.99"]),
            ("float", [-float.MaxValue, float.MaxValue, float.Epsilon, 0f, 0.1f, 1.1f, 16777217f, float.NaN, float.PositiveInfinity, float.NegativeInfinity]),
            ("double precision", [-double.MaxValue, double.MaxValue, double.Epsilon, 2.2250738585072014E-308, 0d, 0.1, 0.30000000000000004, Math.PI, 1e23, 1e-300, 1.2345678901234567E-300, -double.Epsilon, 6.02214076E-23, 1.6021766340000001E-19, -9.737314490479099, 5.073648562689148E-10, 5.737503022298916E+250, double.NaN, double.PositiveInfinity, double.NegativeInfinity]),
            ("boolean", ["false", "true"]),
            ("date", ["'0001-01-01'", "'9999-12-31'"]),
            ("time", ["'00:00:00.0000'", "'23:59:59.9999'"]),
            ("timestamp", ["'0001-01-01 00:00:00.0000'", "'9999-12-31 23:59:59.9999'"]),
            ("char(6)", ["''", "'a''b'", "'zzzzzz'", "'ä€'"]),
            ("varchar(40)", ["''", "'o''brien'", "'x''41'''", "'ä€'"]),
            ("varchar(20) character set WIN1252", ["''", "''''", "'ÿ€'"]),
            ("char(8) character set NONE", ["''", "cast(x'C4' as varchar(1) character set octets)", "cast(x'C3A4' as varchar(2) character set octets)", "cast(x'6100' as varchar(2) character set octets)", "'a''b'", "'zzzzzzzz'"]),
            ("varchar(20) character set NONE", ["''", "cast(x'C4D6' as varchar(2) character set octets)", "cast(x'C3A4' as varchar(2) character set octets)", "cast(x'FF' as varchar(1) character set octets)", "cast(x'00' as varchar(1) character set octets)", "'x''41'''", "'plain'"]),
            ("char(16) character set octets", ["x'00000000000000000000000000000000'", "x'20202020202020202020202020202020'", "x'41000000000000000000000000000000'", "x'FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF'"]),
            ("char(4) character set octets", ["x'00000000'", "x'41000000'", "x'FFFFFFFF'"]),
            // x'00' is the same key as x'': bytes are compared padded with zeros.
            ("varchar(16) character set octets", ["x''", "x'41'", "x'FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF'"]),
            // Longer than a grid cell shows, and shorter than a row's page keeps.
            ("varchar(600) character set octets", ["x'" + new string('A', 1000) + "'", "x'01'"]),
        ];

        if (major >= 4)
        {
            types.AddRange(
            [
                ("numeric(38,4)", ["-1234567890123456789012345678901234.5678", "0.0001", "1234567890123456789012345678901234.5678"]),
                ("int128", ["-170141183460469231731687303715884105728", "0", "170141183460469231731687303715884105727"]),
                ("decfloat(16)", ["cast('-9.999999999999999E+384' as decfloat(16))", "cast('1E-398' as decfloat(16))", "cast('9.999999999999999E+384' as decfloat(16))", "cast('-Infinity' as decfloat(16))", "cast('Infinity' as decfloat(16))"]),
                ("decfloat(34)", ["cast('-9.999999999999999999999999999999999E+6144' as decfloat(34))", "cast('1E-6176' as decfloat(34))", "cast('9.999999999999999999999999999999999E+6144' as decfloat(34))", "cast('-Infinity' as decfloat(34))", "cast('Infinity' as decfloat(34))"]),
                ("binary(4)", ["x'00000000'", "x'41000000'", "x'FFFFFFFF'"]),
                ("varbinary(16)", ["x''", "x'FFFF'"]),
                ("time with time zone", ["'00:00:00.0000 +00:00'", "'12:00:00.0000 Europe/Helsinki'", "'23:59:59.9999 +00:00'"]),
                // The two instants of an hour Helsinki repeats, and both ends.
                ("timestamp with time zone", ["'0001-01-01 00:00:00.0000 UTC'", "timestamp '2026-10-25 00:30:00.0000 UTC' at time zone 'Europe/Helsinki'", "timestamp '2026-10-25 01:30:00.0000 UTC' at time zone 'Europe/Helsinki'", "'2026-06-01 12:00:00.0000 America/New_York'", "'9999-12-31 23:59:59.9999 UTC'"]),
            ]);
        }

        return types;
    }

    /// <summary>For each type, a table keyed by it and a table keyed by a number and it, each row numbered by its value's place.</summary>
    private static async Task SeedCopiesAsync(string connectionString, List<(string Type, object[] Values)> types)
    {
        await using FbConnection connection = new(connectionString);
        await connection.OpenAsync();

        async Task Run(string sql, object? bound = null)
        {
            await using FbCommand command = new(sql, connection);

            if (bound is not null)
            {
                command.Parameters.AddWithValue("@v", bound);
            }

            await command.ExecuteNonQueryAsync();
        }

        for (int k = 0; k < types.Count; k++)
        {
            (string type, object[] values) = types[k];
            string number = k.ToString(CultureInfo.InvariantCulture);

            await Run("create table S" + number + " (K " + type + " not null primary key, SEQ int not null)");
            await Run("create table C" + number + " (N int not null, K " + type + " not null, SEQ int not null, primary key (N, K))");

            for (int i = 0; i < values.Length; i++)
            {
                string? literal = values[i] as string;
                string written = literal ?? "@v";
                object? bound = literal is null ? values[i] : null;
                string seq = i.ToString(CultureInfo.InvariantCulture);

                await Run("insert into S" + number + " values (" + written + ", " + seq + ")", bound);
                await Run("insert into C" + number + " values (1, " + written + ", " + seq + ")", bound);
            }
        }
    }
}
