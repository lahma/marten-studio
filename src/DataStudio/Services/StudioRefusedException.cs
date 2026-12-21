namespace DataStudio.Services;

/// <summary>
/// What a service throws when the studio's own rule refuses an input before the operation runs - a typed confirmation that does not match, a stream id that is not usable, a
/// scope that needs a tenant, a setting that is off. The message is the studio's own sentence, and the audit tells it as <see cref="StudioActionOutcome.Refused" />, where any
/// other exception from the operation is <see cref="StudioActionOutcome.Failed" /> (hard rule 5).
/// </summary>
/// <remarks>
/// An <see cref="InvalidOperationException" />, so a caller that catches that still does. A conflict with the data's state (a version the stream is not at, a group with nothing to
/// skip) is not a refusal and does not use it.
/// </remarks>
internal sealed class StudioRefusedException : InvalidOperationException, IStudioRefusal
{
    /// <param name="message">The studio's own sentence.</param>
    public StudioRefusedException(string message)
        : base(message)
    {
    }

    /// <param name="message">The studio's own sentence.</param>
    /// <param name="innerException">What the refusal was made from.</param>
    public StudioRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Marks an exception as the studio's own rule refusing an input before anything was handed to the database, the store or the daemon, so the audit tells it as
/// <see cref="StudioActionOutcome.Refused" /> whatever its base type is. <see cref="StudioRefusedException" /> and <see cref="StudioUnknownNameException" /> are the two.
/// </summary>
internal interface IStudioRefusal
{
}

/// <summary>
/// What a service throws when a name a visitor typed or followed names nothing the studio's own check against the store's configuration knows (a projection this store does not have),
/// before the store or the daemon is called. A <see cref="KeyNotFoundException" />, with the same message, because the page and the callers rely on that; the audit tells it as
/// <see cref="StudioActionOutcome.Refused" />. The resolution of a scope - a store, a database or a tenant that is not there - is not this, and stays a failure.
/// </summary>
internal sealed class StudioUnknownNameException : KeyNotFoundException, IStudioRefusal
{
    /// <param name="message">The studio's own sentence, which repeats only the name it was given, escaped and bounded.</param>
    public StudioUnknownNameException(string message)
        : base(message)
    {
    }
}
