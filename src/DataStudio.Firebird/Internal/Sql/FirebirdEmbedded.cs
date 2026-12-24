using System.Data.Common;
using System.Runtime.InteropServices;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>
/// No connection could be opened, for a reason the module has a sentence for: a connection string that cannot be used, or an embedded engine that could not be loaded or
/// could not open its database file. The sentence is chosen by the error code and never by the provider's words, which name the file's path or a value of the string.
/// </summary>
internal sealed class FirebirdOpenException(string message, Exception? innerException = null) : FirebirdModuleException(message, innerException);

/// <summary>
/// What the module does for the embedded engine (<c>ServerType=Embedded</c>), which runs Firebird inside this process: the data source over a database file, and what
/// a failure to open says. The guard (D58) is the same as for a server.
/// </summary>
/// <remarks>
/// <para>
/// <b>The client library is loaded here first.</b> The provider (10.3.4) registers a call of the library's to make when the process ends as soon as it is asked
/// for one, before it has loaded it: for a library that cannot be loaded that call throws then, and the application dies of an unhandled exception at shutdown. So the
/// provider is never asked for a library that does not load.
/// </para>
/// <para>
/// <b>One library for the process.</b> An engine's plugins find their client library by its name, and get the one loaded first: with the libraries of two generations in
/// one process the second one's reads fail (3.0 and 5.0, either first), or its statistics (4.0 before 5.0). So the first library read through is the only one. One the
/// application has loaded for itself is not seen here.
/// </para>
/// </remarks>
internal static class FirebirdEmbedded
{
    /// <summary>What <see cref="FirebirdOptions.AddDatabaseFile" /> logs in as: the embedded engine reads everything for it.</summary>
    internal const string User = "SYSDBA";

    /// <summary>The password of that string: the engine checks none, and its services (the statistics) refuse an empty one.</summary>
    internal const string PlaceholderPassword = "embedded";

    // The server's error codes (iberror.h).
    private const int NoPermission = 335544352;
    private const int NotADatabase = 335544323;
    private const int InputOutput = 335544344;
    private const int SystemRequest = 335544373;
    private const int UnsupportedStructure = 335544379;
    private const int OpenFailed = 335544734;
    private const int AlreadyOpened = 335545107;

    // What every client library of Firebird's has and a library of another product has not; the provider's call at the end of the process.
    private const string ShutdownExport = "fb_shutdown";

    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, nint> Loaded = new(StringComparer.Ordinal);

    // The library this process reads through, by the operating system's handle: one file named in two ways is one library.
    private static nint current;

    /// <summary>A data source over the database file at <paramref name="path" />, in the embedded engine. Creating it touches no file and no library.</summary>
    /// <param name="path">The database file.</param>
    /// <param name="clientLibrary">The engine's client library, or <see langword="null" /> for the provider's default name.</param>
    public static DbDataSource DataSource(string path, string? clientLibrary)
    {
        FbConnectionStringBuilder builder = new()
        {
            ServerType = FbServerType.Embedded,
            Database = path,
            UserID = User,
            Password = PlaceholderPassword,
            Charset = "UTF8",
        };

        if (clientLibrary is not null)
        {
            builder.ClientLibrary = clientLibrary;
        }

        return FirebirdClientFactory.Instance.CreateDataSource(builder.ConnectionString);
    }

    /// <summary>
    /// <paramref name="open" />, and for an embedded source: the client library loaded before the provider asks for it, and a failure said in a sentence of the
    /// module's.
    /// </summary>
    /// <typeparam name="T">What opening gives.</typeparam>
    /// <param name="settings">The source's settings.</param>
    /// <param name="open">Opens the connection.</param>
    /// <exception cref="FirebirdOpenException">The library could not be loaded, or the file could not be opened.</exception>
    public static async Task<T> OpeningAsync<T>(FirebirdConnectionSettings settings, Func<Task<T>> open)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(open);

        if (!settings.IsEmbedded)
        {
            return await open().ConfigureAwait(false);
        }

        if (WhyNotUsed(settings.ClientLibrary) is { } reason)
        {
            throw new FirebirdOpenException(reason);
        }

        try
        {
            return await open().ConfigureAwait(false);
        }
        catch (Exception exception) when (Explain(exception) is not null)
        {
            throw Explain(exception)!;
        }
    }

    /// <summary>What a failure to open an embedded database is to a page, or <see langword="null" /> for one this has no sentence for.</summary>
    /// <param name="exception">The failure.</param>
    internal static FirebirdOpenException? Explain(Exception exception) => exception switch
    {
        FbException firebird => Words(firebird.ErrorCode, [.. firebird.Errors.Select(static x => x.Number)], OperatingSystem.IsWindows()) is { } words
            ? new FirebirdOpenException(words, firebird)
            : null,

        // A library that lacks an entry point the provider calls is none it can use.
        DllNotFoundException or BadImageFormatException or EntryPointNotFoundException => new FirebirdOpenException(NotLoaded, exception),
        _ => null,
    };

    /// <summary>
    /// The sentence for the error <paramref name="code" /> with its status <paramref name="vector" />: the codes and the numbers the server put there, such as the
    /// operating system's error number after a failed open, and the two structure versions of a file of another generation.
    /// </summary>
    /// <param name="code">The error code.</param>
    /// <param name="vector">The number of each item of the status vector.</param>
    /// <param name="windows">Whether the numbers of the operating system are Windows'.</param>
    internal static string? Words(int code, IReadOnlyList<int> vector, bool windows)
    {
        ArgumentNullException.ThrowIfNull(vector);

        return code switch
        {
            // The code, the file, then what was found and what is read.
            UnsupportedStructure => vector.Count >= 6
                ? FirebirdWords.DatabaseFileOfAnotherGeneration(vector[2], vector[3], vector[4], vector[5])
                : FirebirdWords.DatabaseFileOfAnUnknownGeneration,
            NoPermission => FirebirdWords.DatabaseFileNotWritable,
            NotADatabase => FirebirdWords.DatabaseFileNotADatabase,
            SystemRequest => FirebirdWords.EngineRefusedByTheSystem,
            InputOutput => InputOutputWords(vector, windows),
            _ => null,
        };
    }

    private static string InputOutputWords(IReadOnlyList<int> vector, bool windows)
    {
        // Linux: another process holds the engine's lock on the file.
        if (vector.Contains(AlreadyOpened))
        {
            return FirebirdWords.DatabaseFileInUse;
        }

        int open = vector.ToList().IndexOf(OpenFailed);

        if (open < 0 || open + 1 >= vector.Count)
        {
            return FirebirdWords.DatabaseFileNotRead;
        }

        return (windows, vector[open + 1]) switch
        {
            // ENOENT and ERROR_FILE_NOT_FOUND, and Windows' ERROR_PATH_NOT_FOUND.
            (_, 2) or (true, 3) => FirebirdWords.DatabaseFileNotThere,

            // Windows: ERROR_SHARING_VIOLATION and ERROR_LOCK_VIOLATION.
            (true, 32 or 33) => FirebirdWords.DatabaseFileInUse,

            // ERROR_ACCESS_DENIED; EPERM, EACCES and EROFS.
            (true, 5) or (false, 1 or 13 or 30) => FirebirdWords.DatabaseFileNotWritable,
            _ => FirebirdWords.DatabaseFileNotRead,
        };
    }

    private static string NotLoaded => FirebirdWords.ClientLibraryNotLoaded(Environment.Is64BitProcess);

    /// <summary>Loads <paramref name="library" /> if nothing has, and says why nothing is read through it, or <see langword="null" />.</summary>
    /// <remarks>It is found as the provider's own import would find it, and stays loaded.</remarks>
    private static string? WhyNotUsed(string library)
    {
        lock (Gate)
        {
            if (!Loaded.TryGetValue(library, out nint handle))
            {
                if (!NativeLibrary.TryLoad(library, typeof(FbConnection).Assembly, null, out handle) || !NativeLibrary.TryGetExport(handle, ShutdownExport, out _))
                {
                    return NotLoaded;
                }

                Loaded.Add(library, handle);
            }

            if (current == 0)
            {
                current = handle;
            }

            return current == handle ? null : FirebirdWords.AnotherClientLibrary;
        }
    }
}
