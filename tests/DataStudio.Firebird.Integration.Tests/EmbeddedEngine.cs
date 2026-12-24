using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using FirebirdSql.Data.FirebirdClient;
using FirebirdSql.Data.Services;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>
/// Firebird's embedded engine for the tests, and the databases made with it. On Windows it is the folder <see cref="FolderVariable" /> names (the unzipped Windows kit:
/// <c>fbclient.dll</c>, <c>plugins</c>, <c>intl</c>); on Linux that folder too when it is set, and otherwise the <c>/opt/firebird</c> of the default server's image,
/// copied out of its container, with the libraries of the image's that this machine has none of (<c>libtommath</c> on a runner and in the .NET images) put beside the
/// engine's own in the copy. No package brings an engine.
/// </summary>
public sealed class EmbeddedEngine : IAsyncLifetime
{
    /// <summary>The variable that names a folder holding an engine.</summary>
    public const string FolderVariable = "DATASTUDIO_FIREBIRD_ENGINE";

    /// <summary>The skip reason, which says how to run the class.</summary>
    public const string SkipReason =
        "No embedded Firebird engine. On Windows set DATASTUDIO_FIREBIRD_ENGINE to a folder of the unzipped Firebird Windows kit (the one with fbclient.dll, plugins and "
        + "intl) and run `dotnet test tests/DataStudio.Firebird.Integration.Tests --filter \"FullyQualifiedName~EmbeddedTests\"` again; on Linux the engine is copied "
        + "from the server image, which needs Docker.";

    private string? folder;
    private string? databases;
    private int made;

    /// <summary>Whether there is an engine to run on.</summary>
    public static bool IsAvailable => Configured is not null || (OperatingSystem.IsLinux() && DockerAvailability.IsAvailable);

    private static string? Configured => Environment.GetEnvironmentVariable(FolderVariable) is { Length: > 0 } named ? named : null;

    /// <summary>The engine's client library.</summary>
    public string ClientLibrary { get; private set; } = string.Empty;

    /// <summary>The engine's major version.</summary>
    public int Major { get; private set; }

    /// <summary>The folder the tests' databases are made in.</summary>
    public string Folder => databases!;

    public async ValueTask InitializeAsync()
    {
        if (!IsAvailable)
        {
            return;
        }

        databases = Directory.CreateTempSubdirectory("studio-embedded-").FullName;
        string root = Configured ?? await CopyFromTheImageAsync();
        ClientLibrary = OperatingSystem.IsWindows() ? Path.Combine(root, "fbclient.dll") : Path.Combine(root, "lib", "libfbclient.so");

        TestDatabase first = await CreateDatabaseAsync("first");
        await using FbConnection connection = new(first.Sysdba);
        await connection.OpenAsync();
        Major = FbServerProperties.ParseServerVersion(connection.ServerVersion).Major;
    }

    public ValueTask DisposeAsync()
    {
        FbConnection.ClearAllPools();

        foreach (string? temporary in (string?[]) [databases, folder])
        {
            if (temporary is not null)
            {
                try
                {
                    Directory.Delete(temporary, recursive: true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // The loaded engine can keep a file of its own open; the temporary folder is left to the system.
                }
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>A path for a file of one test's own.</summary>
    /// <param name="name">A literal of the calling test's.</param>
    public string NewPath(string name) =>
        Path.Combine(Folder, name + "_" + Interlocked.Increment(ref made).ToString(CultureInfo.InvariantCulture) + ".fdb");

    /// <summary>A database of its own, made by the owner, and the connection strings to reach it. The embedded engine takes a user's name and checks no password.</summary>
    /// <param name="name">A literal of the calling test's.</param>
    public async Task<TestDatabase> CreateDatabaseAsync(string name)
    {
        string path = NewPath(name);
        await FbConnection.CreateDatabaseAsync(ConnectionString(FirebirdServer.Owner, path), 8192, false, true);

        return new TestDatabase(
            ConnectionString(FirebirdServer.Owner, path),
            ConnectionString(FirebirdServer.Reader, path),
            ConnectionString("SYSDBA", path),
            path);
    }

    /// <summary>The connection string of the database at <paramref name="path" /> as <paramref name="user" />.</summary>
    public string ConnectionString(string user, string path, string? clientLibrary = null) =>
        new FbConnectionStringBuilder
        {
            ServerType = FbServerType.Embedded,
            ClientLibrary = clientLibrary ?? ClientLibrary,
            Database = path,
            UserID = user,
            Password = "embedded",
            Charset = "UTF8",
            Pooling = false,
        }.ConnectionString;

    private async Task<string> CopyFromTheImageAsync()
    {
        folder = Directory.CreateTempSubdirectory("studio-engine-").FullName;
        DefaultFirebird server = new();
        await server.InitializeAsync();

        try
        {
            string root = await server.CopyEngineAsync(folder);
            AddMissing(Path.Combine(folder, "system"), Path.Combine(root, "lib"));
            return root;
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    // Each library this machine has none of goes into the engine's own lib/, where the engine and its programs look already. Loading the copy by its path would
    // not do: an image can have the name as a link to a newer library (libtommath.so.0 to libtommath.so.1), which the loader then knows by the newer name only.
    private static void AddMissing(string copies, string libraries)
    {
        foreach (string copy in Directory.GetFiles(copies))
        {
            string name = Path.GetFileName(copy);

            // The machine's own is used wherever it has one.
            if (!NativeLibrary.TryLoad(name, out _))
            {
                File.Copy(copy, Path.Combine(libraries, name));
            }
        }
    }
}

/// <summary>A fact that needs the embedded engine: it skips with a reason when there is none (<see cref="EmbeddedEngine.SkipReason" />).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class EmbeddedFactAttribute : FactAttribute
{
    /// <summary>Wires up xunit's conditional skip.</summary>
    /// <param name="sourceFilePath">Supplied by the compiler.</param>
    /// <param name="sourceLineNumber">Supplied by the compiler.</param>
    public EmbeddedFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Skip = EmbeddedEngine.SkipReason;
        SkipType = typeof(EmbeddedEngine);
        SkipUnless = nameof(EmbeddedEngine.IsAvailable);
    }
}
