namespace DataStudio.Firebird;

/// <summary>
/// A set of this application's Firebird databases that the application lists itself: a database per tenant, say. Named with <see cref="FirebirdOptions.AddDatabaseSource" />.
/// </summary>
/// <remarks>
/// <para>
/// <b>Listing is cheap and changes nothing.</b> <see cref="ListAsync" /> names the databases and must not create one, run DDL or open a connection. The studio lists at
/// most once a minute, and again when a visitor asks for a refresh. It asks <see cref="GetConnectionStringAsync" /> only for a database somebody opens or a sweep reaches.
/// </para>
/// <para>
/// <b>Your connection strings, which the studio never shows.</b> The studio reads through connections of its own that it builds from the string you return: your server,
/// database, login, role, wire encryption and compression, always UTF8, and none of your pool's settings. The string is never shown, logged or audited. A string that
/// asks for the embedded engine (<c>ServerType=Embedded</c>) keeps that and its <c>Client Library</c>, and the engine is loaded into this process.
/// </para>
/// <para>
/// <b>Names are identities.</b> A name keys authorization, the caches and the audit log, so it must stay the same for the same database, including if the database moves.
/// It must match <c>^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$</c> and be unique, case-insensitively, within the source and across every other source's database names. A name
/// that is not is left out and logged.
/// </para>
/// <para>New members are added only as default interface members.</para>
/// </remarks>
public interface IFirebirdDatabaseSource
{
    /// <summary>The databases' names, in the order the studio should list and sweep them.</summary>
    /// <param name="cancellationToken">Cancelled after <c>QueryTimeout</c>.</param>
    IAsyncEnumerable<string> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The application's own connection string for <paramref name="name" />, or <see langword="null" /> when it is no longer one of this source's databases.
    /// </summary>
    /// <param name="name">A name <see cref="ListAsync" /> returned.</param>
    /// <param name="cancellationToken">Cancelled after <c>QueryTimeout</c>.</param>
    ValueTask<string?> GetConnectionStringAsync(string name, CancellationToken cancellationToken);
}
