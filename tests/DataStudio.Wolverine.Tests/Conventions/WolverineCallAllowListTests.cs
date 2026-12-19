using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;

using JasperFx.MultiTenancy;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Wolverine;
using Wolverine.Configuration.Capabilities;
using Wolverine.Persistence;
using Wolverine.Persistence.Durability;
using Wolverine.Runtime;

namespace DataStudio.Wolverine.Tests.Conventions;

/// <summary>
/// Hard rule 18 and D57, "The allow-list": the Wolverine module calls only the members of Wolverine's and JasperFx's store API that <see cref="Allowed" /> names. The compiled module
/// (<c>DataStudio.Wolverine.dll</c>) is read at the IL, so a call in a lambda, a closure or an async state machine is found and a comment that mentions a call is not. Four things are reported, each by a
/// detection of its own that a fixture case proves (<see cref="Detections" />): <b>a call</b> (<c>call</c>, <c>callvirt</c>, <c>newobj</c>, <c>ldftn</c>, <c>ldvirtftn</c>) whose target is declared in an assembly whose name starts
/// with <c>Wolverine</c> or <c>JasperFx</c>; <b>a call of a generic method</b> declared elsewhere whose type arguments include such a type (<c>GetService&lt;IWolverineRuntime&gt;()</c> resolves Wolverine's runtime);
/// <b>a call of a member of <c>IDisposable</c>, <c>IAsyncDisposable</c>, <c>IHostedService</c> or <c>IHostedLifecycleService</c></b>, whatever the receiver (the IL does not say its type cheaply), because disposing or stopping a Wolverine
/// object would close the host's store or stop its runtime; and <b>a load or store of a field</b> declared on such a type. A token that cannot be resolved is a failure, never a skip.
/// </summary>
/// <remarks>
/// <para>
/// An entry is keyed by the caller (the outermost studio type, so a closure's call is its owner's), the type that declares the member and the member's full signature (<c>MethodBase.ToString()</c>), so that one
/// overload's entry never allows another (<c>IDeadLetters.SummarizeAllAsync</c> has two). It is checked both ways: a call that is not on the list fails, and an entry that no call uses fails, because a stale entry would
/// let the next call through unseen. An entry that cannot be resolved on its target fails. A gate is <c>read</c>, a capability, or <c>own resource</c> (a call on an object the module made itself, such as the
/// <c>CancellationTokenSource</c> of its read runner); there is none of the last yet.
/// </para>
/// <para>
/// <b>What is not here, on purpose.</b> The members of <see cref="Banned" />: those that send, run a handler, migrate, claim, refresh a tenancy (which migrates a newly found tenant database), load a whole table with its
/// bodies, deserialize a body or build a message's routing, and the disposal and hosted-service members of any Wolverine or JasperFx type. A banned member is banned on every type that implements the banned interface:
/// <c>MultiTenantedMessageStore</c> is public and implements <c>IMessageInbox</c>, <c>IMessageOutbox</c>, <c>IMessageStoreAdmin</c> and <c>IDeadLetters</c>. <c>ReplayMatchingAsync</c> and <c>DiscardMatchingAsync</c> of
/// <c>IDeadLetters</c> join the list when the module's writes do, each gated by its capability. Not proven complete: <c>WolverineReadsWriteNothingLiveTests</c> of the live suite is what sees a read this list misses.
/// </para>
/// </remarks>
public partial class WolverineCallAllowListTests
{
    private static readonly Assembly Module = typeof(WolverineModuleOptions).Assembly;

    private const BindingFlags AllDeclared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private const BindingFlags AllMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private const string Parts = "DataStudio.Wolverine.Services.WolverineRuntimeStoreParts";

    private const string Catalog = "DataStudio.Wolverine.Services.WolverineStoreCatalog";

    /// <summary>
    /// The calls the module makes today: the outermost studio type that makes it (full name), the type that declares the member, the member's full signature and what gates it.
    /// </summary>
    private static readonly (string Type, Type Target, string Signature, string Needs)[] Allowed =
    [
        (Parts, typeof(IWolverineRuntime), "Wolverine.Persistence.MessageStoreCollection get_Stores()", "read: the stores the runtime already holds"),
        (Parts, typeof(MessageStoreCollection), "Wolverine.Persistence.Durability.IMessageStore get_Main()", "read: the main store, which is a composite when the application's main store is multi-tenanted"),
        (Parts, typeof(MessageStoreCollection), "System.Collections.Generic.IReadOnlyList`1[Wolverine.Persistence.Durability.MultiTenantedMessageStore] get_MultiTenanted()", "read: the multi-tenanted stores Wolverine already holds; never FindAllAsync or a refresh"),
        (Parts, typeof(MultiTenantedMessageStore), "Wolverine.Persistence.Durability.IMessageStore get_Main()", "read: a multi-tenanted store's main database"),
        (Parts, typeof(MultiTenantedMessageStore), "Wolverine.Persistence.Durability.ITenantedMessageSource get_Source()", "read: its tenancy, asked for its active databases only"),
        (Parts, typeof(ITenantedSource<IMessageStore>), "System.Collections.Generic.IReadOnlyList`1[Wolverine.Persistence.Durability.IMessageStore] AllActive()", "read: the tenant databases Wolverine has already found, from memory; RefreshAsync is banned"),
        (Parts, typeof(AncillaryMessageStore), "Wolverine.Persistence.Durability.IMessageStore get_Inner()", "read: the store inside an ancillary store of the container"),
        (Parts, typeof(ServiceProviderServiceExtensions), "Wolverine.Runtime.IWolverineRuntime GetService[IWolverineRuntime](System.IServiceProvider)", "read: the runtime, resolved only once the host has started"),
        (Parts, typeof(ServiceProviderServiceExtensions), "System.Collections.Generic.IEnumerable`1[Wolverine.Persistence.Durability.AncillaryMessageStore] GetServices[AncillaryMessageStore](System.IServiceProvider)", "read: the ancillary stores of the container, built by the time the host has started"),
        (Parts, typeof(ServiceProviderServiceExtensions), "System.Collections.Generic.IEnumerable`1[Wolverine.Persistence.Durability.IMessageStore] GetServices[IMessageStore](System.IServiceProvider)", "read: the stores registered directly, which Wolverine demotes to ancillary when two claim to be the main one"),
        (Parts, typeof(Enumerable), "Wolverine.Persistence.Durability.AncillaryMessageStore[] ToArray[AncillaryMessageStore](System.Collections.Generic.IEnumerable`1[Wolverine.Persistence.Durability.AncillaryMessageStore])", "read: copies the ancillary stores the container returned into an array, so that they are indexed and not enumerated (an enumerator is disposed)"),
        (Parts, typeof(Enumerable), "Wolverine.Persistence.Durability.IMessageStore[] ToArray[IMessageStore](System.Collections.Generic.IEnumerable`1[Wolverine.Persistence.Durability.IMessageStore])", "read: copies the directly registered stores the container returned into an array, for the same reason"),
        (Catalog, typeof(IMessageStore), "Wolverine.Persistence.Durability.MessageStoreRole get_Role()", "read: whether a store is a composite, whose parts are listed instead"),
        (Catalog, typeof(IMessageStore), "System.Uri get_Uri()", "read: the store's key, as Wolverine writes it"),
        (Catalog, typeof(IMessageStore), "System.Collections.Generic.List`1[System.String] get_TenantIds()", "read: the tenant ids a store holds, copied"),
    ];

    /// <summary>
    /// The members that may never be on the list: a type and the names of its members that are banned, or <see langword="null" /> for every member of the type but those of <see cref="BannedExceptions" />. A member is
    /// banned on every type that is assignable to the banned one: the banned interfaces' members are banned on a class that implements them.
    /// </summary>
    private static readonly (Type Type, string[]? Members)[] Banned =
    [
        (typeof(IMessageBus), null),
        (typeof(IMessageContext), null),
        (typeof(IMessageInbox), null),
        (typeof(IMessageOutbox), null),
        (typeof(IMessageStoreAdmin), null),
        (typeof(ITenantedSource<>), ["RefreshAsync"]),
        (typeof(ITenantedMessageSource), ["RefreshAsync", "RefreshLiteAsync"]),
        (typeof(MessageStoreCollection), ["FindAllAsync", "FindDatabaseAsync", "FindDatabasesAsync", "FindForTenantAsync", "FetchDeadLetterEnvelopesAsync", "ReplayDeadLettersAsync", "DiscardDeadLettersAsync", "MigrateAsync", "DrainAsync", "ReleaseAllOwnershipAsync"]),
        (typeof(ServiceCapabilities), ["ReadFrom"]),
        (typeof(MessageDescriptor), [".ctor"]),
        (typeof(IMessageStore), ["Initialize", "DrainAsync", "StartScheduledJobs", "TryClaimIncomingAsync", "ReassignIncomingAsync", "LoadPageOfGloballyOwnedIncomingAsync"]),
        (typeof(IDeadLetters), ["ReplayAsync", "DiscardAsync", "EditAndReplayAsync", "ArchiveMatchingAsync", "RestoreMatchingAsync"]),
    ];

    /// <summary>Of an entry banned whole, the members that are allowed: the one count read of a store, which loads no row and no body.</summary>
    private static readonly (Type Type, string Member)[] BannedExceptions = [(typeof(IMessageStoreAdmin), "FetchCountsAsync")];

    private static readonly Type[] DisposalAndHostedTypes = [typeof(IDisposable), typeof(IAsyncDisposable), typeof(IHostedService), typeof(IHostedLifecycleService)];

    /// <summary>The members of <c>IDisposable</c>, <c>IAsyncDisposable</c>, <c>IHostedService</c> and <c>IHostedLifecycleService</c>: banned on any receiver of a Wolverine or JasperFx type, and reported wherever they are called.</summary>
    private static readonly string[] DisposalAndHostedMembers =
        [.. DisposalAndHostedTypes.SelectMany(static x => x.GetMethods()).Select(static x => x.Name).Distinct(StringComparer.Ordinal)];

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(static field => (OpCode) field.GetValue(null)!)
        .GroupBy(static code => code.Value)
        .ToDictionary(static group => group.Key, static group => group.First());

    /// <summary>The kinds of thing the scan reports; the fixture proves each is needed by scanning with it turned off.</summary>
    [Flags]
    public enum Detections
    {
        None = 0,
        CallsOfWolverine = 1,
        GenericArguments = 2,
        Disposal = 4,
        Fields = 8,
        All = CallsOfWolverine | GenericArguments | Disposal | Fields,
    }

    /// <summary>One thing the scan found: the outermost type, the type declaring the member, the member's full signature and its name.</summary>
    private sealed record Found(string Caller, Type Target, string Signature, string Name, Detections Kind);

    [Fact]
    public void Every_call_of_wolverine_the_module_makes_is_on_the_list_and_every_entry_of_the_list_is_called()
    {
        List<string> unresolved = [];
        Found[] found = [.. Scan(Module.GetTypes(), unresolved, Detections.All)];

        unresolved.Should().BeEmpty("a token the scan could not resolve is a call it did not see");

        (string[] unlisted, string[] stale) = Compare(found, Allowed);

        unlisted.Should().BeEmpty("a call of Wolverine's or JasperFx's that is not on the allow-list could send, run, migrate or claim, and a disposal or a stop could close the host's store or stop its runtime: add it to Allowed only after reading what it does, with what gates it");
        stale.Should().BeEmpty("an entry no call uses would let the next call through unseen: remove it");
    }

    [Fact]
    public void The_scan_reads_the_methods_it_is_meant_to_read()
    {
        // Anti-vacuity: it sees the reads the module really makes, in a property getter, through an interface and through the generic extensions that resolve Wolverine's own types.
        Found[] found = [.. Scan(Module.GetTypes(), [], Detections.All)];

        found.Should().Contain(static x => x.Caller == Parts && x.Name == "get_Inner");
        found.Should().Contain(static x => x.Caller == Parts && x.Name == "AllActive");
        found.Should().Contain(static x => x.Name == "GetService" && x.Kind == Detections.GenericArguments, "a generic call that resolves a Wolverine type is found even though the method is declared by the container");
        found.Should().NotContain(static x => x.Kind == Detections.Disposal, "the module disposes and stops nothing of its own yet: its loops are indexed, never a foreach over an interface");
    }

    [Fact]
    public void The_allow_list_holds_nothing_of_the_ban_list()
    {
        string[] found = [.. Allowed.Where(static x => IsBanned(x.Target, NameOf(x.Signature))).Select(static x => $"{x.Type} calls {x.Target.Name}::{x.Signature} ({x.Needs})")];

        found.Should().BeEmpty("hard rule 18: these members send, run, migrate, claim, refresh a tenancy, read a body, dispose or stop, and no read of the module may call one");
    }

    [Fact]
    public void Every_member_of_the_ban_list_exists_in_the_wolverine_the_module_is_built_on()
    {
        // A renamed member would silently ban nothing: each named member must exist on its type (or an interface of it), each whole-type entry must have members, and each exception must exist.
        foreach ((Type type, string[]? members) in Banned)
        {
            string[] names = MemberNamesOf(type);

            names.Should().NotBeEmpty($"{type.Name} is on the ban list, so it must have members");

            foreach (string member in members ?? [])
            {
                names.Should().Contain(member, $"{type.Name}.{member} is on the ban list, so it must exist: a renamed member would ban nothing");
            }
        }

        foreach ((Type type, string member) in BannedExceptions)
        {
            MemberNamesOf(type).Should().Contain(member, $"{type.Name}.{member} is the exception to the whole-type entry and must exist");
        }

        DisposalAndHostedMembers.Should().Contain(["Dispose", "DisposeAsync", "StartAsync", "StopAsync"]);
    }

    [Fact]
    public void An_allowed_entry_names_a_caller_a_target_and_a_member_that_exist_and_a_gate()
    {
        foreach ((string type, Type target, string signature, string needs) in Allowed)
        {
            Module.GetType(type).Should().NotBeNull($"{type} is a type of the module");
            needs.Should().MatchRegex("^(read|own resource|[A-Z][A-Za-z]+)(:|$)", $"the gate of {target.Name}::{signature} is `read`, a capability or `own resource`");
            MemberExists(target, signature).Should().BeTrue($"{signature} must be a member of {target.FullName}: an entry that names nothing allows nothing and hides a rename");
        }

        Allowed.Select(static x => (x.Type, x.Target, x.Signature)).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void An_entry_allows_one_overload_and_not_another()
    {
        MethodInfo[] overloads = [.. typeof(IDeadLetters).GetMethods().Where(static x => x.Name == "SummarizeAllAsync")];

        overloads.Should().HaveCountGreaterThan(1, "D57 names one SummarizeAllAsync of two");
        overloads.Select(static x => x.ToString()).Should().OnlyHaveUniqueItems();

        Found first = new("Caller", typeof(IDeadLetters), overloads[0].ToString()!, "SummarizeAllAsync", Detections.CallsOfWolverine);
        Found second = new("Caller", typeof(IDeadLetters), overloads[1].ToString()!, "SummarizeAllAsync", Detections.CallsOfWolverine);
        (string, Type, string, string)[] list = [("Caller", typeof(IDeadLetters), overloads[0].ToString()!, "read")];

        Compare([first], list).Should().Be((Array.Empty<string>(), Array.Empty<string>()));
        Compare([second], list).Unlisted.Should().ContainSingle("the entry of the other overload allows nothing here");
        Compare([second], list).Stale.Should().ContainSingle();
    }

    /// <summary>The comparison, over a call set and an allow-list given to it, so that a test can show that it fails both ways.</summary>
    [Fact]
    public void The_comparison_fails_on_an_unlisted_call_and_on_a_stale_entry_and_on_neither_when_they_agree()
    {
        (string, Type, string, string)[] list = [("A", typeof(IMessageStore), "X get_X()", "read"), ("A", typeof(IMessageStore), "X get_Y()", "read")];
        Found x = new("A", typeof(IMessageStore), "X get_X()", "get_X", Detections.CallsOfWolverine);
        Found y = new("A", typeof(IMessageStore), "X get_Y()", "get_Y", Detections.CallsOfWolverine);
        Found find = new("B", typeof(MessageStoreCollection), "X FindAllAsync()", "FindAllAsync", Detections.CallsOfWolverine);

        Compare([x, y], list).Should().Be((Array.Empty<string>(), Array.Empty<string>()));

        (string[] unlisted, string[] stale) = Compare([x, y, find], list);

        unlisted.Should().Equal("B calls MessageStoreCollection::X FindAllAsync()");
        stale.Should().BeEmpty();

        (unlisted, stale) = Compare([x], list);

        unlisted.Should().BeEmpty();
        stale.Should().Equal("A is allowed IMessageStore::X get_Y() and no call uses it");
    }

    /// <summary>The ban list holds a banned interface's members on the classes that implement it, and the disposal and hosted-service members on every Wolverine or JasperFx type.</summary>
    [Theory]
    [InlineData(typeof(MultiTenantedMessageStore), "DrainAsync", true)]
    [InlineData(typeof(MultiTenantedMessageStore), "ReplayAsync", true)]
    [InlineData(typeof(MultiTenantedMessageStore), "Initialize", true)]
    [InlineData(typeof(MultiTenantedMessageStore), "StoreIncomingAsync", true)]
    [InlineData(typeof(MultiTenantedMessageStore), "AllIncomingAsync", true)]
    [InlineData(typeof(MultiTenantedMessageStore), "FetchCountsAsync", false)]
    [InlineData(typeof(MultiTenantedMessageStore), "get_Main", false)]
    [InlineData(typeof(MultiTenantedMessageStore), "get_Source", false)]
    [InlineData(typeof(MultiTenantedMessageStore), "DisposeAsync", true)]
    [InlineData(typeof(IMessageStore), "get_Uri", false)]
    [InlineData(typeof(IMessageStore), "get_Role", false)]
    [InlineData(typeof(IMessageStore), "get_TenantIds", false)]
    [InlineData(typeof(IMessageStore), "DrainAsync", true)]
    [InlineData(typeof(IMessageStore), "DisposeAsync", true)]
    [InlineData(typeof(IMessageStoreAdmin), "AllIncomingAsync", true)]
    [InlineData(typeof(IMessageStoreAdmin), "FetchCountsAsync", false)]
    [InlineData(typeof(ITenantedSource<IMessageStore>), "RefreshAsync", true)]
    [InlineData(typeof(ITenantedSource<IMessageStore>), "AllActive", false)]
    [InlineData(typeof(ITenantedMessageSource), "RefreshAsync", true)]
    [InlineData(typeof(ITenantedMessageSource), "RefreshLiteAsync", true)]
    [InlineData(typeof(MessageStoreCollection), "FindAllAsync", true)]
    [InlineData(typeof(MessageStoreCollection), "get_Main", false)]
    [InlineData(typeof(MessageStoreCollection), "DisposeAsync", true)]
    [InlineData(typeof(MessageDescriptor), ".ctor", true)]
    [InlineData(typeof(IDeadLetters), "ReplayAsync", true)]
    [InlineData(typeof(IDeadLetters), "QueryAsync", false)]
    [InlineData(typeof(AncillaryMessageStore), "get_Inner", false)]
    [InlineData(typeof(IWolverineRuntime), "StartAsync", true)]
    [InlineData(typeof(IWolverineRuntime), "get_Stores", false)]
    public void A_banned_member_is_banned_on_every_type_that_implements_the_banned_interface_and_the_ones_read_are_not(Type target, string member, bool banned) =>
        IsBanned(target, member).Should().Be(banned);

    [Fact]
    public void The_scan_finds_each_kind_of_thing_it_reports_in_a_fixture_and_each_outcome_is_the_one_expected()
    {
        Found[] found = [.. Scan(FixtureTypes(), [], Detections.All)];

        found.Should().OnlyContain(static x => x.Caller == typeof(WolverineCallAllowListTests).FullName, "a nested closure's call is its outermost type's: the fixture is nested in this class, so that is the outermost");

        // What each fixture call is and whether the ban list bans it on that target. All of them are unlisted, which is what fails the build; the banned ones are banned outright, and a disposal of a System type is reported and not banned (it is no allow-list entry's target).
        (string Target, string Member, Detections Kind, bool Banned)[] expected =
        [
            ("MessageStoreCollection", "FindAllAsync", Detections.CallsOfWolverine, true),
            ("ITenantedSource`1", "RefreshAsync", Detections.CallsOfWolverine, true),
            ("MessageDescriptor", ".ctor", Detections.CallsOfWolverine, true),
            ("IMessageStoreAdmin", "AllIncomingAsync", Detections.CallsOfWolverine, true),
            ("IMessageStore", "get_Role", Detections.CallsOfWolverine, false),
            ("MessageStoreCollection", "DrainAsync", Detections.CallsOfWolverine, true),
            ("MultiTenantedMessageStore", "DrainAsync", Detections.CallsOfWolverine, true),
            ("ServiceProviderServiceExtensions", "GetService", Detections.GenericArguments, false),
            ("ServiceProviderServiceExtensions", "GetServices", Detections.GenericArguments, false),
            ("IDisposable", "Dispose", Detections.Disposal, false),
            ("IAsyncDisposable", "DisposeAsync", Detections.Disposal, false),
            ("IHostedService", "StartAsync", Detections.Disposal, false),
            ("MessageStoreCollection", "DisposeAsync", Detections.CallsOfWolverine, true),
            ("MessageStoreCollection", "DurabilityCapabilityUri", Detections.Fields, false),
        ];

        foreach ((string target, string member, Detections kind, bool isBanned) in expected)
        {
            Found[] matching = [.. found.Where(x => x.Target.Name == target && x.Name == member && x.Kind == kind)];

            matching.Should().NotBeEmpty($"the fixture touches {target}::{member}, which the scan must report as {kind}");

            if (kind != Detections.Fields)
            {
                IsBanned(matching[0].Target, member).Should().Be(isBanned, $"{target}::{member}");
            }
        }

        (string[] unlisted, _) = Compare(found, Allowed);

        unlisted.Should().HaveCount(found.Select(static x => (x.Caller, x.Target, x.Signature)).Distinct().Count(), "none of the fixture's calls is on the allow-list, so each is reported");
    }

    [Theory]
    [InlineData(Detections.CallsOfWolverine, "FindAllAsync")]
    [InlineData(Detections.GenericArguments, "GetService")]
    [InlineData(Detections.Disposal, "Dispose")]
    [InlineData(Detections.Fields, "DurabilityCapabilityUri")]
    public void Each_detection_is_needed_the_fixture_is_found_with_it_and_not_without_it(Detections detection, string marker)
    {
        Found[] with = [.. Scan(FixtureTypes(), [], Detections.All)];
        Found[] without = [.. Scan(FixtureTypes(), [], Detections.All & ~detection)];

        with.Should().Contain(x => x.Kind == detection && x.Name == marker, $"with {detection} on, the fixture's {marker} is found by it");
        without.Should().NotContain(x => x.Kind == detection, $"without {detection}, nothing it reports is found");
        without.Should().NotContain(x => x.Name == marker && x.Kind == detection);
        without.Length.Should().BeLessThan(with.Length, $"{detection} is what finds part of the fixture: turned off, the scan sees less, and a regression that dropped it would fail here");
    }

    private static IEnumerable<Type> FixtureTypes() => [typeof(Fixture), .. typeof(Fixture).GetNestedTypes(AllDeclared)];

    /// <summary>Which calls are not allowed, and which allowed entries no call uses.</summary>
    private static (string[] Unlisted, string[] Stale) Compare(Found[] found, (string Type, Type Target, string Signature, string Needs)[] allowed)
    {
        (string Caller, Type Target, string Signature)[] keys = [.. found.Select(static x => (x.Caller, x.Target, x.Signature)).Distinct()];
        (string Caller, Type Target, string Signature)[] entries = [.. allowed.Select(static x => (x.Type, x.Target, x.Signature))];

        return
        (
            [.. keys.Where(call => !entries.Contains(call)).Select(static x => $"{x.Caller} calls {x.Target.Name}::{x.Signature}").Order(StringComparer.Ordinal)],
            [.. entries.Where(entry => !keys.Contains(entry)).Select(static x => $"{x.Caller} is allowed {x.Target.Name}::{x.Signature} and no call uses it").Order(StringComparer.Ordinal)]
        );
    }

    /// <summary>Whether the ban list bans calling the member named <paramref name="name" /> on <paramref name="target" />.</summary>
    private static bool IsBanned(Type target, string name)
    {
        if (DisposalAndHostedMembers.Contains(name, StringComparer.Ordinal) && IsWolverineOrJasperFx(target))
        {
            return true;
        }

        foreach ((Type type, string[]? members) in Banned)
        {
            bool assignable = type.IsGenericTypeDefinition
                ? (target.IsGenericType && target.GetGenericTypeDefinition() == type) || target.GetInterfaces().Any(x => x.IsGenericType && x.GetGenericTypeDefinition() == type)
                : type.IsAssignableFrom(target);

            if (!assignable)
            {
                continue;
            }

            bool named = members is null
                ? MemberNamesOf(type).Contains(name, StringComparer.Ordinal) && !BannedExceptions.Any(x => x.Type == type && x.Member == name)
                : members.Contains(name, StringComparer.Ordinal);

            if (named)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The names of the members of a type and of every interface it implements.</summary>
    private static string[] MemberNamesOf(Type type) =>
    [
        .. new[] { type }.Concat(type.GetInterfaces())
            .SelectMany(static x => x.GetMembers(AllMembers | BindingFlags.DeclaredOnly).Where(static member => member is MethodBase or FieldInfo).Select(static member => member.Name))
            .Distinct(StringComparer.Ordinal),
    ];

    private static bool MemberExists(Type target, string signature)
    {
        string name = NameOf(signature);
        Type[] owners = [target, .. target.GetInterfaces()];

        if (signature.StartsWith("field: ", StringComparison.Ordinal))
        {
            return owners.SelectMany(static x => x.GetFields(AllMembers)).Any(x => "field: " + x == signature);
        }

        MethodBase[] methods =
        [
            .. owners.SelectMany(static x => x.GetMethods(AllMembers | BindingFlags.FlattenHierarchy).Cast<MethodBase>().Concat(x.GetConstructors(AllMembers))),
        ];

        if (methods.Any(x => x.ToString() == signature))
        {
            return true;
        }

        // A call of a generic method is keyed by its instantiation (GetService[IWolverineRuntime]), which cannot be rebuilt from the text: a definition of that name with that many parameters must exist.
        return signature.Contains('[', StringComparison.Ordinal)
            && methods.Any(x => x.IsGenericMethodDefinition && x.Name == name && x.GetParameters().Length == ParameterCountOf(signature));
    }

    private static int ParameterCountOf(string signature)
    {
        string parameters = signature[(signature.LastIndexOf('(') + 1)..].TrimEnd(')');

        return parameters.Length == 0 ? 0 : parameters.Count(static x => x == ',') + 1;
    }

    /// <summary>The name of the member a signature (<c>Return Name[Args](Params)</c> or <c>field: Type Name</c>) is of.</summary>
    private static string NameOf(string signature)
    {
        Match match = SignatureName().Match(signature);

        return match.Success ? match.Groups["name"].Value : signature;
    }

    [GeneratedRegex(@"^(?:field: \S+ (?<name>\S+)|\S+ (?<name>[^\s\[(]+))")]
    private static partial Regex SignatureName();

    /// <summary>Everything the scan reports of <paramref name="types" />; a token that cannot be resolved is added to <paramref name="unresolved" />.</summary>
    private static IEnumerable<Found> Scan(IEnumerable<Type> types, List<string> unresolved, Detections enabled)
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
                string caller = Outermost(method.DeclaringType!).FullName!;
                int position = 0;

                while (position < il.Length)
                {
                    short value = il[position] == 0xFE && position + 1 < il.Length ? unchecked((short) (0xFE00 | il[++position])) : il[position];
                    position++;

                    OpCode code = OpCodesByValue[value];
                    bool isCall = code == OpCodes.Call || code == OpCodes.Callvirt || code == OpCodes.Newobj || code == OpCodes.Ldftn || code == OpCodes.Ldvirtftn;
                    bool isField = code == OpCodes.Ldfld || code == OpCodes.Ldflda || code == OpCodes.Ldsfld || code == OpCodes.Ldsflda || code == OpCodes.Stfld || code == OpCodes.Stsfld;

                    if (isCall || isField)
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

                        if (member?.DeclaringType is { } declaring)
                        {
                            foreach (Found found in Classify(caller, member, declaring, enabled))
                            {
                                yield return found;
                            }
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

    /// <summary>What a member the IL touches is, as far as the allow-list is concerned: nothing, or one report for each detection that finds it.</summary>
    private static IEnumerable<Found> Classify(string caller, MemberInfo member, Type declaring, Detections enabled)
    {
        if (member is FieldInfo field)
        {
            if (enabled.HasFlag(Detections.Fields) && IsWolverineOrJasperFx(declaring))
            {
                yield return new Found(caller, declaring, "field: " + field, field.Name, Detections.Fields);
            }

            yield break;
        }

        if (member is not MethodBase method)
        {
            yield break;
        }

        if (enabled.HasFlag(Detections.CallsOfWolverine) && IsWolverineOrJasperFx(declaring))
        {
            yield return new Found(caller, declaring, method.ToString()!, method.Name, Detections.CallsOfWolverine);
        }
        else if (enabled.HasFlag(Detections.GenericArguments) && method.IsGenericMethod && method.GetGenericArguments().SelectMany(Expand).Any(IsWolverineOrJasperFx))
        {
            yield return new Found(caller, declaring, method.ToString()!, method.Name, Detections.GenericArguments);
        }

        if (enabled.HasFlag(Detections.Disposal) && IsDisposalOrHosted(declaring, method))
        {
            yield return new Found(caller, declaring, method.ToString()!, method.Name, Detections.Disposal);
        }
    }

    /// <summary>A member of <c>IDisposable</c>, <c>IAsyncDisposable</c>, <c>IHostedService</c> or <c>IHostedLifecycleService</c>, or the member of a type that implements one of them that has such a member's name.</summary>
    private static bool IsDisposalOrHosted(Type declaring, MethodBase method) =>
        DisposalAndHostedTypes.Contains(declaring)
        || (DisposalAndHostedMembers.Contains(method.Name, StringComparer.Ordinal) && DisposalAndHostedTypes.Any(x => x.IsAssignableFrom(declaring)));

    private static IEnumerable<Type> Expand(Type type)
    {
        yield return type;

        foreach (Type inner in (type.HasElementType ? [type.GetElementType()!] : Array.Empty<Type>()).Concat(type.IsGenericType ? type.GetGenericArguments() : []).SelectMany(Expand))
        {
            yield return inner;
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
        !type.IsGenericParameter && type.Assembly.GetName().Name is { } name && (name.StartsWith("Wolverine", StringComparison.Ordinal) || name.StartsWith("JasperFx", StringComparison.Ordinal));

    /// <summary>Every kind of thing the scan must find, never run.</summary>
    private static class Fixture
    {
        public static void Run(
            MessageStoreCollection stores,
            ITenantedMessageSource source,
            IMessageStore store,
            IWolverineRuntime runtime,
            MultiTenantedMessageStore multiTenanted,
            IServiceProvider services,
            IHostedService hosted,
            IDisposable disposable)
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

            _ = multiTenanted.DrainAsync();

            // A generic method of the container that resolves Wolverine's own types.
            _ = services.GetService<IWolverineRuntime>();
            _ = services.GetServices<AncillaryMessageStore>().ToArray();

            // Disposing or stopping.
            disposable.Dispose();
            _ = store.DisposeAsync().AsTask();
            _ = hosted.StartAsync(CancellationToken.None);
            _ = stores.DisposeAsync().AsTask();

            // A field of Wolverine's.
            _ = MessageStoreCollection.DurabilityCapabilityUri;
        }
    }
}
