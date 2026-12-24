using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>What one of the overview, the connection page and the storage page shows of a Firebird database, or why it shows nothing.</summary>
/// <typeparam name="TFacts">What the page reads of the database.</typeparam>
/// <param name="Facts">What was read, when it was.</param>
/// <param name="Refusal">Why the page shows nothing: a policy's refusal, or a source that is not there.</param>
/// <param name="Failure">Why the database could not be read, in a sentence for the page.</param>
/// <param name="ReadAt">When it was read.</param>
internal sealed record FirebirdPageRead<TFacts>(TFacts? Facts, string? Refusal, string? Failure, DateTimeOffset ReadAt)
    where TFacts : class;

/// <summary>Reads the database behind a scope for the Firebird module's overview.</summary>
internal interface IFirebirdOverviewReader
{
    /// <summary>
    /// The overview of <paramref name="scope" />'s database, behind the source policy alone: it reads no row of the host's own tables and names no user but the database's
    /// owner, so no capability is asked and nothing is audited (hard rule 5: it is not a read authorized like a write). Throws only for cancellation and for a source that will not build.
    /// </summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<FirebirdPageRead<FirebirdOverviewFacts>> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default);
}

/// <summary><see cref="IFirebirdOverviewReader" />: the server's and the database's own facts, through the module's reader (D58).</summary>
/// <remarks>Scoped, like every data service.</remarks>
internal sealed class FirebirdOverviewReader(FirebirdPageSource pages) : IFirebirdOverviewReader
{
    /// <inheritdoc />
    public Task<FirebirdPageRead<FirebirdOverviewFacts>> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
        pages.ReadAsync(
            scope,
            FirebirdWords.OverviewSubject,
            FirebirdWords.OverviewUnreadable,
            (database, reader, token) => reader.ReadAsync(database, FirebirdPageQueries.ReadOverviewAsync, token),
            cancellationToken);
}

/// <summary>
/// How the overview, the connection page and the storage page turn a scope into what they read: the source policy decides, what it refuses or does not find is a
/// sentence, and a database that cannot be read is another; a source that will not build is thrown, and the page shows it with a retry. A failure is a sentence on the page and a Debug line, never a Warning: these pages are read by whoever opens them, and a
/// database that cannot be reached is the application's own configuration answering.
/// </summary>
internal sealed class FirebirdPageSource
{
    private readonly StudioSourceResolver resolver;
    private readonly FirebirdReader reader;
    private readonly ILogger<FirebirdPageSource> logger;
    private readonly TimeProvider time;

    public FirebirdPageSource(StudioSourceResolver resolver, FirebirdReader reader, ILogger<FirebirdPageSource> logger, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(logger);

        this.resolver = resolver;
        this.reader = reader;
        this.logger = logger;
        this.time = time ?? TimeProvider.System;
    }

    /// <summary>Resolves <paramref name="scope" /> and runs <paramref name="read" /> over its database.</summary>
    /// <typeparam name="TFacts">What is read.</typeparam>
    /// <param name="scope">The visitor's scope; a database has no tenant, so one is dropped.</param>
    /// <param name="subject">What the page shows of the database, for the refusal's sentence.</param>
    /// <param name="unreadable">The sentence for a read that failed, from what a page may say of the failure.</param>
    /// <param name="read">The read.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    public async Task<FirebirdPageRead<TFacts>> ReadAsync<TFacts>(
        StudioScope scope,
        string subject,
        Func<string, string> unreadable,
        Func<FirebirdDatabase, FirebirdReader, CancellationToken, Task<TFacts>> read,
        CancellationToken cancellationToken)
        where TFacts : class
    {
        ArgumentNullException.ThrowIfNull(scope);

        (FirebirdDatabase? database, string? refusal) = await DatabasePageSource.ResolveAsync<FirebirdDatabase>(
            resolver, scope, FirebirdWords.PageNotAuthorized(subject), FirebirdWords.ReadsOnlyItsOwnDatabases, cancellationToken).ConfigureAwait(false);

        if (database is null)
        {
            return new FirebirdPageRead<TFacts>(null, refusal, null, time.GetUtcNow());
        }

        try
        {
            TFacts facts = await read(database, reader, cancellationToken).ConfigureAwait(false);
            return new FirebirdPageRead<TFacts>(facts, null, null, time.GetUtcNow());
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The page says neither Firebird's words nor a path, which no gate has masked; the server log has the exception, at Debug.
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(exception, "Data Studio could not read a Firebird page of database {DatabaseId}", database.Identity);
            }

            return new FirebirdPageRead<TFacts>(null, null, unreadable(StudioHostFailure.Words(exception, FirebirdText.Instance)), time.GetUtcNow());
        }
    }
}
