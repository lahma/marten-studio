using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;

using FirebirdSql.Data.FirebirdClient;

using Testcontainers.FirebirdSql;

namespace DataStudio.Sample.Firebird;

/// <summary>
/// The throwaway Firebird server the demo starts when no <c>SAMPLE_FIREBIRD</c> names a real one (D18's spirit): a container of its own, named and labelled by the sample,
/// removed when the sample stops.
/// </summary>
/// <remarks>
/// <para>
/// Zero-config <c>dotnet run</c> is what makes the sample a demo rather than a setup exercise. What it must never do is fall back to <c>localhost</c> silently and appear to work
/// against somebody's real database, so there is no fallback: either a server was configured, or a container is started, or the host refuses to start and says how to fix it.
/// </para>
/// <para>
/// The image is <c>DATASTUDIO_FIREBIRD_IMAGE</c>, <see cref="DefaultImage" /> unless it says another, so the same sample runs on Firebird 3.0, 4.0 and 5.0.
/// <c>ExternalFileAccess</c> is opened for the server's data folder alone, which the demo's external table needs; a container that is killed rather than stopped is removed by
/// Testcontainers' own reaper.
/// </para>
/// </remarks>
internal sealed class EphemeralFirebird : IAsyncDisposable
{
    /// <summary>The image a run uses when <c>DATASTUDIO_FIREBIRD_IMAGE</c> says nothing.</summary>
    public const string DefaultImage = "firebirdsql/firebird:5.0.4";

    /// <summary>The label every container of this sample carries.</summary>
    public const string Label = "data-studio.sample";

    /// <summary>The folder of the server's databases.</summary>
    public const string DataFolder = "/var/lib/firebird/data/";

    /// <summary>The owner of the demo's databases, and its password: the server is thrown away.</summary>
    public const string Owner = "DEMO";

    /// <summary>The owner's password.</summary>
    public const string OwnerPassword = "demo";

    /// <summary>The server's administrator, and its password: the server is thrown away.</summary>
    public const string Administrator = "SYSDBA";

    /// <summary>The administrator's password.</summary>
    public const string AdministratorPassword = "masterkey";

    /// <summary>The path the copy of a database file has in the server.</summary>
    public const string CopiedFile = DataFolder + "local-copy.fdb";

    // The server runs as a user of the image's own, and the copy arrives as root's.
    private const UnixFileModes WritableByAll =
        UnixFileModes.UserRead | UnixFileModes.UserWrite | UnixFileModes.GroupRead | UnixFileModes.GroupWrite | UnixFileModes.OtherRead | UnixFileModes.OtherWrite;

    private const int Port = 3050;

    private readonly FirebirdSqlContainer container;

    private EphemeralFirebird(FirebirdSqlContainer container) => this.container = container;

    /// <summary>The server's host as this machine reaches it.</summary>
    public string Host => container.Hostname;

    /// <summary>The port Docker chose.</summary>
    public int MappedPort => container.GetMappedPublicPort(Port);

    /// <summary>The container's short id.</summary>
    public string Id => container.Id[..Math.Min(12, container.Id.Length)];

    /// <summary>The image it runs.</summary>
    public string Image { get; private init; } = DefaultImage;

    /// <summary>The connection string of <paramref name="database" /> as <paramref name="user" />.</summary>
    public string ConnectionString(string database, string user = Owner, string password = OwnerPassword) =>
        new FbConnectionStringBuilder
        {
            DataSource = Host,
            Port = MappedPort,
            Database = database,
            UserID = user,
            Password = password,
            Charset = "UTF8",
        }.ConnectionString;

    /// <summary>The administrator's connection string, to the database the image made.</summary>
    public string AdministratorConnectionString => ConnectionString(DataFolder + "bootstrap.fdb", Administrator, AdministratorPassword);

    /// <summary>Starts the container and waits until the server answers.</summary>
    /// <param name="image">The image to run.</param>
    /// <param name="databaseFile">A database file of this machine to copy to <see cref="CopiedFile" /> before the server starts, or <see langword="null" />. It is read only.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <exception cref="InvalidOperationException">Docker is not available, or the server did not start.</exception>
    public static async Task<EphemeralFirebird> StartAsync(string image, string? databaseFile = null, CancellationToken cancellationToken = default)
    {
        FirebirdSqlBuilder builder = new FirebirdSqlBuilder(image)
            .WithName("datastudio-sample-firebird-" + Guid.NewGuid().ToString("N")[..8])
            .WithLabel(Label, "firebird")
            .WithEnvironment("FIREBIRD_ROOT_PASSWORD", AdministratorPassword)
            .WithEnvironment("FIREBIRD_CONF_ExternalFileAccess", "Restrict " + DataFolder.TrimEnd('/'))
            .WithUsername(Owner)
            .WithPassword(OwnerPassword)
            .WithDatabase("bootstrap.fdb")
            // The image has no health check of its own, so the port is what says it is up.
            .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(Port));

        if (databaseFile is not null)
        {
            // A copy and not a mount: the server writes to the database it opens, and the file it was made from must stay as it is.
            builder = builder.WithResourceMapping(FilePath.Of(databaseFile), FilePath.Of(CopiedFile), fileMode: WritableByAll);
        }

        FirebirdSqlContainer container = builder.Build();

        try
        {
            await container.StartAsync(cancellationToken);

            EphemeralFirebird server = new(container) { Image = image };
            await server.WaitForServerAsync(cancellationToken);
            return server;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Whatever did start is removed: a failed run leaves nothing behind.
            await container.DisposeAsync();

            if (databaseFile is not null)
            {
                throw new InvalidOperationException(
                    "The Data Studio Firebird sample could not start a server of " + image + " with a copy of " + databaseFile + " (Docker is needed): " + exception.Message,
                    exception);
            }

            throw new InvalidOperationException(
                """
                The Data Studio Firebird sample needs a Firebird server and could not start one.

                It starts a throwaway container of DATASTUDIO_FIREBIRD_IMAGE (firebirdsql/firebird:5.0.4) through Testcontainers when SAMPLE_FIREBIRD names no
                server, and Docker did not answer. Either:

                  - start Docker (or Podman with the Docker-compatible socket) and run again, or
                  - point the sample at a database you already have. It is read as it is, and nothing is written to it:

                        dotnet run --project samples/DataStudio.Sample.Firebird -- \
                          --SAMPLE_FIREBIRD "Data Source=localhost;Port=3050;Database=/data/shop.fdb;User ID=SYSDBA;Password=masterkey"

                    With --allow-data-generation the sample makes its demo database there (and a second one beside it), when the database has no table of its own.

                The sample will not quietly fall back to localhost: connecting to a database nobody asked for is how a demo writes into something that mattered.
                """,
                exception);
        }
    }

    /// <summary>Stops and removes the container.</summary>
    public async ValueTask DisposeAsync()
    {
        await container.DisposeAsync();
    }

    /// <summary>The port opens before the server takes logins, so the first connection is tried until it does.</summary>
    private async Task WaitForServerAsync(CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await using FbConnection connection = new(AdministratorConnectionString + ";Pooling=false");
                await connection.OpenAsync(cancellationToken);
                return;
            }
            catch (FbException) when (attempt < 60)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
            }
        }
    }
}
