using System.Reflection;

using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>
/// A <c>Wolverine.Persistence.Durability.IMessageStore</c> that answers the three members the store catalog reads (<c>Uri</c>, <c>Role</c>, <c>TenantIds</c>) and <c>HasDisposed</c>, and throws on any other:
/// the interface has some thirty members and a test of the catalog needs none of them. A <see cref="DispatchProxy" />, which is the BCL's, so no mocking package is needed.
/// </summary>
public class FakeMessageStore : DispatchProxy
{
    private Uri uri = new("wolverinedb://unset");
    private MessageStoreRole role = MessageStoreRole.Main;
    private List<string> tenantIds = [];

    /// <summary>Makes a store.</summary>
    /// <param name="uri">The store's <c>Uri</c>, as Wolverine writes it.</param>
    /// <param name="role">The store's role.</param>
    /// <param name="tenantIds">The tenant ids it holds.</param>
    public static IMessageStore Make(string uri, MessageStoreRole role = MessageStoreRole.Main, params string[] tenantIds)
    {
        IMessageStore store = Create<IMessageStore, FakeMessageStore>();
        FakeMessageStore fake = (FakeMessageStore) (object) store;
        fake.uri = new Uri(uri);
        fake.role = role;
        fake.tenantIds = [.. tenantIds];

        return store;
    }

    /// <summary>The list the store hands out as its <c>TenantIds</c>, which a test changes to prove the catalog copied it.</summary>
    /// <param name="store">A store made by <see cref="Make" />.</param>
    public static List<string> TenantIdsOf(IMessageStore store) => ((FakeMessageStore) (object) store).tenantIds;

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
    {
        "get_Uri" => uri,
        "get_Role" => role,
        "get_TenantIds" => tenantIds,
        "get_HasDisposed" => false,
        _ => throw new NotSupportedException("The fake message store answers Uri, Role, TenantIds and HasDisposed only; the catalog asked for " + targetMethod?.Name),
    };
}
