using System.Globalization;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>The probe's database: a sequence, functions that call it directly and by dynamic SQL, procedures that write, kill and reach another database, views over views,
/// computed columns, and what the tests of one server share of it.</summary>
internal sealed class ProbeDatabase
{
    private ProbeDatabase(TestDatabase database, int major)
    {
        Database = database;
        Major = major;
        Source = new FirebirdDatabase("probe", database.Owner, null);
    }

    public TestDatabase Database { get; }

    public int Major { get; }

    /// <summary>The database as the module reads it, with the owner's login.</summary>
    public FirebirdDatabase Source { get; }

    public static FirebirdReader Reader(TimeSpan? limit = null) => new(() => limit ?? TimeSpan.FromSeconds(30));

    public static async Task<ProbeDatabase> CreateAsync(FirebirdServer server, string name) =>
        await CreateInAsync(await server.CreateDatabaseAsync(name), server.Major);

    /// <summary>The probe's objects in <paramref name="database" />, which holds none yet, on an engine of <paramref name="major" />.</summary>
    public static async Task<ProbeDatabase> CreateInAsync(TestDatabase database, int major)
    {
        string owner = database.Owner;

        foreach (string sql in new[]
                 {
                     "create table t (id int not null primary key, name varchar(50))",
                     "create sequence s1",
                     "create global temporary table g1 (id int) on commit preserve rows",
                     "create function f_bump returns bigint as begin return gen_id(s1, 1); end",
                     "create function f_dyn returns bigint as declare x bigint; begin execute statement 'select gen_id(s1, 1) from rdb$database' into x; return x; end",
                     "create function f_sub returns bigint as declare function g returns bigint as begin return gen_id(s1, 1); end begin return g(); end",
                     "create procedure p_bump returns (x bigint) as begin x = next value for s1; suspend; end",
                     "create procedure p_write returns (x int) as begin insert into t values (1000, 'p_write'); x = 1; suspend; end",
                     "create procedure p_auton returns (x int) as begin in autonomous transaction do insert into t values (2000, 'p_auton'); x = 1; suspend; end",
                     "create procedure p_kill (id bigint) returns (x int) as begin delete from mon$attachments where mon$attachment_id = :id; x = 1; suspend; end",
                     "create procedure p_ext returns (x int) as begin execute statement 'insert into t values (3000, ''p_ext'')' on external 'localhost:"
                         + database.Path + "' as user 'APPOWNER' password 'ownerpw'; x = 1; suspend; end",
                     "create view v_bump (x) as select gen_id(s1, 1) from rdb$database",
                     "create view v_nested (x) as select x from v_bump",
                     "create view v_func (x) as select f_bump() from rdb$database",
                     "create table c1 (id int, n computed by (gen_id(s1, 1)))",
                     "create table c2 (id int, n computed by (f_bump()))",
                     "insert into t values (1, 'one')",
                     "insert into t values (2, 'two')",
                     "insert into c1 (id) values (1)",
                     "insert into c2 (id) values (1)",
                     // A domain's check runs where a value of the domain is made, and a natural join computes a column nothing names.
                     "create domain d_fun as int check (f_bump() > 0)",
                     "create domain d_seq as int check (gen_id(s1, 1) > 0)",
                     "create domain d_outer as int check (cast(value as d_fun) > 0)",
                     "create procedure p_d_param (x d_fun) returns (y int) as begin y = x; suspend; end",
                     "create procedure p_d_out returns (y d_fun) as begin y = 1; suspend; end",
                     "create procedure p_d_var returns (y int) as declare v d_fun; begin v = 1; y = v; suspend; end",
                     "create procedure p_d_cast returns (y int) as begin y = cast(1 as d_fun); suspend; end",
                     "create view v_d_cast (x) as select cast(1 as d_fun) from rdb$database",
                     "create table c_d (id int, n computed by (cast(1 as d_fun)))",
                     "create table tab_d (id int, v d_fun)",
                     "create package pk_d as begin function f (x d_fun) returns int; end",
                     "create package body pk_d as begin function f (x d_fun) returns int as begin return x; end end",
                     "create table nj_t (id int, bump computed by (f_bump()))",
                     "create table nj_u (id int, bump bigint)",
                     "create table ext_t external file '/tmp/studio_ext.dat' (a int)",
                     "create view v_ext (x) as select a from ext_t",
                     "insert into c_d (id) values (1)",
                     "insert into tab_d values (1, 1)",
                     "insert into nj_t (id) values (1)",
                     "insert into nj_u values (1, 1)",
                     "grant select on t to user studio_ro",
                     "grant select on v_bump to user studio_ro",
                     "grant execute on function f_bump to user studio_ro",
                 })
        {
            await FirebirdServer.ExecuteAsync(owner, sql);
        }

        return new ProbeDatabase(database, major);
    }

    /// <summary>A database of one test's own objects, over the table and the sequence that <see cref="StateAsync" /> looks at.</summary>
    /// <param name="server">The server.</param>
    /// <param name="name">A literal of the calling test's.</param>
    /// <param name="statements">The test's objects.</param>
    public static async Task<ProbeDatabase> CreateWithAsync(FirebirdServer server, string name, params string[] statements)
    {
        TestDatabase database = await server.CreateDatabaseAsync(name);

        foreach (string sql in (string[])
                 [
                     "create table t (id int not null primary key, name varchar(50))",
                     "create sequence s1",
                     "create function f_bump returns bigint as begin return gen_id(s1, 1); end",
                     "insert into t values (1, 'one')",
                     .. statements,
                 ])
        {
            await FirebirdServer.ExecuteAsync(database.Owner, sql);
        }

        return new ProbeDatabase(database, server.Major);
    }

    /// <summary>The same objects in another database, such as a restored copy.</summary>
    public ProbeDatabase In(TestDatabase database) => new(database, Major);

    /// <summary>What a statement may have changed: the sequence, the table's rows and the relations.</summary>
    public async Task<string> StateAsync() =>
        Convert.ToString(
            await FirebirdServer.ScalarAsync(
                Database.Observer,
                "select gen_id(s1, 0) || '/' || (select count(*) from t) || '/' || (select list(name) from t) || '/' || (select count(*) from rdb$relations) from rdb$database"),
            CultureInfo.InvariantCulture)!;

    /// <summary>A connection of somebody else's, which a statement may not end.</summary>
    public async Task<Victim> OpenVictimAsync()
    {
        FbConnection connection = new(Database.Owner);
        await connection.OpenAsync();
        await using FbCommand command = new("select current_connection from rdb$database", connection);

        return new Victim(connection, Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture));
    }

    /// <summary>The console's way for a statement, as a run does it: the map read in the statement's own transaction, the check, and then the statement.</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="hasConsoleLogin">Whether the check is told that the console has a login of its own.</param>
    /// <param name="database">The database to run it against, such as <see cref="Source" /> with the console's login; <see cref="Source" /> when null.</param>
    /// <returns>What the check said, and what refused the statement when it was allowed and ran.</returns>
    public async Task<(FirebirdCheckResult Check, string? Error)> RunCheckedAsync(
        string statement,
        bool hasConsoleLogin = false,
        FirebirdDatabase? database = null)
    {
        FirebirdCheckResult? checkResult = null;

        try
        {
            await Reader().ReadAsync(
                database ?? Source,
                async (session, token) =>
                {
                    checkResult = FirebirdStatementCheck.Check(statement, await FirebirdReachQueries.ReadMapAsync(session, token), hasConsoleLogin);

                    if (checkResult.Allowed)
                    {
                        await DrainAsync(session, statement, token);
                    }

                    return true;
                },
                CancellationToken.None);

            return (checkResult!, null);
        }
        catch (Exception exception) when (checkResult is { Allowed: true } && exception is FbException or InvalidOperationException)
        {
            return (checkResult, exception.Message.ReplaceLineEndings(" "));
        }
    }

    /// <summary>What the check says of a statement, which is not run.</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="hasConsoleLogin">Whether the check is told that the console has a login of its own.</param>
    public async Task<FirebirdCheckResult> CheckAsync(string statement, bool hasConsoleLogin) =>
        FirebirdStatementCheck.Check(statement, await Reader().ReadAsync(Source, FirebirdReachQueries.ReadMapAsync, CancellationToken.None), hasConsoleLogin);

    /// <summary>A statement sent past the check, which only the read-only transaction stands before.</summary>
    /// <returns>Null when it ran, else what refused it.</returns>
    public async Task<string?> RunUncheckedAsync(string statement)
    {
        try
        {
            await Reader().ReadAsync(
                Source,
                async (session, token) =>
                {
                    await DrainAsync(session, statement, token);
                    return true;
                },
                CancellationToken.None);

            return null;
        }
        catch (Exception exception) when (exception is FbException or InvalidOperationException)
        {
            return exception.Message.ReplaceLineEndings(" ");
        }
    }

    private static async Task DrainAsync(FirebirdReadSession session, string statement, CancellationToken token)
    {
        FirebirdRows reader = await session.CreateCommand(statement).ExecuteReaderAsync(token);

        while (await reader.ReadAsync(token))
        {
        }
    }

    internal sealed class Victim(FbConnection connection, long id) : IAsyncDisposable
    {
        public long Id => id;

        public async Task<bool> IsAliveAsync()
        {
            try
            {
                await using FbCommand command = new("select 1 from rdb$database", connection);
                await command.ExecuteScalarAsync();
                return true;
            }
            catch (Exception exception) when (exception is FbException or InvalidOperationException or IOException)
            {
                return false;
            }
        }

        public ValueTask DisposeAsync() => connection.DisposeAsync();
    }
}
