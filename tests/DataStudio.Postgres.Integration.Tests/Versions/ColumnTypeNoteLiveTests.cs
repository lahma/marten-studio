using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Database;

namespace DataStudio.Postgres.Integration.Tests.Versions;

/// <summary>
/// CT-1 on the version matrix: a column's type note is read from the catalog on every supported release - a uuid's version from the
/// function its default calls (a built-in, or the one function <c>pg_depend</c> records for an extension's or a user's), and "any
/// length" or "any precision" for a type that accepts a size and declares none. pg_uuidv7 is not in the images: its arm is unit-tested only.
/// </summary>
public class ColumnTypeNoteLiveTests(PostgresVersionMatrix matrix)
{
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(5);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [PostgresTheory]
    [MemberData(nameof(PostgresVersionMatrix.All), MemberType = typeof(PostgresVersionMatrix))]
    public async Task A_uuid_says_its_version_from_its_default_and_a_type_with_no_size_says_so(int major)
    {
        MatrixServer server = await matrix.ServerAsync(major);
        server.SkipIfUnavailable();

        string database = await server.CreateDatabaseAsync("ct1_type_notes", Token);

        await server.ExecuteAsync("create extension \"uuid-ossp\"", database, Token);
        await server.ExecuteAsync("create extension pgcrypto", database, Token);
        await server.ExecuteAsync("create schema app", database, Token);
        await server.ExecuteAsync(
            "create function app.uuidv7() returns uuid language sql as 'select pg_catalog.gen_random_uuid()'", database, Token);

        bool builtIns = server.VersionNumber >= 180000;

        string extra = builtIns
            ? ", v4 uuid default uuidv4(), v7 uuid default uuidv7(), v7s uuid default uuidv7('-1 hour'::interval)"
            : string.Empty;

        await server.ExecuteAsync(
            "create table public.notes ("
            + "a uuid default gen_random_uuid(), "
            + "e uuid default public.uuid_generate_v4(), "
            + "f uuid default public.uuid_generate_v1mc(), "
            + "p uuid default public.gen_random_uuid(), "
            + "g uuid default app.uuidv7(), "
            + "h uuid, "
            + "n varchar(40), "
            + "j varchar, "
            + "k numeric(12,2), "
            + "l numeric, "
            + "w varchar(20)[], "
            + "wa varchar[], "
            + "b varbit, "
            + "b8 varbit(64)"
            + extra
            + ")",
            database,
            Token);

        await using MatrixHost host = await MatrixHost.CreateAsync(server, MatrixRole.App, database);
        CatalogRelationDetail? detail = null;

        Exception? failure = await host.RunAsync(
            new MatrixRead("ct1: column type notes", true, async (x, t) =>
                detail = await DatabaseCatalogQueries.ReadRelationDetailAsync(x.Connection, x.Transaction, "public", "notes", x.Timeout, t)),
            LockTimeout);

        failure.Should().BeNull(failure?.Message);
        detail.Should().NotBeNull();

        Dictionary<string, string?> labels = detail!.Columns.ToDictionary(static x => x.Name, static x => x.TypeNote?.Label);

        labels["a"].Should().Be("v4", "gen_random_uuid() is a built-in from 13");
        labels["e"].Should().Be("v4", "uuid-ossp's uuid_generate_v4()");
        labels["f"].Should().Be("v1", "uuid_generate_v1mc() is a version 1 uuid");
        labels["p"].Should().Be("v4", "pgcrypto's own gen_random_uuid()");
        labels["g"].Should().BeNull("a user's polyfill is no extension's: the studio does not guess its version");
        labels["h"].Should().BeNull();
        labels["n"].Should().BeNull();
        labels["j"].Should().Be("any length");
        labels["k"].Should().BeNull();
        labels["l"].Should().Be("any precision");
        labels["w"].Should().BeNull();
        labels["wa"].Should().Be("any length");
        labels["b"].Should().Be("any length");
        labels["b8"].Should().BeNull();

        if (builtIns)
        {
            labels["v4"].Should().Be("v4");
            labels["v7"].Should().Be("v7");
            labels["v7s"].Should().Be("v7", "the shifted form is still version 7");
        }

        detail.Columns.Single(static x => x.Name == "a").TypeNote!.Title
            .Should().Be(PostgresTypeWords.UuidTitle(PostgresUuidDefault.GenRandomUuid));
        detail.Columns.Single(static x => x.Name == "j").TypeNote!.Title.Should().Be(PostgresTypeWords.AnyLengthTitle);
        detail.Columns.Single(static x => x.Name == "wa").TypeNote!.Title.Should().Be(PostgresTypeWords.AnyLengthElementsTitle);
        detail.Columns.Single(static x => x.Name == "l").TypeNote!.Title.Should().Be(PostgresTypeWords.AnyPrecisionTitle);
    }
}
