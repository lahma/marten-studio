using Npgsql;

using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Postgres.Integration.Tests.Versions;

/// <summary>
/// The plan facts' expression-index read (#185, REVIEW-PL-1 B1) on every supported version: the three patterns that read an index's
/// stored expression tree compile and match on 15 to 19, as a role with no grant on the table, behind a held
/// <c>ACCESS EXCLUSIVE</c> lock.
/// </summary>
/// <remarks>
/// A database of its own (<see cref="MatrixServer.CreateDatabaseAsync" />), so the seeded one the rest of the matrix reads, and
/// whose indexes other classes count, is untouched.
/// </remarks>
public class PlanFactsMatrixLiveTests(PostgresVersionMatrix matrix)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [PostgresTheory]
    [MemberData(nameof(PostgresVersionMatrix.All), MemberType = typeof(PostgresVersionMatrix))]
    public async Task An_expression_indexs_first_key_is_read_as_its_function_or_cast_and_column_behind_a_held_lock(int major)
    {
        MatrixServer server = await matrix.ServerAsync(major);
        server.SkipIfUnavailable();

        string database = await server.CreateDatabaseAsync("pl1_expr", Token);
        await server.ExecuteAsync(
            """
            create table public.exprs (id int primary key, name text not null, vname varchar(20), ts timestamp not null);
            create index exprs_lower_name on public.exprs (lower(name));
            create index exprs_lower_vname on public.exprs (lower(vname));
            create index exprs_day on public.exprs ((ts::date));
            create index exprs_id_text on public.exprs ((id::text));
            create index exprs_trunc on public.exprs (date_trunc('day', ts));
            create index exprs_lower_concat on public.exprs (lower(name || vname));
            create index exprs_id_lower on public.exprs (id, lower(name));
            create index exprs_plain on public.exprs (name);
            """,
            database,
            Token);

        // What a migration's ALTER takes: the read must not queue behind it.
        await using NpgsqlConnection holder = await server.OpenAsync(MatrixRole.Superuser, database, Token);
        await using NpgsqlTransaction held = await holder.BeginTransactionAsync(Token);
        await using (NpgsqlCommand lockIt = new("lock table public.exprs in access exclusive mode", holder, held))
        {
            await lockIt.ExecuteNonQueryAsync(Token);
        }

        // As a role with no grant on the table.
        await using NpgsqlConnection connection = await server.OpenAsync(MatrixRole.Probe, database, Token);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(Token);
        await using (NpgsqlCommand timeout = new("set local lock_timeout = '300ms'", connection, transaction))
        {
            await timeout.ExecuteNonQueryAsync(Token);
        }

        IReadOnlyList<PlanFactsResolvedRow> resolved = await PlanFactsQueries.ResolveAsync(connection, transaction, ["public"], ["exprs"], 30, Token);
        uint oid = resolved.Should().ContainSingle().Subject.Oid!.Value;
        IReadOnlyList<PlanFactsIndexRow> indexes = await PlanFactsQueries.ReadIndexesAsync(connection, transaction, [oid], 30, Token);

        Dictionary<string, (string? Function, string? Cast, string? Column)> read = indexes.ToDictionary(
            static x => x.Name,
            static x => (x.LeadingFunction, x.LeadingCast, x.LeadingExpressionColumn),
            StringComparer.Ordinal);

        read["exprs_lower_name"].Should().Be(("lower", null, "name"));
        read["exprs_lower_vname"].Should().Be(("lower", null, "vname"), "a varchar argument is wrapped in one relabel");
        read["exprs_day"].Should().Be((null, "date", "ts"));
        read["exprs_id_text"].Should().Be((null, "text", "id"), "an I/O cast");
        read["exprs_trunc"].Should().Be(("date_trunc", null, null), "the column is the second argument");
        read["exprs_lower_concat"].Should().Be(("lower", null, null), "the argument is not one column");
        read["exprs_id_lower"].Should().Be((null, null, null), "the first key is a column");
        read["exprs_plain"].Should().Be((null, null, null));
        read["exprs_pkey"].Should().Be((null, null, null));
    }
}
