using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;

using DataStudio.Marten.Tests.Conventions;
using DataStudio.Wolverine.Internal;

namespace DataStudio.Wolverine.Tests.Conventions;

/// <summary>
/// <c>AddWolverine</c> refuses to start beside a shell that is not its own build or on a Wolverine below its floor or of another major, and says why (D57, D30's discipline). In this test host the shell
/// is always the module's own build, so each failure is driven through the guard's seam - the loaders are parameters - and the property that lets the guard run at all when an assembly is skewed,
/// that neither it nor the public method calling it names a type of Wolverine or JasperFx, is checked on the IL (<c>KafkaCoreVersionGuardTests</c> and <c>DekafClientGuardTests</c> are its models).
/// </summary>
public class WolverineVersionGuardTests
{
    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Assembly Module = typeof(WolverineModuleOptions).Assembly;

    private static readonly Assembly Shell = typeof(DataStudioBuilder).Assembly;

    private static readonly Dictionary<short, OpCode> ByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(static field => (OpCode) field.GetValue(null)!)
        .GroupBy(static code => code.Value)
        .ToDictionary(static group => group.Key, static group => group.First());

    [Fact]
    public void Beside_the_build_it_was_packed_with_and_the_wolverine_it_restores_the_guard_passes_and_so_does_the_registration()
    {
        WolverineVersionGuard.InformationalVersion(Shell).Should().Be(WolverineVersionGuard.InformationalVersion(Module), "one build stamps both");

        FluentActions.Invoking(WolverineVersionGuard.Ensure).Should().NotThrow();
        FluentActions.Invoking(() => new DataStudioBuilder(new Microsoft.Extensions.DependencyInjection.ServiceCollection()).AddWolverine()).Should().NotThrow();
    }

    [Fact]
    public void A_missing_shell_is_refused_and_the_central_pin_is_named()
    {
        FileNotFoundException notFound = new("Could not load file or assembly 'DataStudio'.", "DataStudio");
        string required = WolverineVersionGuard.ReleaseVersion(WolverineVersionGuard.InformationalVersion(Module));

        InvalidOperationException refusal = FluentActions
            .Invoking(() => WolverineVersionGuard.Ensure(Module, () => throw notFound, () => throw new FileNotFoundException()))
            .Should().Throw<InvalidOperationException>().Which;

        refusal.InnerException.Should().BeSameAs(notFound);
        refusal.Message.Should()
            .Contain($"DataStudio.Wolverine {required} needs DataStudio {required} exactly")
            .And.Contain("deployed without DataStudio")
            .And.Contain($"pin DataStudio to {required}");
    }

    [Fact]
    public void Another_version_of_the_shell_is_refused_and_named()
    {
        AssemblyBuilder module = WithVersion("0.5.0", floor: "7.0.0");

        FluentActions.Invoking(() => WolverineVersionGuard.Ensure(module, () => WithVersion("0.5.1"), () => WithVersion("7.0.0")))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should()
            .Contain("DataStudio.Wolverine 0.5.0 needs DataStudio 0.5.0 exactly, and found DataStudio 0.5.1.")
            .And.Contain("upgraded together");
    }

    [Fact]
    public void Two_commits_of_one_version_of_the_shell_are_named_in_full_between_two_release_builds()
    {
        AssemblyBuilder module = WithVersion("0.5.0+5f1c2a9d", "Release", "7.0.0");

        FluentActions.Invoking(() => WolverineVersionGuard.Ensure(module, () => WithVersion("0.5.0+0b7e3c41", "Release"), () => WithVersion("7.0.0")))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain("DataStudio.Wolverine 0.5.0+5f1c2a9d needs DataStudio 0.5.0+5f1c2a9d exactly, and found DataStudio 0.5.0+0b7e3c41.");
    }

    [Theory]
    [InlineData("0.5.0+5f1c2a9d", "Release", "0.5.0+5f1c2a9d", "Release", true)]
    [InlineData("0.5.0+5f1c2a9d", "Release", "0.5.0+0b7e3c41", "Release", false)]
    [InlineData("0.5.0+5f1c2a9d", "Debug", "0.5.0+0b7e3c41", "Debug", true)]
    [InlineData("0.5.0+5f1c2a9d", "Debug", "0.5.1+0b7e3c41", "Debug", false)]
    [InlineData("0.5.0+5f1c2a9d", "Release", "0.5.0+0b7e3c41", "Debug", true)]
    public void The_commit_is_compared_only_between_two_release_builds_that_both_carry_one(
        string module, string moduleConfiguration, string other, string otherConfiguration, bool passes)
    {
        bool bothRelease = WolverineVersionGuard.IsReleaseBuild(WithVersion(module, moduleConfiguration))
            && WolverineVersionGuard.IsReleaseBuild(WithVersion(other, otherConfiguration));

        WolverineVersionGuard.SameBuild(module, other, bothRelease).Should().Be(passes);
    }

    [Fact]
    public void Any_other_load_failure_of_the_shell_is_not_dressed_up_as_a_version_problem()
    {
        BadImageFormatException corrupt = new("not an assembly");

        FluentActions.Invoking(() => WolverineVersionGuard.Ensure(Module, () => throw corrupt, () => WithVersion("7.0.0")))
            .Should().Throw<BadImageFormatException>().Which.Should().BeSameAs(corrupt);
    }

    /// <summary>The floor is the build's: 7.0.0 now, read from the assembly's metadata, and the same as <c>Directory.Packages.props</c> says.</summary>
    [Fact]
    public void The_floor_is_the_one_the_build_wrote_and_Directory_Packages_props_says()
    {
        string props = File.ReadAllText(RepositoryRoot.Combine("Directory.Packages.props"));
        string declared = Regex.Match(props, @"<DataStudioWolverineFloor>([^<]+)</DataStudioWolverineFloor>").Groups[1].Value;

        declared.Should().NotBeEmpty();
        WolverineVersionGuard.Floor(Module).Should().Be(Version.Parse(declared));
        WolverineVersionGuard.Floor(Module).Should().Be(new Version(7, 0, 0));
        props.Should().Contain("Version=\"[$(DataStudioWolverineVersion), 8.0.0)\"", "the module's row excludes Wolverine 8");
        WolverineVersionGuard.SupportedMajor.Should().Be(7);
    }

    [Fact]
    public void A_build_with_no_floor_is_a_defect_of_the_package_and_says_so()
    {
        FluentActions.Invoking(() => WolverineVersionGuard.Floor(WithVersion("1.0.0")))
            .Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("DataStudioWolverineFloor is missing").And.Contain("defect of the package");
        FluentActions.Invoking(() => WolverineVersionGuard.Floor(WithVersion("1.0.0", floor: "garbage")))
            .Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("DataStudioWolverineFloor is \"garbage\"");
    }

    [Theory]
    [InlineData("6.61.0")]
    [InlineData("6.99.9")]
    [InlineData("8.0.0")]
    [InlineData("8.1.2")]
    [InlineData("1.0.0")]
    public void A_wolverine_below_the_floor_or_of_another_major_is_refused_naming_the_version_found_and_the_range(string found)
    {
        InvalidOperationException refusal = FluentActions
            .Invoking(() => WolverineVersionGuard.Ensure(Version.Parse(found), new Version(7, 0, 0), "3.0.0"))
            .Should().Throw<InvalidOperationException>().Which;

        refusal.Message.Should()
            .Contain($"this application uses Wolverine {found}")
            .And.Contain("[7.0.0, 8.0.0)")
            .And.Contain("DataStudio.Wolverine 3.0.0");
    }

    [Theory]
    [InlineData("7.0.0")]
    [InlineData("7.0.1")]
    [InlineData("7.2.0")]
    [InlineData("7.99.0")]
    public void A_wolverine_at_or_above_the_floor_and_below_the_next_major_is_accepted(string found) =>
        FluentActions.Invoking(() => WolverineVersionGuard.Ensure(Version.Parse(found), new Version(7, 0, 0), "3.0.0")).Should().NotThrow();

    [Fact]
    public void A_wolverine_whose_version_cannot_be_read_passes_and_a_pre_release_counts_as_its_version()
    {
        FluentActions.Invoking(() => WolverineVersionGuard.Ensure((Version?) null, new Version(7, 0, 0), "3.0.0")).Should().NotThrow();

        WolverineVersionGuard.ParseCore("7.0.0-rc.9+abc").Should().Be(new Version(7, 0, 0));
        WolverineVersionGuard.ParseCore("7.2.1+0a1b2c").Should().Be(new Version(7, 2, 1));
        WolverineVersionGuard.ParseCore("nonsense").Should().BeNull();
        WolverineVersionGuard.ParseCore(null).Should().BeNull();
    }

    [Fact]
    public void Through_the_loaders_a_wolverine_below_the_floor_is_refused_and_one_that_is_not_loaded_is_not_the_guards_business()
    {
        AssemblyBuilder module = WithVersion("3.0.0", floor: "7.0.0");

        FluentActions.Invoking(() => WolverineVersionGuard.Ensure(module, () => WithVersion("3.0.0"), () => WithVersion("6.61.0")))
            .Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("this application uses Wolverine 6.61.0");
        FluentActions.Invoking(() => WolverineVersionGuard.Ensure(module, () => WithVersion("3.0.0"), () => WithVersion("7.2.0"))).Should().NotThrow();
        FluentActions.Invoking(() => WolverineVersionGuard.Ensure(module, () => WithVersion("3.0.0"), () => throw new FileNotFoundException())).Should().NotThrow();
    }

    /// <summary>The public <c>AddWolverine</c> and the guard name no type of Wolverine or JasperFx, so the JIT can compile them when the host's Wolverine is missing or skewed.</summary>
    [Fact]
    public void Neither_AddWolverine_nor_the_guard_names_a_type_of_wolverine_or_jasperfx()
    {
        MethodBase[] methods = [AddWolverine, .. GuardMethods()];

        methods.Should().HaveCountGreaterThan(5, "the public method, the guard's checks and its loaders are all scanned");
        methods.SelectMany(ForbiddenMembersIn).Should().BeEmpty(
            "a Wolverine or JasperFx type here is resolved when the method is compiled - before the guard can run - and a skewed deployment then fails in the loader instead of with the guard's reason");
    }

    /// <summary>Anti-vacuity: the scan does see Wolverine types, in the method that is meant to hold them.</summary>
    [Fact]
    public void The_scan_finds_the_wolverine_types_where_they_are_meant_to_be()
    {
        MethodInfo addServices = typeof(WolverineDataStudioBuilderExtensions).GetMethod("AddWolverineServices", Declared)!;

        addServices.Should().NotBeNull();
        ForbiddenMembersIn(addServices).Should().BeEmpty("it names the module's own types only, which is fine");

        MethodInfo parts = typeof(DataStudio.Wolverine.Services.WolverineRuntimeStoreParts).GetProperty("Main", Declared | BindingFlags.Public)!.GetMethod!;

        ForbiddenMembersIn(parts).Should().NotBeEmpty("the runtime reading names Wolverine's types, and is nowhere near the guard");
    }

    [Fact]
    public void What_names_a_type_of_wolverine_is_never_inlined_into_what_runs_before_the_guard()
    {
        MethodInfo addServices = typeof(WolverineDataStudioBuilderExtensions).GetMethod("AddWolverineServices", Declared)!;
        MethodInfo ensure = typeof(WolverineVersionGuard).GetMethod(nameof(WolverineVersionGuard.Ensure), Type.EmptyTypes)!;
        MethodInfo loadShell = typeof(WolverineVersionGuard).GetMethod("LoadShell", Declared)!;
        MethodInfo loadWolverine = typeof(WolverineVersionGuard).GetMethod("LoadWolverine", Declared)!;

        foreach (MethodInfo method in new[] { addServices, ensure, loadShell, loadWolverine })
        {
            method.MethodImplementationFlags.HasFlag(MethodImplAttributes.NoInlining).Should().BeTrue(
                $"{method.Name} must be compiled on its own: inlined, its tokens would be resolved with its caller's");
        }
    }

    private static MethodInfo AddWolverine =>
        typeof(WolverineDataStudioBuilderExtensions).GetMethod(nameof(WolverineDataStudioBuilderExtensions.AddWolverine))!;

    private static AssemblyBuilder WithVersion(string informationalVersion, string? configuration = "Release", string? floor = null)
    {
        List<CustomAttributeBuilder> attributes =
        [
            new(typeof(AssemblyInformationalVersionAttribute).GetConstructor([typeof(string)])!, [informationalVersion]),
        ];

        if (configuration is not null)
        {
            attributes.Add(new(typeof(AssemblyConfigurationAttribute).GetConstructor([typeof(string)])!, [configuration]));
        }

        if (floor is not null)
        {
            attributes.Add(new(typeof(AssemblyMetadataAttribute).GetConstructor([typeof(string), typeof(string)])!, [WolverineVersionGuard.FloorMetadataKey, floor]));
        }

        return AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("GuardProbe" + Guid.NewGuid().ToString("N")),
            AssemblyBuilderAccess.Run,
            attributes);
    }

    private static IEnumerable<MethodBase> GuardMethods()
    {
        Type guard = typeof(WolverineVersionGuard);

        return new[] { guard }
            .Concat(guard.GetNestedTypes(Declared))
            .SelectMany(static type => type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
            .Where(static method => method.GetMethodBody() is not null);
    }

    private static IEnumerable<string> ForbiddenMembersIn(MethodBase method)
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
                MemberInfo member = method.Module.ResolveMember(BitConverter.ToInt32(il, position), typeArguments, methodArguments)!;

                if (TypesOf(member).Any(IsWolverineType))
                {
                    yield return $"{method.Name}: {code.Name} {member.DeclaringType?.Name}::{member}";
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

        foreach (LocalVariableInfo local in body.LocalVariables.Where(static x => Expand(x.LocalType).Any(IsWolverineType)))
        {
            yield return $"{method.Name}: local {local.LocalType.Name}";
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

    /// <summary>A type declared in an assembly whose name starts with <c>Wolverine</c> or <c>JasperFx</c>.</summary>
    private static bool IsWolverineType(Type type) =>
        !type.IsGenericParameter
        && type.Assembly.GetName().Name is { } name
        && (name.StartsWith("Wolverine", StringComparison.Ordinal) || name.StartsWith("JasperFx", StringComparison.Ordinal));
}
