namespace DataStudio.Database.Services;

/// <summary>
/// What a service throws when the studio's own rule refuses an input before the operation runs - a typed confirmation that does not match, a scope that
/// needs a tenant, a setting that is off. The message is the studio's own sentence, and the audit tells it as refused, where any other exception from the
/// operation is failed (hard rule 5).
/// </summary>
/// <remarks>
/// An <see cref="InvalidOperationException" />, so a caller that catches that still does. A conflict with the data's state (a document that moved since it was read, a row another transaction holds) is
/// not a refusal and does not use it.
/// </remarks>
/// <param name="message">The studio's own sentence.</param>
internal sealed class StudioRefusedException(string message) : StudioSentenceException(message), IStudioRefusal;

/// <summary>
/// Marks an exception as the studio's own rule refusing an input before anything was handed to the database, the store or the daemon, so the audit tells it as
/// refused whatever its base type is. <see cref="StudioRefusedException" /> and <see cref="StudioUnknownNameException" /> are the two.
/// </summary>
internal interface IStudioRefusal : IStudioSentence;

/// <summary>
/// What a service throws when a name a visitor typed or followed names nothing the studio's own check against the store's configuration knows (a projection this store does not have),
/// before the store or the daemon is called. A <see cref="KeyNotFoundException" />, with the same message, because the page and the callers rely on that; the audit tells it as
/// refused. The resolution of a scope - a store, a database or a tenant that is not there - is not this, and stays a failure (<see cref="StudioSentence.NotFound" />).
/// </summary>
/// <param name="message">The studio's own sentence, which repeats only the name it was given, escaped and bounded.</param>
internal sealed class StudioUnknownNameException(string message) : KeyNotFoundException(message), IStudioRefusal;
