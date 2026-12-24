using DataStudio.Sample.Firebird.Demo;

using FirebirdSql.Data.FirebirdClient;

namespace DataStudio.Sample.Firebird;

/// <summary>
/// The databases the sample shows, made ready before the host is built: on a throwaway server of its own, or on a configured one, which is read as it is unless the sample was
/// told it may write (<see cref="SampleSettings.AllowDataGeneration" />). A database file (<see cref="SampleSettings.DatabaseFile" />) is shown as a copy of it on a throwaway
/// server, with nothing of the demo's beside it.
/// </summary>
/// <remarks>
/// <b>Writing to a configured server is asked for, never assumed.</b> With leave, the database the connection string names is made when it does not exist and seeded when it has no
/// table of its own, with a second database beside it; a database that already holds tables the sample did not make is read as it is.
/// </remarks>
internal sealed class SampleFirebird : IAsyncDisposable
{
    /// <summary>The login the SQL console runs as, which may only select.</summary>
    public const string ConsoleUser = "STUDIO_CONSOLE";

    /// <summary>The console login's password.</summary>
    public const string ConsolePassword = "console";

    private const string DemoDatabaseName = "demo.fdb";
    private const string ReportingDatabaseName = "reporting.fdb";

    private readonly EphemeralFirebird? server;

    private SampleFirebird(EphemeralFirebird? server, string main) => (this.server, Main) = (server, main);

    /// <summary>The application's connection string for the main database.</summary>
    public string Main { get; }

    /// <summary>The second, small database's, or <see langword="null" /> when the sample made none.</summary>
    public string? Reporting { get; private set; }

    /// <summary>The console login's connection string, or <see langword="null" /> when the console runs as the application's own login.</summary>
    public string? Console { get; private set; }

    /// <summary>The file of this machine whose copy <see cref="Main" /> reads, or <see langword="null" />.</summary>
    public string? CopiedFrom { get; private init; }

    /// <summary>Whether the databases are the sample's to write to, which its traffic is.</summary>
    public bool IsOurs { get; private set; }

    /// <summary>The throwaway server, or <see langword="null" /> when a configured one is used.</summary>
    public EphemeralFirebird? Server => server;

    /// <summary>Starts the server when none is configured, and makes the databases.</summary>
    /// <param name="settings">What was asked.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    public static async Task<SampleFirebird> StartAsync(SampleSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.ConnectionString is { } configured)
        {
            SampleFirebird existing = new(null, configured);

            if (!settings.AllowDataGeneration)
            {
                System.Console.WriteLine("Data Studio Firebird sample: reading the database SAMPLE_FIREBIRD names, as it is. The sample writes nothing to it.");
                return existing;
            }

            FbConnectionStringBuilder sibling = new(configured);
            sibling.Database = Sibling(sibling.Database);
            await existing.PrepareAsync(sibling.ConnectionString, configured, settings, cancellationToken);
            return existing;
        }

        if (settings.DatabaseFile is { } file)
        {
            return await CopyAsync(Path.GetFullPath(file), settings.Image, cancellationToken);
        }

        EphemeralFirebird started = await EphemeralFirebird.StartAsync(settings.Image ?? EphemeralFirebird.DefaultImage, cancellationToken: cancellationToken);
        SampleFirebird sample = new(started, started.ConnectionString(EphemeralFirebird.DataFolder + DemoDatabaseName));

        try
        {
            await ExecuteAsync(started.AdministratorConnectionString, "grant create database to user " + EphemeralFirebird.Owner, cancellationToken);
            await sample.PrepareAsync(
                started.ConnectionString(EphemeralFirebird.DataFolder + ReportingDatabaseName),
                started.AdministratorConnectionString,
                settings,
                cancellationToken);
        }
        catch
        {
            await started.DisposeAsync();
            throw;
        }

        return sample;
    }

    /// <summary>
    /// A throwaway server of the file's generation with a copy of the file, read as its administrator: no native library on this machine, and the file is not touched. The copy
    /// is not the sample's to write to - no demo data, no traffic, no login made in it - and goes with the server.
    /// </summary>
    private static async Task<SampleFirebird> CopyAsync(string file, string? image, CancellationToken cancellationToken)
    {
        DatabaseFileHeader header = DatabaseFileHeader.Read(file);

        image ??= header.Image ?? throw new InvalidOperationException(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{file} has on-disk structure {header.Major}.{header.Minor}, which the sample knows no server image for (12.x is Firebird 3.0's, 13.0 is 4.0's, 13.1 is 5.0's). Name one in DATASTUDIO_FIREBIRD_IMAGE."));

        EphemeralFirebird started = await EphemeralFirebird.StartAsync(image, file, cancellationToken);
        string main = started.ConnectionString(EphemeralFirebird.CopiedFile, EphemeralFirebird.Administrator, EphemeralFirebird.AdministratorPassword);

        return new SampleFirebird(started, main) { CopiedFrom = file };
    }

    /// <summary>Removes the throwaway server, when the sample started one.</summary>
    public async ValueTask DisposeAsync()
    {
        FbConnection.ClearAllPools();

        if (server is not null)
        {
            await server.DisposeAsync();
        }
    }

    /// <summary>The second database's path: beside the first, with <c>_reporting</c> in its name.</summary>
    internal static string Sibling(string database)
    {
        int dot = database.LastIndexOf('.');
        int slash = Math.Max(database.LastIndexOf('/'), database.LastIndexOf('\\'));

        return dot > slash + 1 ? database[..dot] + "_reporting" + database[dot..] : database + "_reporting";
    }

    /// <summary>Makes and seeds both databases, and the console's login.</summary>
    /// <param name="reporting">The second database's connection string.</param>
    /// <param name="administrator">A login that may create a user.</param>
    /// <param name="settings">What was asked.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    private async Task PrepareAsync(string reporting, string administrator, SampleSettings settings, CancellationToken cancellationToken)
    {
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();

        if (!await DemoSeeder.EnsureMainAsync(Main, settings.Rows, cancellationToken))
        {
            System.Console.WriteLine("Data Studio Firebird sample: the database holds tables the sample did not make, so it is read as it is and nothing is written to it.");
            return;
        }

        IsOurs = true;

        if (await DemoSeeder.EnsureReportingAsync(reporting, cancellationToken))
        {
            Reporting = reporting;
        }

        if (settings.ConsoleLogin)
        {
            Console = await CreateConsoleLoginAsync(administrator, cancellationToken);
        }

        System.Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Data Studio Firebird sample: the demo databases are ready in {watch.Elapsed.TotalSeconds:0.0} s."));
    }

    /// <summary>
    /// The login that may only select: made when the server has none of that name (one that is there already is never altered), granted select on every table and view of both
    /// databases, and used only if it can sign in. A failure says so and leaves the console on the application's login.
    /// </summary>
    private async Task<string?> CreateConsoleLoginAsync(string administrator, CancellationToken cancellationToken)
    {
        try
        {
            try
            {
                await ExecuteAsync(administrator, "create user " + ConsoleUser + " password '" + ConsolePassword + "'", cancellationToken);
            }
            catch (FbException)
            {
                // A server that was used before has the login; whether it signs in is what is tested next.
            }

            foreach (string database in Reporting is null ? [Main] : new[] { Main, Reporting })
            {
                await DemoSeeder.GrantSelectAsync(database, ConsoleUser, cancellationToken);
            }

            FbConnectionStringBuilder console = new(Main) { UserID = ConsoleUser, Password = ConsolePassword };
            await using FbConnection connection = new(console.ConnectionString + ";Pooling=false");
            await connection.OpenAsync(cancellationToken);
            return console.ConnectionString;
        }
        catch (FbException exception)
        {
            System.Console.WriteLine("Data Studio Firebird sample: no console login (" + exception.Message.ReplaceLineEndings(" ") + "). The console runs as the application's login.");
            return null;
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql, CancellationToken cancellationToken)
    {
        await using FbConnection connection = new(connectionString + ";Pooling=false");
        await connection.OpenAsync(cancellationToken);
        await using FbCommand command = new(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
