using System.Reflection;
using System.Reflection.Emit;

using JasperFx.MultiTenancy;

using Wolverine;
using Wolverine.Configuration.Capabilities;
using Wolverine.Persistence;
using Wolverine.Persistence.Durability;
using Wolverine.Runtime;

namespace DataStudio.Wolverine.Tests.Conventions;

/// <summary>
/// Hard rule 18 and D57, "The allow-list": the Wolverine module calls only the members of Wolverine's and JasperFx's store API that <see cref="Allowed" /> names. The compiled module
/// (<c>DataStudio.Wolverine.dll</c>) is read at the IL, so a call in a lambda, a closure or an async state machine is found and a comment that mentions a call is not: every <c>call</c>,
/// <c>callvirt</c>, <c>newobj</c>, <c>ldftn</c> and <c>ldvirtftn</c> whose target is declared in an assembly whose name starts with <c>Wolverine</c> or <c>JasperFx</c>. A token that cannot be
/// resolved is a failure, never a skip. It is checked both ways: a call that is not on the list fails, and an entry that no call uses fails, because a stale entry would let the next call through
/// unseen. An entry names the studio type that makes the call (the outermost, so a closure's call is its owner's), the member, the type that declares it and what gates it: <c>read</c>, or a capability.
/// </summary>
/// <remarks>
/// <para>
/// <b>What is not here, on purpose.</b> The members of <see cref="Banned" />: those that send, run a handler, migrate, claim, refresh a tenancy (which migrates a newly found tenant database), load a
/// whole table with its bodies, deserialize a body or build a message's routing. <c>ReplayMatchingAsync</c> and <c>DiscardMatchingAsync</c> of <c>IDeadLetters</c> join the list when the module's writes
/// do, each gated by its capability. Not proven complete: <c>WolverineReadsWriteNothingLiveTests</c> of the live suite is what sees a read this list misses.
/// </para>
/// </remarks>
public class WolverineCallAllowListTests
{
    private static readonly Assembly Module = typeof(WolverineModuleOptions).Assembly;

    /// <summary>
    /// The calls the module makes today: the outermost studio type that makes it (full name), the member it calls, the simple name of the type that declares that member and what gates it.
    /// </summary>
    private static readonly (string Type, string Member, string Target, string Needs)[] Allowed =
    [
        ("DataStudio.Wolverine.Services.WolverineRuntimeStoreParts", "get_Stores", "IWolverineRuntime", "read: the stores the runtime already holds"),
        ("DataStudio.Wolverine.Services.WolverineRuntimeStoreParts", "get_Main", "MessageStoreCollection", "read: the main store, which is a composite when the application's main store is multi-tenanted"),
        ("DataStudio.Wolverine.Services.WolverineRuntimeStoreParts", "get_MultiTenanted", "MessageStoreCollection", "read: the multi-tenanted stores Wolverine already holds; never FindAllAsync or a refresh"),
        ("DataStudio.Wolverine.Services.WolverineRuntimeStoreParts", "get_Main", "MultiTenantedMessageStore", "read: a multi-tenanted store's main database"),
        ("DataStudio.Wolverine.Services.WolverineRuntimeStoreParts", "get_Source", "MultiTenantedMessageStore", "read: its tenancy, asked for its active databases only"),
        ("DataStudio.Wolverine.Services.WolverineRuntimeStoreParts", "AllActive", "ITenantedSource", "read: the tenant databases Wolverine has already found, from memory; RefreshAsync is banned"),
        ("DataStudio.Wolverine.Services.WolverineRuntimeStoreParts", "get_Inner", "AncillaryMessageStore", "read: the store inside an ancillary store of the container"),
        ("DataStudio.Wolverine.Services.WolverineStoreCatalog", "get_Role", "IMessageStore", "read: whether a store is a composite, whose parts are listed instead"),
        ("DataStudio.Wolverine.Services.WolverineStoreCatalog", "get_Uri", "IMessageStore", "read: the store's key, as Wolverine writes it"),
        ("DataStudio.Wolverine.Services.WolverineStoreCatalog", "get_TenantIds", "IMessageStore", "read: the tenant ids a store holds, copied"),
    ];

    /// <summary>
    /// The members that may never be on the list: (declaring type, member), where the member <c>*</c> is every member of the type and <see cref="BannedExceptions" /> are the ones of those allowed.
    /// </summary>
    private static readonly (Type Type, string Member)[] Banned =
    [
        (typeof(IMessageBus), "*"),
        (typeof(IMessageContext), "*"),
        (typeof(IMessageInbox), "*"),
        (typeof(IMessageOutbox), "*"),
        (typeof(ITenantedSource<>), "RefreshAsync"),
        (typeof(ITenantedMessageSource), "RefreshAsync"),
        (typeof(ITenantedMessageSource), "RefreshLiteAsync"),
        (typeof(MessageStoreCollection), "FindAllAsync"),
        (typeof(MessageStoreCollection), "FindDatabaseAsync"),
        (typeof(MessageStoreCollection), "FindDatabasesAsync"),
        (typeof(MessageStoreCollection), "FindForTenantAsync"),
        (typeof(MessageStoreCollection), "FetchDeadLetterEnvelopesAsync"),
        (typeof(MessageStoreCollection), "ReplayDeadLettersAsync"),
        (typeof(MessageStoreCollection), "DiscardDeadLettersAsync"),
        (typeof(MessageStoreCollection), "MigrateAsync"),
        (typeof(MessageStoreCollection), "DrainAsync"),
        (typeof(MessageStoreCollection), "ReleaseAllOwnershipAsync"),
        (typeof(IMessageStoreAdmin), "*"),
        (typeof(ServiceCapabilities), "ReadFrom"),
        (typeof(MessageDescriptor), ".ctor"),
        (typeof(IMessageStore), "Initialize"),
        (typeof(IMessageStore), "DrainAsync"),
        (typeof(IMessageStore), "StartScheduledJobs"),
        (typeof(IMessageStore), "TryClaimIncomingAsync"),
        (typeof(IMessageStore), "ReassignIncomingAsync"),
        (typeof(IMessageStore), "LoadPageOfGloballyOwnedIncomingAsync"),
        (typeof(IDeadLetters), "ReplayAsync"),
        (typeof(IDeadLetters), "DiscardAsync"),
        (typeof(IDeadLetters), "EditAndReplayAsync"),
        (typeof(IDeadLetters), "ArchiveMatchingAsync"),
        (typeof(IDeadLetters), "RestoreMatchingAsync"),
    ];

    /// <summary>Of an entry whose member is <c>*</c>, the members that are allowed: the one count read of a store, which loads no row and no body.</summary>
    private static readonly (Type Type, string Member)[] BannedExceptions = [(typeof(IMessageStoreAdmin), "FetchCountsAsync")];

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(static field => (OpCode) field.GetValue(null)!)
        .GroupBy(static code => code.Value)
        .ToDictionary(static group => group.Key, static group => group.First());

    private const BindingFlags AllDeclared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    [Fact]
    public void Every_call_of_wolverine_or_jasperfx_the_module_makes_is_on_the_list_and_every_entry_of_the_list_is_called()
    {
        List<string> unresolved = [];
        (string Type, string Member, string Target)[] calls = [.. Calls(Module.GetTypes(), unresolved).Select(static x => (x.Caller, x.Member, x.Target)).Distinct()];

        unresolved.Should().BeEmpty("a token the scan could not resolve is a call it did not see");

        (string[] unlisted, string[] stale) = Compare(calls, [.. Allowed.Select(static x => (x.Type, x.Member, x.Target))]);

        unlisted.Should().BeEmpty("a call of Wolverine's or JasperFx's that is not on the allow-list could send, run, migrate or claim: add it to Allowed only after reading what it does, with what gates it");
        stale.Should().BeEmpty("an entry no call uses would let the next call through unseen: remove it");
    }

    [Fact]
    public void The_scan_reads_the_methods_it_is_meant_to_read()
    {
        // Anti-vacuity: it sees the reads the module really makes, in a property getter, in a lambda's closure and through an interface.
        (string Caller, string Member, string Target)[] calls = [.. Calls(Module.GetTypes(), []).Select(static x => (x.Caller, x.Member, x.Target)).Distinct()];

        calls.Should().Contain(("DataStudio.Wolverine.Services.WolverineRuntimeStoreParts", "get_Inner", "AncillaryMessageStore"), "the lambda of the Ancillary property is its owner's call");
        calls.Should().Contain(("DataStudio.Wolverine.Services.WolverineRuntimeStoreParts", "AllActive", "ITenantedSource"));
        calls.Should().HaveCountGreaterThanOrEqualTo(Allowed.Length);
    }

    [Fact]
    public void The_allow_list_holds_nothing_of_the_ban_list()
    {
        List<string> found = [];

        foreach ((string type, string member, string target, string needs) in Allowed)
        {
            foreach ((Type bannedType, string bannedMember) in Banned)
            {
                string bannedName = NameOf(bannedType);

                if (target != bannedName)
                {
                    continue;
                }

                bool banned = bannedMember == "*"
                    ? !BannedExceptions.Any(x => NameOf(x.Type) == target && x.Member == member)
                    : bannedMember == member;

                if (banned)
                {
                    found.Add($"{type} calls {target}::{member} ({needs})");
                }
            }
        }

        found.Should().BeEmpty("hard rule 18: these members send, run, migrate, claim, refresh a tenancy or read a body, and no read of the module may call one");
    }

    [Fact]
    public void Every_member_of_the_ban_list_exists_in_the_wolverine_the_module_is_built_on()
    {
        // A renamed member would silently ban nothing: each named member (but the all-members entry) must exist on its type, and each exception on the type it excepts.
        foreach ((Type type, string member) in Banned.Where(static x => x.Member != "*"))
        {
            bool exists = member == ".ctor"
                ? type.GetConstructors(AllDeclared).Length > 0
                : type.GetMethods(AllDeclared | BindingFlags.FlattenHierarchy).Any(x => x.Name == member) || type.GetInterfaces().SelectMany(static x => x.GetMethods()).Any(x => x.Name == member);

            exists.Should().BeTrue($"{type.Name}.{member} is on the ban list, so it must exist: a renamed member would ban nothing");
        }

        foreach ((Type type, string member) in BannedExceptions)
        {
            type.GetMethods().Any(x => x.Name == member).Should().BeTrue($"{type.Name}.{member} is the exception to the all-members entry and must exist");
        }

        foreach ((Type type, string member) in Banned.Where(static x => x.Member == "*"))
        {
            type.GetMethods().Should().NotBeEmpty($"{type.Name} is banned whole, so it must have members");
        }
    }

    [Fact]
    public void An_allowed_entry_names_a_target_that_exists_and_a_gate()
    {
        foreach ((string type, string member, string target, string needs) in Allowed)
        {
            Module.GetType(type).Should().NotBeNull($"{type} is a type of the module");
            needs.Should().MatchRegex("^(read|[A-Z][A-Za-z]+)(:|$)", $"the gate of {target}::{member} is `read` or a capability");
            Module.GetReferencedAssemblies().Should().Contain(static x => x.Name!.StartsWith("Wolverine", StringComparison.Ordinal) || x.Name.StartsWith("JasperFx", StringComparison.Ordinal));
        }
    }

    /// <summary>The comparison, over a call set and an allow-list given to it, so that a test can show that it fails both ways.</summary>
    [Fact]
    public void The_comparison_fails_on_an_unlisted_call_and_on_a_stale_entry_and_on_neither_when_they_agree()
    {
        (string, string, string)[] list = [("A", "get_X", "IMessageStore"), ("A", "get_Y", "IMessageStore")];

        Compare([("A", "get_X", "IMessageStore"), ("A", "get_Y", "IMessageStore")], list).Should().Be((Array.Empty<string>(), Array.Empty<string>()));

        (string[] unlisted, string[] stale) = Compare([("A", "get_X", "IMessageStore"), ("A", "get_Y", "IMessageStore"), ("B", "FindAllAsync", "MessageStoreCollection")], list);

        unlisted.Should().Equal("B calls MessageStoreCollection::FindAllAsync");
        stale.Should().BeEmpty();

        (unlisted, stale) = Compare([("A", "get_X", "IMessageStore")], list);

        unlisted.Should().BeEmpty();
        stale.Should().Equal("A is allowed IMessageStore::get_Y and no call uses it");
    }

    [Fact]
    public void The_scan_finds_a_call_a_lambda_a_closure_and_a_method_group_that_reach_wolverine()
    {
        (string Caller, string Member, string Target)[] found = [.. Calls([typeof(Fixture), .. typeof(Fixture).GetNestedTypes(AllDeclared)], []).Select(static x => (x.Caller, x.Member, x.Target)).Distinct()];

        string[] members = [.. found.Select(static x => x.Target + "::" + x.Member)];

        members.Should().Contain("MessageStoreCollection::FindAllAsync", "a plain call");
        members.Should().Contain("ITenantedSource::RefreshAsync", "a call through the generic interface of JasperFx");
        members.Should().Contain("IMessageStoreAdmin::AllIncomingAsync", "a call inside a lambda");
        members.Should().Contain("IMessageStore::get_Role", "a call inside a closure over a local");
        members.Should().Contain("MessageStoreCollection::DrainAsync", "a method group is an ldftn");
        members.Should().Contain("MessageDescriptor::.ctor", "a constructor call");
        found.Should().OnlyContain(static x => x.Caller == typeof(WolverineCallAllowListTests).FullName, "a nested closure's call is its outermost type's: the fixture is nested in this class, so that is the outermost");
    }

    [Fact]
    public void The_fixtures_calls_are_each_on_the_ban_list_or_not_allowed()
    {
        (string Type, string Member, string Target)[] calls = [.. Calls([typeof(Fixture), .. typeof(Fixture).GetNestedTypes(AllDeclared)], []).Select(static x => (x.Caller, x.Member, x.Target)).Distinct()];

        (string[] unlisted, _) = Compare(calls, [.. Allowed.Select(static x => (x.Type, x.Member, x.Target))]);

        unlisted.Should().NotBeEmpty("a scan of calls the module does not make finds them unlisted, which is what fails the build");
    }

    /// <summary>Which calls are not allowed, and which allowed entries no call uses.</summary>
    private static (string[] Unlisted, string[] Stale) Compare((string Type, string Member, string Target)[] calls, (string Type, string Member, string Target)[] allowed) =>
        (
            [.. calls.Where(call => !allowed.Contains(call)).Select(static x => $"{x.Type} calls {x.Target}::{x.Member}").Order(StringComparer.Ordinal)],
            [.. allowed.Where(entry => !calls.Contains(entry)).Select(static x => $"{x.Type} is allowed {x.Target}::{x.Member} and no call uses it").Order(StringComparer.Ordinal)]
        );

    private static string NameOf(Type type) => type.Name.Split('`')[0];

    /// <summary>Every call, virtual call, constructor call and method group of the types whose target is declared in Wolverine or JasperFx; a token that cannot be resolved is added to <paramref name="unresolved" />.</summary>
    private static IEnumerable<(string Caller, string Member, string Target)> Calls(IEnumerable<Type> types, List<string> unresolved)
    {
        foreach (Type type in types)
        {
            foreach (MethodBase method in type.GetMethods(AllDeclared).Cast<MethodBase>().Concat(type.GetConstructors(AllDeclared)))
            {
                MethodBody? body = method.GetMethodBody();

                if (body is null)
                {
                    continue;
                }

                byte[] il = body.GetILAsByteArray()!;
                Type[]? typeArguments = method.DeclaringType is { IsGenericType: true } owner ? owner.GetGenericArguments() : null;
                Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
                int position = 0;

                while (position < il.Length)
                {
                    short value = il[position] == 0xFE && position + 1 < il.Length ? unchecked((short) (0xFE00 | il[++position])) : il[position];
                    position++;

                    OpCode code = OpCodesByValue[value];

                    if (code == OpCodes.Call || code == OpCodes.Callvirt || code == OpCodes.Newobj || code == OpCodes.Ldftn || code == OpCodes.Ldvirtftn)
                    {
                        MemberInfo? member = null;
                        int token = BitConverter.ToInt32(il, position);

                        try
                        {
                            member = method.Module.ResolveMember(token, typeArguments, methodArguments);
                        }
                        catch (Exception e) when (e is ArgumentException or NotSupportedException or BadImageFormatException or MissingMemberException)
                        {
                            unresolved.Add($"{method.DeclaringType?.FullName}::{method.Name}: {code.Name} {token:X8} ({e.GetType().Name})");
                        }

                        if (member?.DeclaringType is { } declaring && IsWolverineOrJasperFx(declaring))
                        {
                            yield return (Outermost(method.DeclaringType!).FullName!, member.Name, NameOf(declaring));
                        }
                    }

                    position += code.OperandType switch
                    {
                        OperandType.InlineNone => 0,
                        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                        OperandType.InlineVar => 2,
                        OperandType.InlineI8 or OperandType.InlineR => 8,
                        OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
                        _ => 4,
                    };
                }
            }
        }
    }

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } outer)
        {
            type = outer;
        }

        return type;
    }

    private static bool IsWolverineOrJasperFx(Type type) =>
        type.Assembly.GetName().Name is { } name && (name.StartsWith("Wolverine", StringComparison.Ordinal) || name.StartsWith("JasperFx", StringComparison.Ordinal));

    /// <summary>Every kind of call the scan must find, never run.</summary>
    private static class Fixture
    {
        public static void Run(MessageStoreCollection stores, ITenantedMessageSource source, IMessageStore store, IWolverineRuntime runtime)
        {
            _ = stores.FindAllAsync().AsTask();
            _ = source.RefreshAsync();
            _ = new MessageDescriptor(typeof(string), runtime);

            Func<Task<IReadOnlyList<Envelope>>> viaLambda = () => store.Admin.AllIncomingAsync();
            _ = viaLambda;

            IMessageStore captured = store;
            Func<MessageStoreRole> viaClosure = () => captured.Role;
            _ = viaClosure;

            Func<Task> group = stores.DrainAsync;
            _ = group;
        }
    }
}
