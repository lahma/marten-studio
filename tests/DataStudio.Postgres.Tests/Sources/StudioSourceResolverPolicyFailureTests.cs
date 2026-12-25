using System.Diagnostics.CodeAnalysis;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Marten.Tests.Support;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Tests.Support;

using Microsoft.Extensions.Logging.Abstractions;

namespace DataStudio.Postgres.Tests.Sources;

/// <summary>
/// Packet 960-H, decision 1, at the resolver every data call goes through: a source or write policy whose handler throws is a refusal, the
/// <see cref="StudioNotAuthorizedException" /> every refusal is - carrying the scope and which policy it was, and none of the handler's words - and nothing of the source is
/// asked after it: no database listing, no completion of the scope.
/// </summary>
public class StudioSourceResolverPolicyFailureTests
{
    private const string Secret = "SENTINEL-resolver-handler-secret-2e8c";

    private static readonly StudioScope Scope = new("tenants", "acme", null);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_source_policy_that_throws_refuses_the_read_before_the_source_is_asked_anything()
    {
        (StudioSourceResolver resolver, CountingSource source, CountingProvider provider) = Build(writePolicy: null);

        Func<Task> resolve = async () => await resolver.ResolveAsync(Scope, cancellationToken: Token);

        StudioNotAuthorizedException refusal = (await resolve.Should().ThrowAsync<StudioNotAuthorizedException>()).Which;
        refusal.Scope.Should().Be(Scope);
        refusal.RefusedBy.Should().Be(StudioPolicyKind.Scope);
        refusal.Message.Should().NotContain(Secret);
        source.Calls.Should().Be(0, "no DatabasesAsync and no CompleteAsync after a refusal");
        provider.Calls.Should().Be(0, "the registration is not even looked up");
    }

    [Fact]
    public async Task A_write_policy_that_throws_refuses_the_capability_before_the_source_is_asked_anything()
    {
        (StudioSourceResolver resolver, CountingSource source, CountingProvider provider) = Build(writePolicy: "write", throwFor: "write");

        Func<Task> resolve = async () => await resolver.ResolveAsync(Scope, StudioCapability.RunSql.ToString(), Token);

        StudioNotAuthorizedException refusal = (await resolve.Should().ThrowAsync<StudioNotAuthorizedException>()).Which;
        refusal.Scope.Should().Be(Scope);
        refusal.RefusedBy.Should().Be(StudioPolicyKind.Write);
        refusal.Message.Should().NotContain(Secret);
        source.Calls.Should().Be(0);
        provider.Calls.Should().Be(0);
    }

    [Fact]
    public async Task A_policy_that_answers_still_opens_the_source()
    {
        (StudioSourceResolver resolver, CountingSource source, _) = Build(writePolicy: null, throwFor: "none");

        ResolvedSource resolved = await resolver.ResolveAsync(Scope, cancellationToken: Token);

        resolved.Target.Identity.Should().Be("acme");
        source.Calls.Should().BeGreaterThan(0, "the anti-vacuity half: the same harness reaches the source when nothing throws");
    }

    /// <summary>The refusal a page receives when a host's handler throws, produced by the real authorization and resolver.</summary>
    internal static async Task<(StudioNotAuthorizedException Refusal, string Secret)> RefusalAsync()
    {
        (StudioSourceResolver resolver, _, _) = Build(writePolicy: null);

        Func<Task> resolve = async () => await resolver.ResolveAsync(Scope, cancellationToken: TestContext.Current.CancellationToken);

        return ((await resolve.Should().ThrowAsync<StudioNotAuthorizedException>()).Which, HandlerSecret);
    }

    internal const string HandlerSecret = Secret;

    private static (StudioSourceResolver Resolver, CountingSource Source, CountingProvider Provider) Build(string? writePolicy, string throwFor = "source")
    {
        IStudioSettings settings = PostgresSettings.Of(new PostgresOptions { SourceAuthorizationPolicy = "source", WriteAuthorizationPolicy = writePolicy });
        TestSourceAuthorizationService policies = new();
        policies.Allow(_ => throwFor == "none" ? true : throw new InvalidOperationException(Secret));

        // The write policy's handler is the one that throws; the source policy answers yes for the capability's first question.
        if (throwFor == "write")
        {
            policies = new TestSourceAuthorizationService();
            int asked = 0;
            policies.Allow(_ => ++asked == 1 ? true : throw new InvalidOperationException(Secret));
        }

        StudioAuthorization authorization = new(
            settings,
            PostgresDescriptor.Instance,
            policies,
            new TestAuthenticationStateProvider(),
            NullLogger<StudioAuthorization>.Instance);

        CountingSource source = new();
        CountingProvider provider = new(source);
        StudioSourceResolver resolver = new(provider, authorization, PostgresDescriptor.Instance, settings);

        return (resolver, source, provider);
    }

    private sealed class CountingProvider(CountingSource source) : IStudioSourceProvider
    {
        private readonly StudioSourceRegistration registration = new("tenants", "Tenants", StudioSourceKind.HostProvider);

        public int Calls { get; private set; }

        public long Generation => 0;

        public IReadOnlyList<StudioSourceRegistration> Registrations() => [registration];

        public StudioSourceRegistration? Find(string? key)
        {
            Calls++;
            return string.Equals(key, registration.Key, StringComparison.OrdinalIgnoreCase) ? registration : null;
        }

        public StoreAvailability TryResolve(StudioSourceRegistration requested, [NotNullWhen(true)] out IStudioSource? resolved)
        {
            Calls++;
            source.Registration = requested;
            resolved = source;
            return StoreAvailability.Available;
        }

        public void Invalidate()
        {
        }

        public IAsyncEnumerable<StudioListedDatabase> ListUnattendedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<StudioUnattendedResolution> ResolveUnattendedAsync(string sourceKey, string databaseId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class CountingSource : IStudioSource
    {
        public StudioSourceRegistration Registration { get; set; } = new("tenants", "Tenants", StudioSourceKind.HostProvider);

        /// <summary>How many times the studio asked this source anything.</summary>
        public int Calls { get; private set; }

        public StudioDatabaseCardinality Cardinality => StudioDatabaseCardinality.StaticMultiple;

        public bool ShowsTenantSelector => true;

        public ValueTask<IReadOnlyList<IStudioDatabase>> DatabasesAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.FromResult<IReadOnlyList<IStudioDatabase>>([new Database()]);
        }

        public ValueTask<TenantList> DiscoverTenantsAsync(IStudioDatabase database, IReadOnlyList<IStudioDatabase> all, CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.FromResult(TenantList.Unavailable);
        }

        public ValueTask<ResolvedSource> CompleteAsync(
            StudioScope scope,
            IStudioDatabase database,
            IReadOnlyList<IStudioDatabase> all,
            CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.FromResult(new ResolvedSource(scope, Registration, database));
        }
    }

    private sealed class Database : IStudioDatabase
    {
        public string Identity => "acme";

        public string Name => "acme";

        public string Server => "localhost";

        public System.Data.Common.DbDataSource? DataSource => null;

        public System.Data.Common.DbConnection CreateConnection(StudioConnectionUsage usage) => throw new NotSupportedException();
    }
}
