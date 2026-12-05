using Microsoft.Data.Sqlite;

using SQLitePCL;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Services.Database;

/// <summary>
/// What SQLite does for the kit's SQL console (P205B): an advisory check, the Explain prefix, the refusal of a library older than 3.50.2, and the one statement run on the guarded
/// connection (D52). The gate, the audit and the log are the kit's (<see cref="DatabaseConsoleService" />, D51); the guard is the connection's, so the studio parses nothing to decide
/// what may run.
/// </summary>
/// <remarks>
/// <para>
/// <b>Exactly one statement, and the guard decides.</b> A statement that writes is refused by the authorizer while SQLite prepares it, so nothing ran; SQLite's own prepare tail says
/// whether a second statement follows (<see cref="SqliteConsoleRunner" />). This class's <see cref="Check" /> says only what it can without parsing: nothing to run, and an
/// <c>EXPLAIN</c> where the kit refuses an Explain button.
/// </para>
/// <para>
/// <b>CVE-2025-6965.</b> A statement a visitor typed can reach the memory corruption a library older than 3.50.2 has; the statements the studio builds cannot. Such a library, or one
/// whose version cannot be read, refuses every run and every plan (<see cref="RefuseBeforeRun" />), with no override: a distribution that patched an older version is updated, or the
/// console stays off.
/// </para>
/// </remarks>
internal sealed class SqliteConsoleEngine : IDatabaseConsoleEngine
{
    private readonly TimeProvider timeProvider;
    private readonly Func<string?> readLibraryVersion;
    private readonly object gate = new();
    private string? libraryVersion;

    /// <summary>Creates the engine over the library the application loaded and the system clock.</summary>
    public SqliteConsoleEngine()
        : this(null, null)
    {
    }

    /// <summary>Creates the engine with the clock of the runner's budget and the way the library's version is read: the seams a test drives.</summary>
    /// <param name="timeProvider">The clock; the system's when <see langword="null" />.</param>
    /// <param name="readLibraryVersion">Reads the library's version without a connection; <c>sqlite3_libversion()</c> when <see langword="null" />.</param>
    internal SqliteConsoleEngine(TimeProvider? timeProvider, Func<string?>? readLibraryVersion)
    {
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.readLibraryVersion = readLibraryVersion ?? LibraryVersion;
    }

    /// <inheritdoc />
    public ConsoleExplainModes ExplainModes => ConsoleExplainModes.Plan;

    /// <inheritdoc />
    public bool HasNotices => false;

    /// <inheritdoc />
    public IReadOnlyList<(string Title, string Snippet, string? Alias)> Examples => SqliteConsoleStatements.Examples;

    /// <inheritdoc />
    public ConsoleGuardResult Check(string? statement)
    {
        if (string.IsNullOrWhiteSpace(statement))
        {
            return new ConsoleGuardResult(false, "Empty", SqliteWords.ConsoleEmpty, null, 0);
        }

        // SQLite stops reading a statement at a NUL, so what follows would be audited and never run: refused, so that the record is what ran.
        int nul = statement.IndexOf('\0', StringComparison.Ordinal);

        if (nul >= 0)
        {
            return new ConsoleGuardResult(false, "NulCharacter", SqliteWords.ConsoleNul, null, nul);
        }

        string? word = SqliteConsoleStatements.FirstWord(statement, out int start);

        return word is null
            ? new ConsoleGuardResult(false, "Empty", SqliteWords.ConsoleOnlyComments, null, 0)
            : new ConsoleGuardResult(true, string.Empty, string.Empty, word, start, IsExplain: string.Equals(word, "explain", StringComparison.OrdinalIgnoreCase));
    }

    /// <inheritdoc />
    /// <remarks>A string prefix and nothing else: the kit asks it before the gate, so it opens no connection, reads no library and prepares nothing (REVIEW-2G, B5).</remarks>
    public ConsoleSent Wrap(string statement, SqlExplain explain) => SqliteConsoleStatements.Wrap(statement, explain);

    /// <inheritdoc />
    public ConsoleRefusal? RefuseBeforeRun()
    {
        string? version = Version();

        if (version is null || !SqliteLibrary.TryParseVersion(version, out Version? parsed))
        {
            // Fail closed: a version that cannot be read is not one that is known to be fixed.
            return new ConsoleRefusal("LibraryUnreadable", SqliteWords.ConsoleLibraryUnreadable);
        }

        return SqliteLibrary.IsBelowCve20256965Fix(parsed) ? new ConsoleRefusal("LibraryTooOld", SqliteWords.ConsoleLibraryTooOld(version)) : null;
    }

    /// <inheritdoc />
    public async Task<ConsoleOutcome> RunAsync(ResolvedSource resolved, ConsoleStatement statement, ConsoleLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(limits);

        SqliteStatementRunner runner = new(limits.Timeout, timeProvider);

        try
        {
            return await runner
                .RunAsync(resolved.Target, connection => SqliteConsoleRunner.Run(connection, statement.Sent, limits), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (StudioSourceTimeoutException)
        {
            // The budget ran out and SQLite stopped the statement: the statement's error, as a value, and the connection is already closed.
            return new ConsoleOutcome([], [], false, limits.Timeout, [], SqliteConsoleErrors.TimedOut(limits.Timeout));
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode != SqliteResultCodes.Interrupt)
        {
            // The connection could not be opened, or guarded: nothing ran, and SQLite's own words, which can carry a path, are never said.
            return new ConsoleOutcome([], [], false, TimeSpan.Zero, [], SqliteConsoleErrors.FromConnection(exception.SqliteExtendedErrorCode))
            {
                ConnectionFailed = true,
            };
        }
    }

    /// <inheritdoc />
    public string? DescribeError(SqlError error, TimeSpan timeout, DatabaseText text) => SqliteConsoleErrors.Describe(error, timeout, text);

    /// <inheritdoc />
    /// <remarks>SQLite gives no offset of an error. The one statement's refusal has a position - the first character after the first statement - which is in the statement as sent.</remarks>
    public int ErrorOffset(SqlError error, ConsoleSent sent)
    {
        ArgumentNullException.ThrowIfNull(error);

        int position = error.Position - 1 - sent.PrefixLength;

        return error.Position > 0 && position >= 0 ? position : -1;
    }

    /// <summary>The library's version, read once it has been read: it cannot change in a process. A version that cannot be read is asked again, so a provider set later is found.</summary>
    private string? Version()
    {
        lock (gate)
        {
            if (libraryVersion is not null)
            {
                return libraryVersion;
            }

            string? read;

            try
            {
                read = readLibraryVersion();
            }
            catch (Exception)
            {
                // Whatever the read threw - a provider that is not set, a library that will not load - is a version that cannot be read: the refusal, audited, and never an exception past the gate.
                return null;
            }

            if (!string.IsNullOrWhiteSpace(read) && SqliteLibrary.TryParseVersion(read, out _))
            {
                libraryVersion = read;
            }

            return read;
        }
    }

    private static string? LibraryVersion()
    {
        // The provider is set by SqliteConnection's static initialization, so a process whose first SQLite use is the console would find none: it is run first, and what is read is the
        // library a connection would load. A failure of either is a version that cannot be read (the caller fails closed).
        try
        {
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(SqliteConnection).TypeHandle);

            return raw.sqlite3_libversion().utf8_to_string();
        }
        catch (Exception)
        {
            return null;
        }
    }
}
