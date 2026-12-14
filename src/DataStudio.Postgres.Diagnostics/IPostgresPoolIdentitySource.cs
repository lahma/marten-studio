using Npgsql;

namespace DataStudio.Postgres;

/// <summary>
/// The Npgsql data sources a host already holds, handed to the studio only so that it can tell which database and login a
/// <em>named</em> pool of this process connects to (C18, Connection pools): never as data sources to list, browse or sweep.
/// Register one or more in the container; the studio finds them there, under <c>AddPostgres()</c>, <c>AddMarten()</c> and
/// <c>AddPostgresDiagnostics()</c> alike.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> Npgsql reports a pool to its meter under the data source's <c>Name</c>, or on Npgsql 11 under its
/// <c>Application Name</c> when it has no name, and neither says where the pool connects. The studio finds out by looking at the
/// data sources it already holds; a host that keeps several per-purpose pools to one database as one login, each with an
/// <c>Application Name</c> of its own, and gives the studio a separate pool of its own, would otherwise have to list every one of
/// them as a studio source to have C18 judge them. This is the way to say which database and login they connect to without that.
/// </para>
/// <para>
/// <b>Return data sources the application already holds.</b> One built here is a new pool, which the advisor would then count.
/// The studio never opens a connection through them, browses, sweeps, disposes or keeps them: it reads only what identifies a
/// pool (the servers, the database and the login, from the connection string, never connecting) and keeps nothing but counts.
/// None of what it reads - host, port, database, login, <c>Application Name</c>, pool name or connection string - is shown,
/// logged or exported. They never become a source: not in the scope picker, the sweep, an authorization decision or a resource.
/// </para>
/// <para>
/// <b>When it is asked.</b> Only while a health sweep or the Connection page has a named pool it could not identify through the
/// data sources the studio holds, after those, within the sweep's <c>QueryTimeout</c>; never at registration or startup, and never
/// when every pool's name already says where it connects. One read looks at no more than 256 data sources in all, the
/// studio's own and the ones this hands over; the pools of any beyond that are "not identified". An exception, a slow answer, a <see langword="null" /> result
/// or a <see langword="null" /> element leaves the pools it would have identified "not identified" and breaks nothing.
/// </para>
/// <para>
/// <b>Register it as a singleton, and do not block.</b> It is called on a thread-pool thread and given up at the budget, and while an
/// earlier call of a source of the same type has not returned, no source of that type is asked: the read waits for it within its
/// budget. It may be asked on every sweep of
/// every database: return what you already hold, without blocking and without building one.
/// </para>
/// <para>New members are added only as default interface members.</para>
/// </remarks>
public interface IPostgresPoolIdentitySource
{
    /// <summary>
    /// The data sources this application already holds, whose pools may be named in the process: its keyed or registered
    /// <see cref="NpgsqlDataSource" />s, not new ones.
    /// </summary>
    /// <returns>The data sources, or an empty sequence.</returns>
    IEnumerable<NpgsqlDataSource> GetDataSources();
}
