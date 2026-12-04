using System.Reflection;
using System.Reflection.Emit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Postgres.Internal;

namespace DataStudio.Postgres.Tests.Conventions;

/// <summary>
/// The Postgres engine refuses to run beside a DataStudio.Database.Core that is not its own build, whether a host reaches it through the module or alone
/// (<c>AddPostgresDiagnostics()</c>, the health check, the connection history), and says why - which is what a central <c>PackageVersion</c> at another
/// version produces under transitive pinning.
/// </summary>
/// <remarks>
/// The core is always present and always the same build in this test host, so the failures are driven through the shared guard's seam - the loader is a
/// parameter - and the properties that let the engine's guard run at all when the core is missing, that it names no core type and that each entry point
/// calls it first and names none before it, are checked on the IL. Modelled on <c>PostgresDiagnosticsVersionGuardTests</c>.
/// </remarks>
public class DatabaseCoreVersionGuardTests
{
    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Assembly Engine = typeof(PostgresDiagnosticsOptions).Assembly;

    private static readonly Assembly Core = typeof(StudioScope).Assembly;

    private static readonly Dictionary<short, OpCode> ByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(static field => (OpCode) field.GetValue(null)!)
        .GroupBy(static code => code.Value)
        .ToDictionary(static group => group.Key, static group => group.First());

    [Fact]
    public void Beside_the_core_it_was_built_with_the_guard_passes()
    {
        StudioVersionGuard.InformationalVersion(Core)
            .Should().Be(StudioVersionGuard.InformationalVersion(Engine), "one build stamps both, commit included");

        FluentActions.Invoking(() => DatabaseCoreVersionGuard.Ensure()).Should().NotThrow();
        FluentActions.Invoking(() => StudioVersionGuard.Ensure(
            DatabaseCoreVersionGuard.RequiringPackage, Engine, DatabaseCoreVersionGuard.CoreAssemblyName, () => Core)).Should().NotThrow();
        FluentActions.Invoking(() => new ServiceCollection().AddPostgresDiagnostics()).Should().NotThrow();
        FluentActions.Invoking(() => new ServiceCollection().AddHealthChecks().AddPostgresDiagnostics()).Should().NotThrow();
        FluentActions.Invoking(() => new ServiceCollection().AddPostgresConnectionHistory()).Should().NotThrow();
        FluentActions.Invoking(() => new ServiceCollection().AddPostgresConnectionHistoryReader()).Should().NotThrow();
    }

    [Fact]
    public void A_missing_core_is_refused_and_the_central_pin_is_named()
    {
        var missing = new FileNotFoundException("Could not load file or assembly 'DataStudio.Database.Core'.", "DataStudio.Database.Core");
        string required = StudioVersionGuard.ReleaseVersion(Engine);

        InvalidOperationException refusal = FluentActions
            .Invoking(() => StudioVersionGuard.Ensure(DatabaseCoreVersionGuard.RequiringPackage, Engine, DatabaseCoreVersionGuard.CoreAssemblyName, () => throw missing))
            .Should().Throw<InvalidOperationException>().Which;

        refusal.InnerException.Should().BeSameAs(missing);
        refusal.Message.Should()
            .Contain($"DataStudio.Postgres.Diagnostics {required} needs DataStudio.Database.Core {required} exactly")
            .And.Contain("deployed without DataStudio.Database.Core")
            .And.Contain("central PackageVersion for DataStudio.Database.Core at another version")
            .And.Contain("CentralPackageTransitivePinningEnabled")
            .And.Contain($"pin DataStudio.Database.Core to {required}")
            .And.Contain("let DataStudio.Postgres.Diagnostics bring it");
    }

    /// <summary>
    /// The engine's guard words a missing core itself, because a method that names a core type cannot be compiled when the core is missing; the core's own
    /// words for the same case are pinned to it, so the two cannot drift.
    /// </summary>
    [Fact]
    public void The_engines_own_words_for_a_missing_core_are_the_cores()
    {
        DatabaseCoreVersionGuard.MissingWording("1.2.3").Should().Be(
            StudioVersionGuard.MissingMessage(DatabaseCoreVersionGuard.RequiringPackage, "1.2.3", DatabaseCoreVersionGuard.CoreAssemblyName));
    }

    [Fact]
    public void Another_core_version_is_refused_and_named()
    {
        FluentActions.Invoking(() => StudioVersionGuard.Ensure("DataStudio.Postgres.Diagnostics", WithVersion("0.11.0"), "DataStudio.Database.Core", () => WithVersion("0.11.1")))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should()
            .Contain("DataStudio.Postgres.Diagnostics 0.11.0 needs DataStudio.Database.Core 0.11.0 exactly, and found DataStudio.Database.Core 0.11.1.")
            .And.Contain("upgraded together")
            .And.Contain("central PackageVersion or a PackageReference for DataStudio.Database.Core must say 0.11.0")
            .And.Contain("let DataStudio.Postgres.Diagnostics bring it");
    }

    [Fact]
    public void Two_commits_of_one_version_are_named_in_full()
    {
        FluentActions.Invoking(() => StudioVersionGuard.Ensure(
                "DataStudio.Postgres.Diagnostics", WithVersion("0.11.0+5f1c2a9d", "Release"), "DataStudio.Database.Core", () => WithVersion("0.11.0+0b7e3c41", "Release")))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should()
            .Contain("DataStudio.Postgres.Diagnostics 0.11.0+5f1c2a9d needs DataStudio.Database.Core 0.11.0+5f1c2a9d exactly, and found DataStudio.Database.Core 0.11.0+0b7e3c41.")
            .And.Contain("must say 0.11.0,");
    }

    [Theory]
    [InlineData("0.11.0+5f1c2a9d", "Release", "0.11.0+5f1c2a9d", "Release", true)]
    [InlineData("0.11.0+5f1c2a9d", "Release", "0.11.0+0b7e3c41", "Release", false)]
    [InlineData("0.11.0+5f1c2a9d", "Debug", "0.11.0+0b7e3c41", "Debug", true)]
    [InlineData("0.11.0+5f1c2a9d", "Debug", "0.11.1+0b7e3c41", "Debug", false)]
    [InlineData("0.11.0+5f1c2a9d", "Release", "0.11.0", "Release", true)]
    [InlineData("0.11.0+5f1c2a9d", null, "0.11.0+0b7e3c41", null, true)]
    public void The_commit_is_compared_only_between_two_release_builds_that_both_carry_one(
        string engine, string? engineConfiguration, string core, string? coreConfiguration, bool passes)
    {
        AssemblyBuilder engineAssembly = WithVersion(engine, engineConfiguration);
        AssemblyBuilder coreAssembly = WithVersion(core, coreConfiguration);

        Action ensure = () => StudioVersionGuard.Ensure("DataStudio.Postgres.Diagnostics", engineAssembly, "DataStudio.Database.Core", () => coreAssembly);

        if (passes)
        {
            ensure.Should().NotThrow();
        }
        else
        {
            ensure.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("needs DataStudio.Database.Core");
        }
    }

    [Fact]
    public void Any_other_load_failure_is_not_dressed_up_as_a_version_problem()
    {
        var corrupt = new BadImageFormatException("not an assembly");

        FluentActions.Invoking(() => StudioVersionGuard.Ensure("DataStudio.Postgres.Diagnostics", Engine, "DataStudio.Database.Core", () => throw corrupt))
            .Should().Throw<BadImageFormatException>().Which.Should().BeSameAs(corrupt);
    }

    /// <summary>
    /// REVIEW-1B, finding 2: a core of another build whose <c>StudioVersionGuard.Ensure</c> moved or changed shape fails the call into it with the loader's
    /// <c>MissingMethodException</c> or <c>TypeLoadException</c>; the guard turns that into the version refusal, naming the core it found.
    /// </summary>
    private static Exception Uncallable(string kind) => kind switch
    {
        "method" => new MissingMethodException("Method not found: 'Void DataStudio.Database.Services.StudioVersionGuard.Ensure(...)'."),
        "field" => new MissingFieldException("Field not found."),
        "member" => new MissingMemberException("Member not found."),
        _ => new TypeLoadException("Could not load type 'DataStudio.Database.Services.StudioVersionGuard'."),
    };

    [Theory]
    [InlineData("method")]
    [InlineData("field")]
    [InlineData("member")]
    [InlineData("type")]
    public void A_core_whose_check_cannot_be_called_is_refused_as_another_version_and_the_core_found_is_named(string kind)
    {
        Exception loaderFailure = Uncallable(kind);
        AssemblyBuilder engine = WithVersion("3.0.0+5f1c2a9d");

        InvalidOperationException refusal = FluentActions
            .Invoking(() => DatabaseCoreVersionGuard.Ensure(engine, _ => throw loaderFailure, () => WithVersion("3.1.0+0b7e3c41")))
            .Should().Throw<InvalidOperationException>().Which;

        refusal.InnerException.Should().BeSameAs(loaderFailure);
        refusal.Message.Should()
            .Contain("DataStudio.Postgres.Diagnostics 3.0.0 needs DataStudio.Database.Core 3.0.0 exactly, and found DataStudio.Database.Core 3.1.0+0b7e3c41")
            .And.Contain("cannot call")
            .And.Contain("upgraded together")
            .And.Contain("must say 3.0.0")
            .And.Contain("let DataStudio.Postgres.Diagnostics bring it");
        refusal.Message.Should().Be(DatabaseCoreVersionGuard.SkewWording("3.0.0", "3.1.0+0b7e3c41"));
    }

    [Fact]
    public void A_core_that_cannot_even_be_read_is_still_refused_without_a_version()
    {
        FluentActions
            .Invoking(() => DatabaseCoreVersionGuard.Ensure(
                WithVersion("3.0.0"),
                _ => throw new MissingMethodException("moved"),
                () => throw new FileNotFoundException("gone", "DataStudio.Database.Core")))
            .Should().Throw<InvalidOperationException>().Which.Message.Should()
            .Contain("found DataStudio.Database.Core of another build")
            .And.NotContain("bare");
    }

    [Fact]
    public void The_guard_still_words_a_missing_core_and_passes_every_other_failure_through()
    {
        var missing = new FileNotFoundException("Could not load file or assembly 'DataStudio.Database.Core'.", "DataStudio.Database.Core, Version=3.0.0.0");
        FluentActions.Invoking(() => DatabaseCoreVersionGuard.Ensure(WithVersion("3.0.0"), _ => throw missing, () => WithVersion("3.0.0")))
            .Should().Throw<InvalidOperationException>().Which.Message.Should().Be(DatabaseCoreVersionGuard.MissingWording("3.0.0"));

        var another = new FileNotFoundException("Could not load file or assembly 'Microsoft.Extensions.Logging'.", "Microsoft.Extensions.Logging");
        FluentActions.Invoking(() => DatabaseCoreVersionGuard.Ensure(WithVersion("3.0.0"), _ => throw another, () => WithVersion("3.0.0")))
            .Should().Throw<FileNotFoundException>().Which.Should().BeSameAs(another);

        var refusal = new InvalidOperationException("the core's own refusal");
        FluentActions.Invoking(() => DatabaseCoreVersionGuard.Ensure(WithVersion("3.0.0"), _ => throw refusal, () => WithVersion("3.0.0")))
            .Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(refusal);
    }

    /// <summary>The engine's guard names no database core type or member, so the JIT can compile it, and it can explain, when the core is missing.</summary>
    [Fact]
    public void The_engines_guard_names_no_core_member_outside_the_one_method_that_must()
    {
        MethodBase[] methods = [.. GuardMethods().Where(static x => x.Name != "EnsureCore")];

        methods.Should().HaveCountGreaterThan(3, "the guard's check, its words, its loader and its version reader are all scanned");
        methods.SelectMany(CoreMembersIn).Should().BeEmpty(
            "a core member here is resolved when the method is compiled - before the guard can say why the core is missing - and the host then fails " +
            "with a bare FileNotFoundException instead of the guard's reason");
    }

    /// <summary>Anti-vacuity: the scan above does see core members, in the one method that is meant to hold them.</summary>
    [Fact]
    public void The_scan_finds_core_members_where_they_are_meant_to_be()
    {
        MethodInfo ensureCore = typeof(DatabaseCoreVersionGuard).GetMethod("EnsureCore", Declared)!;

        ensureCore.Should().NotBeNull();
        CoreMembersIn(ensureCore).Should().NotBeEmpty("EnsureCore calls the core's StudioVersionGuard");
    }

    [Fact]
    public void What_names_the_core_is_never_inlined_into_what_runs_before_the_guard()
    {
        MethodInfo ensure = typeof(DatabaseCoreVersionGuard).GetMethod(nameof(DatabaseCoreVersionGuard.Ensure), Type.EmptyTypes)!;
        MethodInfo ensureCore = typeof(DatabaseCoreVersionGuard).GetMethod("EnsureCore", Declared)!;
        MethodInfo load = typeof(DatabaseCoreVersionGuard).GetMethod("LoadCore", Declared)!;

        MethodInfo[] mustNotInline = [ensure, ensureCore, load, .. EntryPoints().Select(static x => x.Body)];

        foreach (MethodInfo method in mustNotInline)
        {
            method.Should().NotBeNull();
            method.MethodImplementationFlags.HasFlag(MethodImplAttributes.NoInlining).Should().BeTrue(
                $"{method.Name} must be compiled on its own: inlined, its tokens would be resolved with its caller's");
        }
    }

    /// <summary>Each public entry point of the engine calls the guard before any other call, and names no core type or member itself.</summary>
    [Fact]
    public void Every_entry_point_of_the_engine_calls_the_guard_first()
    {
        (MethodInfo entry, MethodInfo body)[] entryPoints = [.. EntryPoints()];

        entryPoints.Should().HaveCount(4, "AddPostgresDiagnostics (services and health checks) and the connection history's sampler and reader");

        MethodInfo ensure = typeof(DatabaseCoreVersionGuard).GetMethod(nameof(DatabaseCoreVersionGuard.Ensure), Type.EmptyTypes)!;

        foreach ((MethodInfo entry, MethodInfo body) in entryPoints)
        {
            CallsIn(entry).First().Should().Be(ensure, $"{entry.DeclaringType!.Name}.{entry.Name} must call the guard before anything else");
            CallsIn(entry).Should().Contain(body, $"{entry.Name} hands over to its body only after the guard");
            CoreMembersIn(entry).Should().BeEmpty($"{entry.Name} names no core member itself: that is the body's");
        }
    }

    /// <summary>The four public methods and, for each, the <c>NoInlining</c> method that holds its body.</summary>
    private static IEnumerable<(MethodInfo Entry, MethodInfo Body)> EntryPoints()
    {
        Type services = typeof(PostgresDiagnosticsServiceCollectionExtensions);
        Type health = typeof(PostgresDiagnosticsHealthChecksBuilderExtensions);
        Type history = typeof(PostgresConnectionHistoryServiceCollectionExtensions);

        yield return (services.GetMethod(nameof(PostgresDiagnosticsServiceCollectionExtensions.AddPostgresDiagnostics))!, services.GetMethod("AddPostgresDiagnosticsServices", Declared)!);
        yield return (health.GetMethod(nameof(PostgresDiagnosticsHealthChecksBuilderExtensions.AddPostgresDiagnostics))!, health.GetMethod("AddPostgresDiagnosticsHealthCheck", Declared)!);
        yield return (history.GetMethod(nameof(PostgresConnectionHistoryServiceCollectionExtensions.AddPostgresConnectionHistory))!, history.GetMethod("AddConnectionHistoryServices", Declared)!);
        yield return (history.GetMethod(nameof(PostgresConnectionHistoryServiceCollectionExtensions.AddPostgresConnectionHistoryReader))!, history.GetMethod("AddConnectionHistoryReaderServices", Declared)!);
    }

    private static AssemblyBuilder WithVersion(string informationalVersion, string? configuration = "Release")
    {
        List<CustomAttributeBuilder> attributes =
        [
            new(typeof(AssemblyInformationalVersionAttribute).GetConstructor([typeof(string)])!, [informationalVersion]),
        ];

        if (configuration is not null)
        {
            attributes.Add(new(typeof(AssemblyConfigurationAttribute).GetConstructor([typeof(string)])!, [configuration]));
        }

        return AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("GuardProbe" + Guid.NewGuid().ToString("N")),
            AssemblyBuilderAccess.Run,
            attributes);
    }

    /// <summary>Every method of the guard, the compiler's nested helpers included.</summary>
    private static IEnumerable<MethodBase> GuardMethods()
    {
        Type guard = typeof(DatabaseCoreVersionGuard);

        return new[] { guard }
            .Concat(guard.GetNestedTypes(Declared))
            .SelectMany(static type => type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
            .Where(static method => method.GetMethodBody() is not null);
    }

    /// <summary>The members a method's body calls, in IL order.</summary>
    private static IEnumerable<MemberInfo> CallsIn(MethodBase method)
    {
        foreach ((OpCode code, MemberInfo? member) in Operands(method))
        {
            if (member is not null && (code == OpCodes.Call || code == OpCodes.Callvirt || code == OpCodes.Newobj))
            {
                yield return member;
            }
        }
    }

    /// <summary>Each core type or member a method's body names, as <c>opcode member</c> or <c>local type</c>.</summary>
    private static IEnumerable<string> CoreMembersIn(MethodBase method)
    {
        foreach ((OpCode code, MemberInfo? member) in Operands(method))
        {
            if (member is not null && TypesOf(member).Any(IsCore))
            {
                yield return $"{method.Name}: {code.Name} {member.DeclaringType?.Name}::{member}";
            }
        }

        foreach (LocalVariableInfo local in method.GetMethodBody()!.LocalVariables.Where(static x => Expand(x.LocalType).Any(IsCore)))
        {
            yield return $"{method.Name}: local {local.LocalType.Name}";
        }
    }

    private static IEnumerable<(OpCode Code, MemberInfo? Member)> Operands(MethodBase method)
    {
        MethodBody body = method.GetMethodBody()!;
        byte[] il = body.GetILAsByteArray()!;
        Type[]? typeArguments = method.DeclaringType is { IsGenericType: true } owner ? owner.GetGenericArguments() : null;
        Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        int position = 0;

        while (position < il.Length)
        {
            short value = il[position] == 0xFE && position + 1 < il.Length
                ? unchecked((short) (0xFE00 | il[++position]))
                : il[position];
            position++;

            OpCode code = ByValue[value];

            if (code.OperandType is OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType or OperandType.InlineTok)
            {
                yield return (code, method.Module.ResolveMember(BitConverter.ToInt32(il, position), typeArguments, methodArguments));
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

    private static IEnumerable<Type> TypesOf(MemberInfo member) => member switch
    {
        Type type => Expand(type),
        MethodInfo method => Expand(method.DeclaringType)
            .Concat(Expand(method.ReturnType))
            .Concat(method.GetParameters().SelectMany(static x => Expand(x.ParameterType)))
            .Concat(method.IsGenericMethod ? method.GetGenericArguments().SelectMany(Expand) : []),
        ConstructorInfo constructor => Expand(constructor.DeclaringType)
            .Concat(constructor.GetParameters().SelectMany(static x => Expand(x.ParameterType))),
        FieldInfo field => Expand(field.DeclaringType).Concat(Expand(field.FieldType)),
        _ => Expand(member.DeclaringType),
    };

    /// <summary>A type, its element type and its generic arguments, all the way down.</summary>
    private static IEnumerable<Type> Expand(Type? type)
    {
        if (type is null)
        {
            yield break;
        }

        yield return type;

        foreach (Type inner in (type.HasElementType ? [type.GetElementType()!] : Array.Empty<Type>())
            .Concat(type.IsGenericType ? type.GetGenericArguments() : [])
            .SelectMany(Expand))
        {
            yield return inner;
        }
    }

    private static bool IsCore(Type type) =>
        !type.IsGenericParameter && type.Assembly.GetName().Name == DatabaseCoreVersionGuard.CoreAssemblyName;
}
