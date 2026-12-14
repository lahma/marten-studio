using System.Security.Claims;

using DataStudio.Kafka.Core.Logging;
using DataStudio.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Kafka.Services;

/// <summary>
/// The Kafka module's authorization (D35): the cluster and capability policies, asked about a <see cref="KafkaTopicResource" /> on every call.
/// </summary>
/// <remarks>
/// <para>
/// <b>It never asks the shell's policies, and never falls back to them.</b> <c>StoreAuthorizationPolicy</c>,
/// <c>SourceAuthorizationPolicy</c> and <c>WriteAuthorizationPolicy</c> are asked about <c>MartenStoreResource</c> or
/// <c>PostgresResource</c>, and their handlers are written for those types: handing one a <see cref="KafkaTopicResource" /> under
/// the same policy name is what D30 forbids. For the same reason the host's <c>StudioAuthorization</c> is not reused through a second
/// resource factory. With neither Kafka module policy set nothing is asked and everything passes.
/// </para>
/// <para>
/// <b>What a question asks.</b> A read (no capability) asks <see cref="KafkaOptions.ClusterAuthorizationPolicy" /> with
/// <see cref="KafkaTopicResource.Capability" /> <see langword="null" />. A capability's use asks the cluster policy first, capability unnamed - it
/// decides which topics the visitor may reach at all - and then <c>CapabilityAuthorizationPolicy ?? ClusterAuthorizationPolicy</c> with the
/// capability named (the capability policy falls back to the cluster policy, D5's write-policy fallback). A call that touches three topics asks about each of the
/// three; the visitor comes from the circuit's authentication state, and nothing is remembered beyond one sweep.
/// </para>
/// <para>
/// <b>A policy that cannot answer has allowed nothing.</b> When anything the host supplies for <em>one</em> question - the authentication state, the
/// authorization service, a policy's handler - throws, the answer is <see langword="false" />, written as event 9612 once per window per cluster and kind
/// of failure (<see cref="KafkaLogOnce" />), with no topic, tenant, user or capability in the line; the services' own refusal path then runs, audit included.
/// The listings (<see cref="FilterClustersAsync" />, <see cref="FilterTopicsAsync" />) ask the same question once per entry: a cluster or topic whose
/// question throws is not allowed, like a <see langword="false" />, so it is not listed and 9612 says so once; a principal that cannot be fetched allows nobody.
/// When the caller's own token is cancelled the question is abandoned and the cancellation propagates, whatever was thrown (<see cref="StudioVisitor.IsOwnCancellation" />);
/// when it is not, everything thrown is a refusal, a handler's own cancellation or timeout included. The cluster 9612 names is the entry's own, a cluster the host
/// registered, never a spelling a visitor typed. The name of the visitor for a refusal's entry never throws: <c>(unknown)</c> when the provider cannot say.
/// </para>
/// </remarks>
/// <param name="options">The Kafka module's options.</param>
/// <param name="authorizationService">The application's policy evaluator.</param>
/// <param name="authenticationStateProvider">Who is asking.</param>
/// <param name="logger">Where event 9612 goes.</param>
/// <param name="once">The window that makes event 9612 a Warning once; optional so that a test can build the service by hand (without it every failure is a Warning).</param>
internal sealed class KafkaAuthorization(
    IOptions<KafkaOptions> options,
    IAuthorizationService authorizationService,
    AuthenticationStateProvider authenticationStateProvider,
    ILogger<KafkaAuthorization> logger,
    KafkaLogOnce? once = null)
{
    /// <summary>Whether any Kafka module policy is configured at all.</summary>
    public bool IsEnabled =>
        !string.IsNullOrWhiteSpace(options.Value.ClusterAuthorizationPolicy)
        || !string.IsNullOrWhiteSpace(options.Value.CapabilityAuthorizationPolicy);

    /// <summary>The policy a question about <paramref name="capability" /> goes to, or <see langword="null" /> when nothing is configured for it.</summary>
    /// <param name="capability">The capability, or <see langword="null" /> for a read that needs none.</param>
    public string? PolicyFor(KafkaCapability? capability)
    {
        string? cluster = Normalize(options.Value.ClusterAuthorizationPolicy);

        return capability is null ? cluster : Normalize(options.Value.CapabilityAuthorizationPolicy) ?? cluster;
    }

    /// <summary>Whether the visitor may reach <paramref name="topic" /> of <paramref name="cluster" /> (or the cluster itself, for <see langword="null" />).</summary>
    /// <param name="cluster">The cluster entry.</param>
    /// <param name="topic">The topic, or <see langword="null" /> for a cluster-level question.</param>
    /// <param name="capability">The capability being used, or <see langword="null" /> for a read that needs none.</param>
    /// <param name="cancellationToken">Cancels the evaluation.</param>
    public async ValueTask<bool> IsAuthorizedAsync(
        KafkaClusterEntry cluster,
        string? topic,
        KafkaCapability? capability = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cluster);

        if (!IsEnabled)
        {
            return true;
        }

        AskTrace trace = new();

        try
        {
            ClaimsPrincipal user = await PrincipalAsync().ConfigureAwait(false);
            return await AskOneAsync(user, cluster.Cluster, cluster.TenantId, topic, capability, trace, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!StudioVisitor.IsOwnCancellation(exception, cancellationToken))
        {
            // The caller's token was cancelled and something else was thrown (a handler's scoped service, disposed with the circuit): the question
            // was abandoned, not failed.
            cancellationToken.ThrowIfCancellationRequested();

            Refuse(exception, trace, cluster.Cluster);
            return false;
        }
    }

    /// <summary>The same question for a caller that already holds the principal and names the entry by its parts (the audit gate).</summary>
    /// <param name="user">The visitor.</param>
    /// <param name="cluster">The cluster's own key, never <c>{cluster}/{tenant}</c> (<see cref="KafkaClusterEntry.Cluster" />).</param>
    /// <param name="tenantId">The entry's tenant id, or <see langword="null" />.</param>
    /// <param name="topic">The topic, or <see langword="null" /> for a cluster-level question.</param>
    /// <param name="capability">The capability being used, or <see langword="null" /> for a read that needs none.</param>
    /// <param name="cancellationToken">Cancels the evaluation.</param>
    public async ValueTask<bool> IsAuthorizedAsync(
        ClaimsPrincipal user,
        string cluster,
        string? tenantId,
        string? topic,
        KafkaCapability? capability = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(cluster);

        AskTrace trace = new();

        try
        {
            return await AskOneAsync(user, cluster, tenantId, topic, capability, trace, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!StudioVisitor.IsOwnCancellation(exception, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            Refuse(exception, trace, cluster);
            return false;
        }
    }

    /// <summary>
    /// The raw question: the policies against the resource, throwing whatever the host's service throws. The overloads above convert a throw into a
    /// refusal, and so do the listings, which ask through them.
    /// </summary>
    /// <param name="user">The visitor.</param>
    /// <param name="cluster">The cluster's own key.</param>
    /// <param name="tenantId">The entry's tenant id, or <see langword="null" />.</param>
    /// <param name="topic">The topic, or <see langword="null" /> for a cluster-level question.</param>
    /// <param name="capability">The capability being used, or <see langword="null" /> for a read that needs none.</param>
    /// <param name="trace">Which of the two policies is being asked, for the line that says one failed.</param>
    /// <param name="cancellationToken">Cancels the evaluation.</param>
    private async ValueTask<bool> AskOneAsync(
        ClaimsPrincipal user,
        string cluster,
        string? tenantId,
        string? topic,
        KafkaCapability? capability,
        AskTrace trace,
        CancellationToken cancellationToken)
    {
        string? clusterPolicy = Normalize(options.Value.ClusterAuthorizationPolicy);
        string? capabilityPolicy = Normalize(options.Value.CapabilityAuthorizationPolicy);

        if (capability is null)
        {
            trace.Policy = ClusterPolicy;
            return clusterPolicy is null
                || await AskAsync(user, clusterPolicy, new KafkaTopicResource(cluster, tenantId, topic, null), cancellationToken).ConfigureAwait(false);
        }

        // A capability's use (D-SHELL 5.2). The cluster policy is always asked first, with no capability named: it decides which topics the
        // visitor may reach at all. Then the capability is asked of the capability policy, which falls back to the cluster policy.
        KafkaTopicResource named = new(cluster, tenantId, topic, capability.Value.ToString());

        trace.Policy = ClusterPolicy;
        if (clusterPolicy is not null
            && !await AskAsync(user, clusterPolicy, named with { Capability = null }, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        string? policy = capabilityPolicy ?? clusterPolicy;
        trace.Policy = capabilityPolicy is null ? ClusterPolicy : CapabilityPolicy;
        return policy is null || await AskAsync(user, policy, named, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The entries of <paramref name="clusters" /> the visitor may see, in the order they arrived, at most <paramref name="take" />. The
    /// principal is fetched once.
    /// </summary>
    /// <param name="clusters">The entries.</param>
    /// <param name="take">Stop after this many, or <see langword="null" /> for all of them.</param>
    /// <param name="cancellationToken">Checked between entries.</param>
    public async ValueTask<IReadOnlyList<KafkaClusterEntry>> FilterClustersAsync(
        IEnumerable<KafkaClusterEntry> clusters,
        int? take = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(clusters);

        int limit = take ?? int.MaxValue;

        if (!IsEnabled)
        {
            return [.. clusters.Take(limit)];
        }

        KafkaClusterEntry[] candidates = [.. clusters];

        if (candidates.Length == 0 || await PrincipalOrNullAsync(candidates[0].Cluster, cancellationToken).ConfigureAwait(false) is not { } user)
        {
            return [];
        }

        List<KafkaClusterEntry> allowed = [];

        foreach (KafkaClusterEntry cluster in candidates)
        {
            if (allowed.Count >= limit)
            {
                break;
            }

            cancellationToken.ThrowIfCancellationRequested();

            // A cluster whose question throws is not allowed, like a false: it is not listed and 9612 says so once (the one-question overload).
            if (await IsAuthorizedAsync(user, cluster.Cluster, cluster.TenantId, null, null, cancellationToken).ConfigureAwait(false))
            {
                allowed.Add(cluster);
            }
        }

        return allowed;
    }

    /// <summary>The topics of <paramref name="topics" /> the visitor may reach on <paramref name="cluster" />, one question each.</summary>
    /// <param name="cluster">The cluster entry.</param>
    /// <param name="topics">The topics.</param>
    /// <param name="take">Stop after this many, or <see langword="null" /> for all of them.</param>
    /// <param name="capability">The capability the topics are wanted for, or <see langword="null" /> for a read that needs none: the list a search offers asks the capability policy too.</param>
    /// <param name="cancellationToken">Checked between topics.</param>
    public async ValueTask<IReadOnlyList<string>> FilterTopicsAsync(
        KafkaClusterEntry cluster,
        IEnumerable<string> topics,
        int? take = null,
        KafkaCapability? capability = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cluster);
        ArgumentNullException.ThrowIfNull(topics);

        int limit = take ?? int.MaxValue;

        if (!IsEnabled)
        {
            return [.. topics.Take(limit)];
        }

        if (await PrincipalOrNullAsync(cluster.Cluster, cancellationToken).ConfigureAwait(false) is not { } user)
        {
            return [];
        }

        List<string> allowed = [];

        foreach (string topic in topics)
        {
            if (allowed.Count >= limit)
            {
                break;
            }

            cancellationToken.ThrowIfCancellationRequested();

            // As in FilterClustersAsync: a topic whose question throws is not allowed, not listed, and 9612 says so once.
            if (await IsAuthorizedAsync(user, cluster.Cluster, cluster.TenantId, topic, capability, cancellationToken).ConfigureAwait(false))
            {
                allowed.Add(topic);
            }
        }

        return allowed;
    }

    /// <summary>
    /// Whether the visitor may reach every topic of <paramref name="topics" /> on <paramref name="cluster" /> - and the cluster itself - for
    /// <paramref name="capability" />: a request that names a refused topic is refused as a whole, never narrowed (a search silently narrowed to
    /// the allowed topics would report a false negative).
    /// </summary>
    /// <param name="cluster">The cluster entry.</param>
    /// <param name="topics">The topics the request names.</param>
    /// <param name="capability">The capability being used, or <see langword="null" /> for a read that needs none.</param>
    /// <param name="cancellationToken">Checked between questions.</param>
    public async ValueTask<bool> AreAllAuthorizedAsync(
        KafkaClusterEntry cluster,
        IEnumerable<string> topics,
        KafkaCapability? capability = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cluster);
        ArgumentNullException.ThrowIfNull(topics);

        if (!IsEnabled)
        {
            return true;
        }

        // A provider that cannot say who is asking leaves nobody authorized: not all of them.
        if (await PrincipalOrNullAsync(cluster.Cluster, cancellationToken).ConfigureAwait(false) is not { } user)
        {
            return false;
        }

        if (!await IsAuthorizedAsync(user, cluster.Cluster, cluster.TenantId, null, capability, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        foreach (string topic in topics)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!await IsAuthorizedAsync(user, cluster.Cluster, cluster.TenantId, topic, capability, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Who the circuit belongs to, <c>anonymous</c> when nothing has said, and <c>(unknown)</c> when the authentication state provider could not answer: the
    /// name of a refusal's entry is asked for on the refusal path and never throws.
    /// </summary>
    public ValueTask<string> UserNameAsync() => StudioVisitor.NameOfAsync(authenticationStateProvider);

    private async ValueTask<bool> AskAsync(ClaimsPrincipal user, string policy, KafkaTopicResource resource, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        AuthorizationResult result = await authorizationService.AuthorizeAsync(user, resource, policy).ConfigureAwait(false);
        return result.Succeeded;
    }

    private async ValueTask<ClaimsPrincipal> PrincipalAsync()
    {
        AuthenticationState state = await authenticationStateProvider.GetAuthenticationStateAsync().ConfigureAwait(false);
        return state.User;
    }

    /// <summary>
    /// The principal of a sweep, or <see langword="null" /> when the provider could not say (written as 9612 for <paramref name="cluster" />, which allows
    /// nobody). The caller's cancellation propagates.
    /// </summary>
    private async ValueTask<ClaimsPrincipal?> PrincipalOrNullAsync(string cluster, CancellationToken cancellationToken)
    {
        try
        {
            return await PrincipalAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (!StudioVisitor.IsOwnCancellation(exception, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            Refuse(exception, new AskTrace(), cluster);
            return null;
        }
    }

    private static string? Normalize(string? policy) => string.IsNullOrWhiteSpace(policy) ? null : policy;

    private const string ClusterPolicy = "cluster";
    private const string CapabilityPolicy = "capability";

    /// <summary>Which policy a question was on when it failed.</summary>
    private sealed class AskTrace
    {
        public string Policy { get; set; } = ClusterPolicy;
    }

    /// <summary>
    /// Writes event 9612 for a policy that could not answer: Warning the first time in a window for this cluster and kind of failure, Debug after
    /// (<see cref="KafkaLogOnce.WarningOrDebug" />), with the exception attached.
    /// </summary>
    private void Refuse(Exception exception, AskTrace trace, string cluster)
    {
        string key = "cluster-policy|" + cluster + "|" + (exception.GetType().FullName ?? exception.GetType().Name);
        LogLevel level = once is null ? LogLevel.Warning : KafkaLogOnce.WarningOrDebug(once, key, KafkaLogKeyKind.Bounded);

        logger.ClusterPolicyFailed(level, exception, trace.Policy, cluster);
    }
}
