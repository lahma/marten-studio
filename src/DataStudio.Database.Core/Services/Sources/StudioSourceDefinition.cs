using System.Data.Common;

namespace DataStudio.Database.Services.Sources;

/// <summary>
/// One source a host named in a database module's options: a data source by <c>AddDataSource</c>, or a set of databases by
/// <c>AddDatabaseSource</c> - its name, and the factory that returns the application's own instance.
/// </summary>
/// <remarks>The unkeyed DI data source, <c>default</c>, is not one of these: it is found in the container.</remarks>
/// <typeparam name="TDataSource">The module's data source.</typeparam>
/// <typeparam name="TDatabaseSource">The module's interface for a host that lists its databases itself.</typeparam>
/// <param name="Name">The source's key.</param>
/// <param name="Kind">What it is.</param>
/// <param name="DataSource">For <see cref="StudioSourceKind.DataSource" />: the factory.</param>
/// <param name="DatabaseSource">For <see cref="StudioSourceKind.HostProvider" />: the factory.</param>
internal sealed record StudioSourceDefinition<TDataSource, TDatabaseSource>(
    string Name,
    StudioSourceKind Kind,
    Func<IServiceProvider, TDataSource>? DataSource,
    Func<IServiceProvider, TDatabaseSource>? DatabaseSource)
    where TDataSource : DbDataSource
    where TDatabaseSource : class
{
    /// <summary>A data source named by <c>AddDataSource</c>.</summary>
    public static StudioSourceDefinition<TDataSource, TDatabaseSource> ForDataSource(string name, Func<IServiceProvider, TDataSource> resolve) =>
        new(name, StudioSourceKind.DataSource, resolve, null);

    /// <summary>A set of databases named by <c>AddDatabaseSource</c>.</summary>
    public static StudioSourceDefinition<TDataSource, TDatabaseSource> ForDatabaseSource(string name, Func<IServiceProvider, TDatabaseSource> resolve) =>
        new(name, StudioSourceKind.HostProvider, null, resolve);
}

/// <summary>What the source registry and provider read of a database module's options.</summary>
/// <typeparam name="TDataSource">The module's data source.</typeparam>
/// <typeparam name="TDatabaseSource">The module's interface for a host that lists its databases itself.</typeparam>
/// <param name="IncludeDefaultDataSource">Whether the application's own unkeyed data source is offered.</param>
/// <param name="DataSources">What <c>AddDataSource</c> named, in call order.</param>
/// <param name="DatabaseSources">What <c>AddDatabaseSource</c> named, in call order.</param>
/// <param name="QueryTimeout">How long the host's own code may take to list its databases or to hand one over.</param>
internal readonly record struct StudioSourceOptions<TDataSource, TDatabaseSource>(
    bool IncludeDefaultDataSource,
    IReadOnlyList<StudioSourceDefinition<TDataSource, TDatabaseSource>> DataSources,
    IReadOnlyList<StudioSourceDefinition<TDataSource, TDatabaseSource>> DatabaseSources,
    TimeSpan QueryTimeout)
    where TDataSource : DbDataSource
    where TDatabaseSource : class;
