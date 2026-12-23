using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>One package with a startup guard over the packages it is built on - a database module, or the Postgres engine - as <see cref="ModuleVersionGuardContract{TModule}" /> reads it.</summary>
public interface IGuardedModule
{
    /// <summary>The package's name, as a refusal names it.</summary>
    static abstract string PackageName { get; }

    /// <summary>The packages it is built on, in the order it must check them, each with the package whose reference brings it: written here, never read from the guard.</summary>
    static abstract (string Name, string Bringer)[] Required { get; }

    /// <summary>The package's own assembly.</summary>
    static abstract Assembly ModuleAssembly { get; }

    /// <summary>The package's guard.</summary>
    static abstract Type Guard { get; }

    /// <summary>The public <c>Add…()</c> that calls the guard first.</summary>
    static abstract MethodInfo Add { get; }

    /// <summary>The method that registers the package's services once the guard has passed.</summary>
    static abstract MethodInfo AddServices { get; }

    /// <summary>The guard's own check, as <c>Add…()</c> calls it.</summary>
    static abstract void Ensure();

    /// <summary>Adds the package to a container, through every public entry point that runs the guard.</summary>
    static abstract void Register(IServiceCollection services);

    /// <summary>The check through the guard's seam.</summary>
    static abstract void Ensure(Assembly guarded, Func<string, Assembly> load);
}

/// <summary>
/// A package's <c>Add…()</c> refuses to start beside another version of those it is built on than its own, or another build of its version, and says why - which is what a central
/// <c>PackageVersion</c> at another version produces under transitive pinning. One contract for the packages that share the check (<c>src/Shared/ModuleVersionGuard.cs</c>), derived once for each.
/// </summary>
/// <remarks>
/// In a test host the packages are always present and always the same build, so the failures are driven through the guard's seam - the loader is a parameter, and the assemblies are made in
/// memory with a version and a configuration - and the property that lets the guard run at all when an assembly is missing, that neither it nor the public method calling it names a member of a
/// package it checks, is checked on the IL.
/// </remarks>
/// <typeparam name="TModule">The package under test.</typeparam>
public abstract class ModuleVersionGuardContract<TModule>
    where TModule : IGuardedModule
{
    private const string TheoryData = "xUnit reads theory data from a static member of the test class, and it differs per package.";

    /// <summary>Every package checked, with the one whose reference brings it, one case each.</summary>
    [SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = TheoryData)]
    public static TheoryData<string, string> RequiredPackages
    {
        get
        {
            TheoryData<string, string> cases = [];

            foreach ((string name, string bringer) in TModule.Required)
            {
                cases.Add(name, bringer);
            }

            return cases;
        }
    }

    /// <summary>Every package checked beside a newer and beside an older version of it.</summary>
    [SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = TheoryData)]
    public static TheoryData<string, string, string> OtherVersions
    {
        get
        {
            TheoryData<string, string, string> cases = [];

            foreach ((string name, string bringer) in TModule.Required)
            {
                cases.Add(name, bringer, "3.0.1");
                cases.Add(name, bringer, "2.9.0");
            }

            return cases;
        }
    }

    [Fact]
    public void Beside_the_packages_it_was_built_with_the_guard_passes()
    {
        string version = Informational(TModule.ModuleAssembly);

        version.Should().NotBeNullOrWhiteSpace("the build stamped the package");

        foreach ((string name, _) in TModule.Required)
        {
            Informational(Assembly.Load(new AssemblyName(name))).Should().Be(version, "one build stamps them all");
        }

        FluentActions.Invoking(TModule.Ensure).Should().NotThrow();
        FluentActions.Invoking(() => TModule.Register(new ServiceCollection())).Should().NotThrow();
    }

    [Theory]
    [MemberData(nameof(RequiredPackages))]
    public void A_missing_package_is_refused_and_the_central_pin_is_named(string missingName, string bringer)
    {
        var missing = new FileNotFoundException("Could not load file or assembly '" + missingName + "'.", missingName);
        Assembly module = WithVersion("3.0.0");

        InvalidOperationException refusal = FluentActions
            .Invoking(() => TModule.Ensure(module, name => name == missingName ? throw missing : module))
            .Should().Throw<InvalidOperationException>().Which;

        refusal.InnerException.Should().BeSameAs(missing);
        refusal.Message.Should().Be(
            $"{TModule.PackageName} 3.0.0 needs {missingName} 3.0.0 exactly, and this application was deployed without {missingName}. The usual cause is a central PackageVersion for " +
            $"{missingName} at another version under CentralPackageTransitivePinningEnabled: NuGet then drops {missingName} from the graph without a warning. The packages are released together: pin " +
            $"{missingName} to 3.0.0, or remove its PackageVersion row and let {bringer} bring it.");
    }

    [Theory]
    [MemberData(nameof(OtherVersions))]
    public void Another_version_is_refused_and_named(string otherName, string bringer, string found)
    {
        Assembly module = WithVersion("3.0.0");

        FluentActions.Invoking(() => TModule.Ensure(module, name => name == otherName ? WithVersion(found) : module))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Be(
                $"{TModule.PackageName} 3.0.0 needs {otherName} 3.0.0 exactly, and found {otherName} {found}. The packages are released together and must be upgraded together: a " +
                $"central PackageVersion or a PackageReference for {otherName} must say 3.0.0, or be removed and let {bringer} bring it.");
    }

    [Fact]
    public void The_packages_are_checked_in_the_guards_order()
    {
        Assembly module = WithVersion("3.0.0");
        string[] names = [.. TModule.Required.Select(static x => x.Name)];

        for (int first = 0; first < names.Length; first++)
        {
            // Everything from this one on is another version: the refusal names the first of them.
            string[] others = names[first..];

            FluentActions.Invoking(() => TModule.Ensure(module, name => others.Contains(name) ? WithVersion("3.0.1") : module))
                .Should().Throw<InvalidOperationException>().Which.Message.Should().Contain($"needs {names[first]} 3.0.0 exactly");
        }
    }

    [Fact]
    public void Two_commits_of_one_release_version_are_named_in_full()
    {
        (string name, string bringer) = TModule.Required[0];
        Assembly module = WithVersion("3.0.0+5f1c2a9d");

        FluentActions.Invoking(() => TModule.Ensure(module, asked => asked == name ? WithVersion("3.0.0+0b7e3c41") : module))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Be(
                $"{TModule.PackageName} 3.0.0+5f1c2a9d needs {name} 3.0.0+5f1c2a9d exactly, and found {name} 3.0.0+0b7e3c41. The packages are released together and must be upgraded " +
                $"together: a central PackageVersion or a PackageReference for {name} must say 3.0.0, or be removed and let {bringer} bring it.");
    }

    /// <summary>
    /// The commit after the <c>+</c> is compared when, and only when, both assemblies are Release builds - as every pack is - and both carry one: the same version packed from two commits
    /// is refused. A Debug build compares the release versions only, because an IDE's incremental build after a commit recompiles one package with the new commit and leaves an unchanged one
    /// on the old; so does a mixed pair, a missing configuration, and a side with no commit.
    /// </summary>
    [Theory]
    // Release and Release: the commit counts.
    [InlineData("0.11.0+5f1c2a9d", "Release", "0.11.0+5f1c2a9d", "Release", true)]
    [InlineData("0.11.0+5f1c2a9d", "Release", "0.11.0+0b7e3c41", "Release", false)]
    [InlineData("0.11.0+5f1c2a9d", "Release", "0.11.1+5f1c2a9d", "Release", false)]
    [InlineData("0.11.0+5f1c2a9d", "release", "0.11.0+0b7e3c41", "Release", false)]
    // Release and Release, one side or neither with a commit: the version only.
    [InlineData("0.11.0+5f1c2a9d", "Release", "0.11.0", "Release", true)]
    [InlineData("0.11.0", "Release", "0.11.0+0b7e3c41", "Release", true)]
    [InlineData("0.11.0", "Release", "0.11.0", "Release", true)]
    [InlineData("0.11.0", "Release", "0.11.1", "Release", false)]
    // Debug and Debug: two commits are an incremental build, not a skew; another version still is.
    [InlineData("0.11.0+5f1c2a9d", "Debug", "0.11.0+0b7e3c41", "Debug", true)]
    [InlineData("0.11.0+5f1c2a9d", "Debug", "0.11.1+0b7e3c41", "Debug", false)]
    // Mixed, or no configuration at all: the version only.
    [InlineData("0.11.0+5f1c2a9d", "Release", "0.11.0+0b7e3c41", "Debug", true)]
    [InlineData("0.11.0+5f1c2a9d", "Debug", "0.11.0+0b7e3c41", "Release", true)]
    [InlineData("0.11.0+5f1c2a9d", "Release", "0.11.1+5f1c2a9d", "Debug", false)]
    [InlineData("0.11.0+5f1c2a9d", null, "0.11.0+0b7e3c41", "Release", true)]
    [InlineData("0.11.0+5f1c2a9d", null, "0.11.0+0b7e3c41", null, true)]
    public void The_commit_is_compared_only_between_two_release_builds_that_both_carry_one(
        string own, string? ownConfiguration, string other, string? otherConfiguration, bool passes)
    {
        string name = TModule.Required[0].Name;
        Assembly module = WithVersion(own, ownConfiguration);
        Assembly loaded = WithVersion(other, otherConfiguration);

        Action ensure = () => TModule.Ensure(module, asked => asked == name ? loaded : module);

        if (passes)
        {
            ensure.Should().NotThrow();
        }
        else
        {
            ensure.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain($"needs {name}");
        }
    }

    /// <summary>Two commits of one version, built in <paramref name="configuration" />: refused exactly when that is a Release build.</summary>
    [Theory]
    [InlineData("Release", true)]
    [InlineData("release", true)]
    [InlineData("Debug", false)]
    [InlineData("ReleaseWithSymbols", false)]
    [InlineData(null, false)]
    public void A_release_build_is_read_from_its_assembly_configuration(string? configuration, bool release)
    {
        string name = TModule.Required[0].Name;
        Assembly module = WithVersion("0.11.0+5f1c2a9d", configuration);
        Assembly loaded = WithVersion("0.11.0+0b7e3c41", configuration);

        Action ensure = () => TModule.Ensure(module, asked => asked == name ? loaded : module);

        if (release)
        {
            ensure.Should().Throw<InvalidOperationException>();
        }
        else
        {
            ensure.Should().NotThrow();
        }
    }

    /// <summary>What a refusal calls the package's own version, per informational version: with none at all it is the assembly's own version.</summary>
    [Theory]
    [InlineData("0.11.0+5f1c2a9d", "0.11.0")]
    [InlineData("0.11.0-rc.1+5f1c2a9d", "0.11.0-rc.1")]
    [InlineData("0.11.0", "0.11.0")]
    [InlineData("0.11.0+", "0.11.0")]
    [InlineData("", "?")]
    [InlineData(null, "0.0.0.0")]
    public void Only_the_version_before_the_build_metadata_is_compared(string? informational, string expected)
    {
        string name = TModule.Required[0].Name;
        Assembly module = WithVersion(informational);
        Assembly loaded = WithVersion("9.9.9");

        FluentActions.Invoking(() => TModule.Ensure(module, asked => asked == name ? loaded : module))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().StartWith($"{TModule.PackageName} {expected} needs {name} {expected} exactly, and found {name} 9.9.9.");
    }

    [Fact]
    public void Any_other_load_failure_is_not_dressed_up_as_a_version_problem()
    {
        var corrupt = new BadImageFormatException("not an assembly");
        Assembly module = WithVersion("3.0.0");

        FluentActions.Invoking(() => TModule.Ensure(module, _ => throw corrupt))
            .Should().Throw<BadImageFormatException>().Which.Should().BeSameAs(corrupt);
    }

    /// <summary>
    /// The public <c>Add…()</c>, the guard's own methods and the shared check's name no type or member of a package checked - in a call, a field, a token or a local - so the JIT can compile
    /// them, and the guard can explain, when one is missing or is a build whose members moved.
    /// </summary>
    [Fact]
    public void Neither_the_Add_method_nor_the_guard_names_a_member_of_a_checked_package()
    {
        MethodBase[] methods = [TModule.Add, .. GuardIl.MethodsOf(TModule.Guard), .. GuardIl.MethodsOf(SharedCheck)];

        methods.Should().HaveCountGreaterThan(4, "the public method, the guard's check and the shared one are all scanned");
        methods.SelectMany(static x => GuardIl.Named(x, IsGuarded)).Should().BeEmpty(
            "a member of another package here is resolved when the method is compiled - before the guard can run - and a deployment without it then fails with a bare " +
            "FileNotFoundException instead of the guard's reason");
    }

    /// <summary>Anti-vacuity: the scan does see the checked packages' members, in the method that is meant to hold them.</summary>
    [Fact]
    public void The_scan_finds_the_checked_packages_members_where_they_are_meant_to_be()
    {
        GuardIl.Named(TModule.AddServices, IsGuarded).Should().NotBeEmpty("the package's registration names what it is built on");
    }

    [Fact]
    public void What_names_a_checked_package_is_never_inlined_into_what_runs_before_the_guard()
    {
        MethodInfo[] methods =
        [
            TModule.AddServices,
            TModule.Guard.GetMethod("Ensure", Type.EmptyTypes)!,
            SharedCheck.GetMethod("Load", GuardIl.Declared)!,
        ];

        foreach (MethodInfo method in methods)
        {
            method.Should().NotBeNull();
            method.MethodImplementationFlags.HasFlag(MethodImplAttributes.NoInlining).Should().BeTrue(
                $"{method.Name} must be compiled on its own: inlined, its tokens would be resolved with its caller's");
        }
    }

    /// <summary>A guard that is called after the package's services are registered has guarded nothing, and one that is not called at all breaks no test in a host whose versions agree.</summary>
    [Fact]
    public void The_Add_method_calls_the_guard_before_it_registers_the_package()
    {
        MethodInfo ensure = TModule.Guard.GetMethod("Ensure", Type.EmptyTypes)!;
        List<MemberInfo> calls = [.. GuardIl.CallsIn(TModule.Add)];

        calls.Should().Contain(ensure).And.Contain(TModule.AddServices);
        calls.IndexOf(ensure).Should().BeLessThan(calls.IndexOf(TModule.AddServices));
    }

    /// <summary>The check compiled into the package from <c>src/Shared/</c>: no test project can name it, since it is embedded in its assembly.</summary>
    private static Type SharedCheck => TModule.ModuleAssembly.GetType("DataStudio.Internal.ModuleVersionGuard", throwOnError: true)!;

    /// <summary>
    /// A type of a package checked, but <c>DataStudioBuilder</c>: it is a module's <c>Add…()</c>'s own first parameter, which the loader resolves before the body runs whatever the
    /// body names. The shell's other types are named by the registration method alone, as every checked package's are.
    /// </summary>
    private static bool IsGuarded(Type type) =>
        !type.IsGenericParameter
        && type != typeof(DataStudioBuilder)
        && type.Assembly.GetName().Name is { } assembly
        && TModule.Required.Any(x => x.Name == assembly);

    private static string Informational(Assembly assembly) =>
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;

    /// <summary>A throwaway in-memory assembly, so that every pair of versions the guard can meet goes through the real <c>Ensure</c>. A null version or configuration leaves the attribute out.</summary>
    private static AssemblyBuilder WithVersion(string? informationalVersion, string? configuration = "Release")
    {
        List<CustomAttributeBuilder> attributes = [];

        if (informationalVersion is not null)
        {
            attributes.Add(new(typeof(AssemblyInformationalVersionAttribute).GetConstructor([typeof(string)])!, [informationalVersion]));
        }

        if (configuration is not null)
        {
            attributes.Add(new(typeof(AssemblyConfigurationAttribute).GetConstructor([typeof(string)])!, [configuration]));
        }

        return AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("GuardProbe" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run, attributes);
    }
}

/// <summary>What a method's IL names: the scan the guard tests hold the split between a guard and what it guards with.</summary>
internal static class GuardIl
{
    /// <summary>Every member a type declares itself.</summary>
    internal const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Dictionary<short, OpCode> ByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(static field => (OpCode) field.GetValue(null)!)
        .GroupBy(static code => code.Value)
        .ToDictionary(static group => group.Key, static group => group.First());

    /// <summary>Every method of a type with a body, the compiler's nested helpers (a lambda's holder) included.</summary>
    internal static IEnumerable<MethodBase> MethodsOf(Type type) =>
        new[] { type }
            .Concat(type.GetNestedTypes(Declared))
            .SelectMany(static x => x.GetMethods(Declared).Cast<MethodBase>().Concat(x.GetConstructors(Declared)))
            .Where(static method => method.GetMethodBody() is not null);

    /// <summary>The members a method's body calls, in IL order.</summary>
    internal static IEnumerable<MemberInfo> CallsIn(MethodBase method) =>
        Operands(method)
            .Where(static x => x.Code == OpCodes.Call || x.Code == OpCodes.Callvirt || x.Code == OpCodes.Newobj)
            .Select(static x => x.Member);

    /// <summary>Each type or member a method's body names that <paramref name="guarded" /> says is one, as <c>opcode member</c> or <c>local type</c>.</summary>
    internal static IEnumerable<string> Named(MethodBase method, Func<Type, bool> guarded)
    {
        foreach ((OpCode code, MemberInfo member) in Operands(method))
        {
            if (TypesOf(member).Any(guarded))
            {
                yield return $"{method.Name}: {code.Name} {member.DeclaringType?.Name}::{member}";
            }
        }

        foreach (LocalVariableInfo local in method.GetMethodBody()!.LocalVariables.Where(x => Expand(x.LocalType).Any(guarded)))
        {
            yield return $"{method.Name}: local {local.LocalType.Name}";
        }
    }

    private static IEnumerable<(OpCode Code, MemberInfo Member)> Operands(MethodBase method)
    {
        byte[] il = method.GetMethodBody()!.GetILAsByteArray()!;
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
                yield return (code, method.Module.ResolveMember(BitConverter.ToInt32(il, position), typeArguments, methodArguments)!);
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
}
