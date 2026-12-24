using DotNet.Testcontainers.Builders;

using FirebirdSql.Data.FirebirdClient;
using FirebirdSql.Data.Services;

using Testcontainers.FirebirdSql;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>
/// One Firebird server in Docker, shared by the test classes of a collection. Every test works in a database of its own, made by the owner login
/// <see cref="Owner" /> (not SYSDBA), so what one test does to its database reaches no other.
/// </summary>
public abstract class FirebirdServer : IAsyncLifetime
{
    /// <summary>The variable that turns container reuse off for one run; the same name every container here reads.</summary>
    public const string ReuseEnvironmentVariable = "MARTENSTUDIO_PG_REUSE";

    /// <summary>The label that gives each of this suite's containers a reuse identity of its own.</summary>
    public const string ReuseLabel = "marten-studio.tests";

    /// <summary>The owner of the databases the tests make.</summary>
    public const string Owner = "APPOWNER";

    /// <summary>A login that may only read what it is granted.</summary>
    public const string Reader = "STUDIO_RO";

    private const string SysdbaPassword = "masterkey";
    private const string OwnerPassword = "ownerpw";
    private const string ReaderPassword = "ropw";
    private const string Folder = "/var/lib/firebird/data/";
    private const int Port = 3050;

    /// <summary>The server's host and mapped port.</summary>
    public (string Host, int Port) Address => (container!.Hostname, container.GetMappedPublicPort(Port));

    /// <summary>Whether this server's container may be shared between runs.</summary>
    protected virtual bool Reusable => ShouldReuse;

    /// <summary>What a server of its own adds to the container.</summary>
    protected virtual FirebirdSqlBuilder Configure(FirebirdSqlBuilder builder) => builder;

    // The provider lists the character sets it knows when it is first used, so the code pages an application may have registered are registered before that.
    static FirebirdServer() => System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

    private FirebirdSqlContainer? container;
    private int databases;
    private bool started;

    /// <summary>The image this server runs.</summary>
    protected abstract string Image { get; }

    /// <summary>Whether this run shares a container with the ones around it: never on CI, and not when <see cref="ReuseEnvironmentVariable" /> is <c>false</c> or <c>0</c>.</summary>
    private static bool ShouldReuse =>
        !DockerAvailability.OnContinuousIntegration
        && Environment.GetEnvironmentVariable(ReuseEnvironmentVariable)?.Trim() is not ("false" or "False" or "0");

    /// <summary>The server's major version, read once the server is up.</summary>
    public int Major { get; private set; }

    /// <summary>Starts the container and the logins, unless there is no Docker to start it on.</summary>
    public async ValueTask InitializeAsync()
    {
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        // The image has no health check of its own, so the port is what says it is up.
        // External tables are on, as a server that uses them has them, so that the guard matrix has one to refuse.
        FirebirdSqlBuilder builder = new FirebirdSqlBuilder(Image)
            .WithEnvironment("FIREBIRD_ROOT_PASSWORD", SysdbaPassword)
            .WithEnvironment("FIREBIRD_CONF_ExternalFileAccess", "Full")
            // A client may ask for no encryption, so that the Health check of an unencrypted connection has one to find. The provider asks for it by default.
            .WithEnvironment("FIREBIRD_CONF_WireCrypt", "Enabled")
            .WithUsername(Owner)
            .WithPassword(OwnerPassword)
            .WithDatabase("app.fdb")
            .WithLabel(ReuseLabel, "DataStudio.Firebird.Integration.Tests " + Image)
            .WithReuse(Reusable)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(Port));

        container = Configure(builder).Build();

        await container.StartAsync();
        started = true;

        string app = ConnectionString("SYSDBA", SysdbaPassword, Folder + "app.fdb");
        await RetryAsync(() => ExecuteAsync(app, "grant create database to user " + Owner));

        try
        {
            await ExecuteAsync(app, "create user " + Reader + " password '" + ReaderPassword + "'");
        }
        catch (FbException) when (Reusable)
        {
            // A reused server has the login already.
        }

        Major = FbServerProperties.ParseServerVersion(await ServerVersionAsync(app)).Major;
    }

    /// <summary>Stops the container, or leaves it running when reuse is on.</summary>
    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);

        if (container is not null)
        {
            await container.DisposeAsync();
        }
    }

    /// <summary>A database of its own, made by the owner, and the connection strings to reach it.</summary>
    /// <param name="name">A literal of the calling test's.</param>
    public async Task<TestDatabase> CreateDatabaseAsync(string name)
    {
        Started();

        return await CreateDatabaseAtAsync(
            Folder + name + "_" + Interlocked.Increment(ref databases).ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "_" + Guid.NewGuid().ToString("N")[..8] + ".fdb");
    }

    /// <summary>The same at a path of the caller's, such as one another server already uses.</summary>
    /// <param name="path">The database's path on the server.</param>
    public async Task<TestDatabase> CreateDatabaseAtAsync(string path)
    {
        Started();
        await FbConnection.CreateDatabaseAsync(ConnectionString(Owner, OwnerPassword, path), 8192, false, true);

        return DatabaseAt(path);
    }

    /// <summary>The connection strings of the database at <paramref name="path" />, which a test made some other way.</summary>
    /// <param name="path">The database's path on the server.</param>
    public TestDatabase DatabaseAt(string path) =>
        new(
            ConnectionString(Owner, OwnerPassword, path),
            ConnectionString(Reader, ReaderPassword, path),
            ConnectionString("SYSDBA", SysdbaPassword, path),
            path);

    /// <summary>Backs the database up and restores it into a new one with the server's own <c>gbak</c>, as its owner.</summary>
    /// <param name="database">The database.</param>
    /// <returns>The restored one.</returns>
    public async Task<TestDatabase> RestoreCopyAsync(TestDatabase database)
    {
        Started();

        string backup = "/tmp/" + Guid.NewGuid().ToString("N")[..8] + ".fbk";
        string restored = database.Path.Replace(".fdb", "_restored.fdb", StringComparison.Ordinal);

        foreach (string[] command in (string[][])
                 [
                     ["/opt/firebird/bin/gbak", "-b", "-user", Owner, "-password", OwnerPassword, "localhost:" + database.Path, backup],
                     ["/opt/firebird/bin/gbak", "-c", "-user", Owner, "-password", OwnerPassword, backup, "localhost:" + restored],
                 ])
        {
            DotNet.Testcontainers.Containers.ExecResult result = await container!.ExecAsync(command);

            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException("gbak failed: " + result.Stderr);
            }
        }

        return DatabaseAt(restored);
    }

    /// <summary>
    /// Copies the server's own Firebird folder out of the container into <paramref name="folder" />, for the embedded engine: the engine of the server's version, built
    /// for Linux. Beside it, in <c>system</c>, goes a copy of every library of the image's that the engine links to, under the name it asks for, for a machine that has
    /// none of that name.
    /// </summary>
    /// <param name="folder">An empty folder.</param>
    /// <returns>The copy's root, <c>firebird</c> in <paramref name="folder" />.</returns>
    public async Task<string> CopyEngineAsync(string folder)
    {
        Started();

        // ldd says where the image keeps each library, which differs from one image to the next; `cp -L` copies the file a link points to.
        const string Copy =
            "set -e; mkdir /tmp/system; cd /opt/firebird; "
            + "for f in lib/libfbclient.so plugins/*.so intl/*.so bin/isql; do if [ -e \"$f\" ]; then ldd \"$f\"; fi; done "
            + "| awk '$2 == \"=>\" && $3 ~ /^\\// && $3 !~ /^\\/opt\\/firebird\\// { print $1, $3 }' | sort -u "
            + "| while read -r name path; do cp -L \"$path\" \"/tmp/system/$name\"; done; "
            + "tar -cf /tmp/engine.tar -C /opt firebird -C /tmp system";

        DotNet.Testcontainers.Containers.ExecResult result = await container!.ExecAsync(["/bin/sh", "-c", Copy]);

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException("Copying the engine failed: " + result.Stderr);
        }

        using MemoryStream archive = new(await container.ReadFileAsync("/tmp/engine.tar"));
        await System.Formats.Tar.TarFile.ExtractToDirectoryAsync(archive, folder, overwriteFiles: false);

        return Path.Combine(folder, "firebird");
    }

    /// <summary>The bytes of a file in the server's container, a database's for one.</summary>
    /// <param name="path">The file's path there.</param>
    public async Task<byte[]> ReadFileAsync(string path)
    {
        Started();

        return await container!.ReadFileAsync(path);
    }

    /// <summary>Runs one statement in a transaction of its own and commits it.</summary>
    public static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using FbConnection connection = new(connectionString);
        await connection.OpenAsync();
        await using FbTransaction transaction = await connection.BeginTransactionAsync();
        await using FbCommand command = new(sql, connection, transaction);
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    /// <summary>The first value of the first row of <paramref name="sql" />.</summary>
    public static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using FbConnection connection = new(connectionString);
        await connection.OpenAsync();
        await using FbCommand command = new(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    private static async Task<string> ServerVersionAsync(string connectionString)
    {
        await using FbConnection connection = new(connectionString);
        await connection.OpenAsync();
        return connection.ServerVersion;
    }

    private static async Task RetryAsync(Func<Task> action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await action();
                return;
            }
            catch (FbException) when (attempt < 30)
            {
                await Task.Delay(TimeSpan.FromSeconds(1));
            }
        }
    }

    /// <summary>The image, for a test that starts a second server of the same version.</summary>
    internal string ImageName => Image;

    private void Started()
    {
        if (!started)
        {
            throw new InvalidOperationException("The Firebird container is not running. A test that needs it must be a [FirebirdFact], which skips when Docker is absent.");
        }
    }

    private string ConnectionString(string user, string password, string database) =>
        new FbConnectionStringBuilder
        {
            DataSource = container!.Hostname,
            Port = container.GetMappedPublicPort(Port),
            Database = database,
            UserID = user,
            Password = password,
            Charset = "UTF8",
            Pooling = false,
        }.ConnectionString;
}

/// <summary>
/// A server of one test's own, never reused: for a second server, and for one that must tell its events' port to a client, which only a port that is the same inside
/// and outside the container does.
/// </summary>
/// <param name="image">The image to run.</param>
/// <param name="events">Whether the events' port is published.</param>
internal sealed class OwnFirebird(string image, bool events = false) : FirebirdServer
{
    protected override string Image => image;

    protected override bool Reusable => false;

    protected override FirebirdSqlBuilder Configure(FirebirdSqlBuilder builder)
    {
        if (!events)
        {
            return builder;
        }

        using System.Net.Sockets.TcpListener free = new(System.Net.IPAddress.Loopback, 0);
        free.Start();
        int port = ((System.Net.IPEndPoint) free.LocalEndpoint).Port;
        free.Stop();

        return builder
            .WithEnvironment("FIREBIRD_CONF_RemoteAuxPort", port.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .WithPortBinding(port, port);
    }
}

/// <summary>A database of one test: the connection strings of its logins.</summary>
/// <param name="Owner">The owner's.</param>
/// <param name="Reader">The reading login's.</param>
/// <param name="Sysdba">SYSDBA's.</param>
/// <param name="Path">The database's path on the server.</param>
public sealed record TestDatabase(string Owner, string Reader, string Sysdba, string Path)
{
    /// <summary>The owner's string that keeps the database triggers off, for what a test reads about the database.</summary>
    public string Observer => Owner + ";NoDatabaseTriggers=true";
}

/// <summary>The server of the image <c>DATASTUDIO_FIREBIRD_IMAGE</c> names, or Firebird 5.</summary>
public sealed class DefaultFirebird : FirebirdServer
{
    /// <summary>The variable that names the image.</summary>
    public const string ImageVariable = "DATASTUDIO_FIREBIRD_IMAGE";

    /// <inheritdoc />
    protected override string Image =>
        Environment.GetEnvironmentVariable(ImageVariable) is { Length: > 0 } image ? image : "firebirdsql/firebird:5.0.4";
}

/// <summary>A Firebird 4 server.</summary>
public sealed class Firebird4 : FirebirdServer
{
    /// <inheritdoc />
    protected override string Image => "firebirdsql/firebird:4.0.7";
}

/// <summary>A Firebird 3 server.</summary>
public sealed class Firebird3 : FirebirdServer
{
    /// <inheritdoc />
    protected override string Image => "firebirdsql/firebird:3.0.14";
}

/// <summary>The collections, one per server.</summary>
public static class FirebirdCollections
{
    /// <summary>The default server's.</summary>
    public const string Default = "firebird-default";

    /// <summary>Firebird 4's.</summary>
    public const string V4 = "firebird-4";

    /// <summary>Firebird 3's.</summary>
    public const string V3 = "firebird-3";
}

/// <summary>The default server's collection.</summary>
[CollectionDefinition(FirebirdCollections.Default)]
public sealed class DefaultFirebirdFixtures : ICollectionFixture<DefaultFirebird>;

/// <summary>Firebird 4's collection.</summary>
[CollectionDefinition(FirebirdCollections.V4)]
public sealed class Firebird4Fixtures : ICollectionFixture<Firebird4>;

/// <summary>Firebird 3's collection.</summary>
[CollectionDefinition(FirebirdCollections.V3)]
public sealed class Firebird3Fixtures : ICollectionFixture<Firebird3>;
