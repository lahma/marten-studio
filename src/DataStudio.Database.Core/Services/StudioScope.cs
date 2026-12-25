namespace DataStudio.Database.Services;

/// <summary>
/// What the studio is currently about: one source, one of its databases, and optionally one tenant.
/// </summary>
/// <remarks>
/// <para>
/// Every data-service method takes one of these and resolves it; none accepts a source or a database
/// object. That is the whole point: a resolved source or database has already passed authorization, and a
/// method that accepted one would make it possible to skip the check by passing something that was
/// resolved for a different purpose.
/// </para>
/// <para>
/// All three members are strings because all three arrive from the URL (plan D9): a link someone pastes
/// into a chat has to reopen the same thing. None of them is ever concatenated into SQL or handed to
/// anything that would create a database; the resolver matches them against what the source already knows.
/// </para>
/// </remarks>
/// <param name="StoreKey">The source's registration key - <c>default</c>, or an ancillary store's marker type name.</param>
/// <param name="DatabaseId">The database's stable identity (<c>IStudioDatabase.Identity</c>), never a connection string.</param>
/// <param name="TenantId">The tenant, or <see langword="null" /> for a view that spans all of them.</param>
internal sealed record StudioScope(string StoreKey, string DatabaseId, string? TenantId);

/// <summary>The two policies of a module that decide about a scope.</summary>
internal enum StudioPolicyKind
{
    /// <summary>The policy that decides which source, database and tenant a visitor may reach.</summary>
    Scope,

    /// <summary>The policy asked with a capability named - the scope policy, when the host configured no other.</summary>
    Write,
}

/// <summary>
/// What resolving a scope throws when the visitor may not have it.
/// </summary>
/// <remarks>
/// Thrown <em>before</em> anything is looked up, so a source the visitor may not see and a source that does
/// not exist are the same answer. A refusal that named the source would let anyone enumerate the sources,
/// databases and tenants of a process by watching which refusals differ - which is the one thing a
/// per-tenant policy exists to prevent.
/// </remarks>
internal sealed class StudioNotAuthorizedException : Exception, IStudioSentence
{
    /// <param name="scope">The scope that was refused.</param>
    /// <param name="refusedBy">The policy that refused it, when the caller knows.</param>
    public StudioNotAuthorizedException(StudioScope scope, StudioPolicyKind? refusedBy = null)
        : base("Not authorized for the requested store, database or tenant.")
    {
        Scope = scope;
        RefusedBy = refusedBy;
    }

    /// <summary>The scope that was refused, for the audit entry. Never rendered to the visitor.</summary>
    public StudioScope Scope { get; }

    /// <summary>
    /// The policy that refused, which the resolver always says; <see langword="null" /> when what threw did not ask one policy at a time, or refused by a rule that is no policy (a row of another tenant).
    /// </summary>
    public StudioPolicyKind? RefusedBy { get; }
}

/// <summary>
/// What resolving a scope throws when the source is registered but will not build.
/// </summary>
internal sealed class StudioStoreUnavailableException : Exception, IStudioSentence
{
    /// <param name="storeKey">The registration key.</param>
    /// <param name="reason">What the failure said.</param>
    /// <param name="sourceNoun">The studio's noun for a source: a store module's <c>store</c>.</param>
    /// <param name="innerException">
    /// What the host's code threw, when this wraps one: kept for the server log, never part of <see cref="Exception.Message" />.
    /// </param>
    public StudioStoreUnavailableException(string storeKey, string reason, string sourceNoun, Exception? innerException = null)
        : base($"{Capitalized(sourceNoun)} '{storeKey}' could not be built: {reason}", innerException)
    {
        StoreKey = storeKey;
        Reason = reason;
    }

    /// <summary>The registration key of the source that would not build.</summary>
    public string StoreKey { get; }

    /// <summary>What the failure said, rendered in the region that could not be drawn.</summary>
    public string Reason { get; }

    // The message is a sentence a page shows as it is, so it starts as one; a noun is a module's word, said in the middle of others.
    private static string Capitalized(string noun) => noun.Length == 0 ? noun : char.ToUpperInvariant(noun[0]) + noun[1..];
}

/// <summary>
/// A host's database source did not answer within the studio's <c>QueryTimeout</c>. The message is the studio's own sentence
/// (the source's registered key, a bounded name, the limit) and may be shown; a <see cref="TimeoutException" /> the host's
/// own code threw is not this type, and its words never are.
/// </summary>
internal sealed class StudioSourceTimeoutException : TimeoutException, IStudioSentence
{
    /// <param name="message">The studio's sentence.</param>
    /// <param name="innerException">The cancellation that ran out.</param>
    public StudioSourceTimeoutException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
