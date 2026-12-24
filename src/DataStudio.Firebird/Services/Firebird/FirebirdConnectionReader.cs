using DataStudio.Database.Components.Shared;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>What the connection page shows of a Firebird database, beside what the server says of the studio's connection.</summary>
/// <param name="Keywords">The application's connection string by keyword, or <see langword="null" /> where it cannot be listed.</param>
/// <param name="Server">What the server says of the studio's own connection, or <see langword="null" /> where it could not be asked.</param>
/// <param name="Unanswered">Why the server could not be asked, in a sentence for the page.</param>
/// <param name="Triggers">Whether the database's triggers run for the studio's connections; only meaningful with <paramref name="Server" />.</param>
/// <param name="Console">Who the SQL console runs a statement as, in a sentence.</param>
/// <param name="Limit">The longest a read may run.</param>
internal sealed record FirebirdConnectionFacts(
    IReadOnlyList<ConnectionKeywordRow>? Keywords,
    FirebirdSessionFacts? Server,
    string? Unanswered,
    FirebirdTriggerState Triggers,
    string Console,
    TimeSpan Limit);

/// <summary>Reads how the database behind a scope is connected to, for the Firebird module's connection page.</summary>
internal interface IFirebirdConnectionReader
{
    /// <summary>
    /// The application's connection string by keyword (never the string, and no password), what the server says of the studio's own connection, and how the studio
    /// connects: behind the source policy alone, for none of it is the application's data or another user's. Never throws but for cancellation and a source that will not build.
    /// </summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<FirebirdPageRead<FirebirdConnectionFacts>> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default);
}

/// <summary><see cref="IFirebirdConnectionReader" />. A server that does not answer leaves the string's keywords and how the studio connects to be read.</summary>
internal sealed class FirebirdConnectionReader(FirebirdPageSource pages, FirebirdConsoleLogin console, IDatabaseSettings settings) : IFirebirdConnectionReader
{
    /// <inheritdoc />
    public Task<FirebirdPageRead<FirebirdConnectionFacts>> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
        pages.ReadAsync(
            scope,
            FirebirdWords.ConnectionSubject,
            FirebirdWords.ConnectionUnreadable,
            ReadFactsAsync,
            cancellationToken);

    private async Task<FirebirdConnectionFacts> ReadFactsAsync(FirebirdDatabase database, FirebirdReader reader, CancellationToken cancellationToken)
    {
        FirebirdSessionFacts? server = null;
        string? unanswered = null;
        FirebirdTriggerState triggers = FirebirdTriggerState.Off;

        try
        {
            server = await reader.ReadAsync(database, FirebirdPageQueries.ReadSessionAsync, cancellationToken).ConfigureAwait(false);
            triggers = reader.TriggerStateOf(database);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            unanswered = FirebirdWords.ConnectionUnreadable(StudioHostFailure.Words(exception, FirebirdText.Instance));
        }

        return new FirebirdConnectionFacts(database.DescribeConnection(), server, unanswered, triggers, ConsoleSentence(database), settings.QueryTimeout);
    }

    /// <summary>Who the console runs as; a login that cannot be used says why in the studio's own words, which name the exception's type and never its words.</summary>
    private string ConsoleSentence(FirebirdDatabase database)
    {
        if (!console.IsConfigured)
        {
            return FirebirdWords.ConsoleRunsAsApplication;
        }

        try
        {
            return FirebirdWords.ConsoleRunsAs(FirebirdConnectionDescription.ShownName(console.Apply(database).Settings.User));
        }
        catch (FirebirdConsoleLoginException refused)
        {
            return refused.Message;
        }
    }
}
