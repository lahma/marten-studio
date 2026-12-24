using System.Data.Common;

using Microsoft.Extensions.Options;

using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>
/// The console's login cannot be used for a source. The message is a sentence of the studio's own, and nothing of the application's exception is kept with it, so that
/// whatever logs or shows this one cannot carry what the connection string holds.
/// </summary>
internal sealed class FirebirdConsoleLoginException(string message) : FirebirdModuleException(message);

/// <summary>
/// <c>ConsoleDataSource</c> (D58): the user, password and role the SQL console and its plans run as, against the database the source names. Nothing else of it is used,
/// and a data source that names another server is refused, so that a password never travels to a server it was not meant for. The browser never asks.
/// </summary>
internal sealed class FirebirdConsoleLogin
{
    private readonly IOptions<FirebirdOptions> options;
    private readonly FirebirdSourceRegistry registry;
    private readonly Lock gate = new();
    private DbDataSource? built;

    /// <param name="options">The module's options.</param>
    /// <param name="registry">The module's registry: the factory is called with its <c>FactoryServices</c>, as a source's factory is.</param>
    public FirebirdConsoleLogin(IOptions<FirebirdOptions> options, FirebirdSourceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(registry);

        this.options = options;
        this.registry = registry;
    }

    /// <summary>Whether the host gave the console a login of its own.</summary>
    public bool IsConfigured => options.Value.ConsoleDataSource is not null;

    /// <summary>
    /// The database the console runs against: <paramref name="database" /> itself when the host gave the console no login, and otherwise the same database with that
    /// login.
    /// </summary>
    /// <param name="database">The resolved database.</param>
    /// <exception cref="FirebirdConsoleLoginException">
    /// The data source could not be built, is not a singleton of the container's, is not Firebird's, or names another server.
    /// </exception>
    public FirebirdDatabase Apply(FirebirdDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        if (options.Value.ConsoleDataSource is not { } factory)
        {
            return database;
        }

        FirebirdConnectionSettings login = LoginOf(factory);

        if (login.RunsTogether)
        {
            throw new FirebirdConsoleLoginException(FirebirdWords.ConnectionStringRunsTogether);
        }

        return database.Settings.IsSameServer(login)
            ? database.WithSettings(database.Settings.WithLoginOf(login))
            : throw new FirebirdConsoleLoginException(FirebirdWords.ConsoleDataSourceAnotherServer);
    }

    /// <summary>What the host's data source says, everything of it that is the application's code held to one of the studio's sentences.</summary>
    private FirebirdConnectionSettings LoginOf(Func<IServiceProvider, DbDataSource> factory)
    {
        try
        {
            DbDataSource source = Build(factory);

            return FirebirdSourceRegistry.IsFirebird(source)
                ? FirebirdConnectionSettings.Parse(source.ConnectionString)
                : throw new FirebirdConsoleLoginException(FirebirdWords.ConsoleDataSourceNotFirebird);
        }
        catch (StudioSourceRefusedException refusal)
        {
            // The studio's own refusal, in the words the registry says it in.
            throw new FirebirdConsoleLoginException(refusal.Message);
        }
        catch (Exception exception) when (exception is not FirebirdConsoleLoginException)
        {
            // A cancellation included: the factory is handed no token, so there is none of the studio's to let through.
            throw new FirebirdConsoleLoginException(FirebirdWords.ConsoleDataSourceFailed(exception.GetType().FullName!));
        }
    }

    /// <summary>Calls the factory once and keeps what it answered; a failure is not kept.</summary>
    private DbDataSource Build(Func<IServiceProvider, DbDataSource> factory)
    {
        lock (gate)
        {
            return built ??= factory(registry.FactoryServices) ?? throw new FirebirdConsoleLoginException(FirebirdWords.ConsoleDataSourceNotBuilt);
        }
    }
}
