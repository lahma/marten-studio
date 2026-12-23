using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>One database module whose startup guard compares through the core's, as <see cref="ModuleVersionGuardContract{TModule}" /> reads it.</summary>
public interface IGuardedModule
{
    /// <summary>The package's name, as a refusal names it.</summary>
    static abstract string PackageName { get; }

    /// <summary>The packages the module is built on, in the order it must check them: written here, never read from the guard.</summary>
    static abstract string[] Required { get; }

    /// <summary>The module's own assembly.</summary>
    static abstract Assembly ModuleAssembly { get; }

    /// <summary>The module's guard.</summary>
    static abstract Type Guard { get; }

    /// <summary>The public <c>Add…()</c> that calls the guard first.</summary>
    static abstract MethodInfo Add { get; }

    /// <summary>The method that registers the module's services once the guard has passed.</summary>
    static abstract MethodInfo AddServices { get; }

    /// <summary>The guard's own check, as <c>Add…()</c> calls it.</summary>
    static abstract void Ensure();

    /// <summary>Adds the module to a container.</summary>
    static abstract void Register(IServiceCollection services);

    /// <summary>The check through the guard's seam.</summary>
    static abstract void Ensure(Assembly guarded, Func<string, Assembly> load, Action<Assembly, Func<string, Assembly>>? compare);
}

/// <summary>
/// A database module's <c>Add…()</c> refuses to start beside a newer package of those it is built on than its own, or another build of its version, and says why - which is what a central
/// <c>PackageVersion</c> at another version produces under transitive pinning. One contract for the modules that share the check (<c>src/Shared/ModuleVersionGuard.cs</c>), derived once per module.
/// </summary>
/// <remarks>
/// In a test host the packages are always present and always the same build, so the failures are driven through the guard's seam - the loader is a parameter - and the property that lets the
/// guard run at all when an assembly is missing, that neither it nor the public method calling it names a member of a package it checks, is checked on the IL.
/// </remarks>
/// <typeparam name="TModule">The module under test.</typeparam>
public abstract class ModuleVersionGuardContract<TModule>
    where TModule : IGuardedModule
{
    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private const string Shell = "DataStudio";

    private const string Core = "DataStudio.Database.Core";

    private static readonly Dictionary<short, OpCode> ByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(static field => (OpCode) field.GetValue(null)!)
        .GroupBy(static code => code.Value)
        .ToDictionary(static group => group.Key, static group => group.First());

    /// <summary>Every package the module is built on, one case each.</summary>
    [SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "xUnit reads theory data from a static member of the test class, and it differs per module.")]
    public static TheoryData<string> RequiredPackages => new(TModule.Required);

    [Fact]
    public void Beside_the_packages_it_was_built_with_the_guard_passes()
    {
        string version = Informational(TModule.ModuleAssembly);

        version.Should().NotBeNullOrWhiteSpace("the build stamped the module");

        foreach (string name in TModule.Required)
        {
            Informational(Assembly.Load(new AssemblyName(name))).Should().Be(version, "one build stamps them all");
        }

        FluentActions.Invoking(TModule.Ensure).Should().NotThrow();
        FluentActions.Invoking(() => TModule.Register(new ServiceCollection())).Should().NotThrow();
    }

    [Theory]
    [MemberData(nameof(RequiredPackages))]
    public void A_missing_package_is_refused_and_the_central_pin_is_named(string missingName)
    {
        var missing = new FileNotFoundException("Could not load file or assembly '" + missingName + "'.", missingName);
        string required = "3.0.0";
        Assembly module = WithVersion(required);

        InvalidOperationException refusal = FluentActions
            .Invoking(() => TModule.Ensure(module, name => name == missingName ? throw missing : WithVersion(required), null))
            .Should().Throw<InvalidOperationException>().Which;

        refusal.InnerException.Should().BeSameAs(missing);
        refusal.Message.Should().Be(
            $"{TModule.PackageName} {required} needs {missingName} {required} exactly, and this application was deployed without {missingName}. The usual cause is a central PackageVersion for " +
            $"{missingName} at another version under CentralPackageTransitivePinningEnabled: NuGet then drops {missingName} from the graph without a warning. The packages are released together: pin " +
            $"{missingName} to {required}, or remove its PackageVersion row and let {TModule.PackageName} bring it.");
    }

    /// <summary>The core's own sentence for a missing assembly (<c>StudioVersionGuard.MissingMessage</c>) is repeated word for word where the core cannot be named: one test pins both.</summary>
    [Fact]
    public void A_missing_core_is_refused_in_the_cores_own_words()
    {
        string required = "3.0.0";
        var missing = new FileNotFoundException("Could not load file or assembly '" + Core + "'.", Core);

        string said = FluentActions
            .Invoking(() => TModule.Ensure(WithVersion(required), name => name == Core ? throw missing : WithVersion(required), null))
            .Should().Throw<InvalidOperationException>().Which.Message;

        said.Should().Be(StudioVersionGuard.MissingMessage(TModule.PackageName, required, Core));
    }

    [Theory]
    [MemberData(nameof(RequiredPackages))]
    public void Another_version_is_refused_and_named(string otherName)
    {
        Assembly module = WithVersion("3.0.0");

        FluentActions.Invoking(() => TModule.Ensure(module, name => WithVersion(name == otherName ? "3.0.1" : "3.0.0"), null))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Be(
                $"{TModule.PackageName} 3.0.0 needs {otherName} 3.0.0 exactly, and found {otherName} 3.0.1. The packages are released together and must be upgraded together: a " +
                $"central PackageVersion or a PackageReference for {otherName} must say 3.0.0, or be removed and let {TModule.PackageName} bring it.");
    }

    [Fact]
    public void The_packages_are_checked_in_the_modules_order()
    {
        Assembly module = WithVersion("3.0.0");

        for (int first = 0; first < TModule.Required.Length; first++)
        {
            // Everything from this one on is another version: the refusal names the first of them.
            string[] others = TModule.Required[first..];

            FluentActions.Invoking(() => TModule.Ensure(module, name => WithVersion(others.Contains(name) ? "3.0.1" : "3.0.0"), null))
                .Should().Throw<InvalidOperationException>().Which.Message.Should().Contain($"needs {TModule.Required[first]} 3.0.0 exactly");
        }
    }

    [Fact]
    public void Two_commits_of_one_release_version_are_named_in_full()
    {
        FluentActions.Invoking(() => TModule.Ensure(
                WithVersion("3.0.0+5f1c2a9d"), name => WithVersion(name == Core ? "3.0.0+0b7e3c41" : "3.0.0+5f1c2a9d"), null))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain($"{TModule.PackageName} 3.0.0+5f1c2a9d needs {Core} 3.0.0+5f1c2a9d exactly, and found {Core} 3.0.0+0b7e3c41.");
    }

    /// <summary>
    /// REVIEW-2A, finding 3: a core of another build whose <c>StudioVersionGuard.Ensure</c> moved or changed shape fails the call with a <see cref="MissingMemberException" /> (a
    /// <see cref="MissingMethodException" /> is one) or a <see cref="TypeLoadException" />: the bare exception this guard exists to replace. It is worded as the skew it is, naming the core found.
    /// </summary>
    [Theory]
    [InlineData(typeof(MissingMethodException))]
    [InlineData(typeof(MissingMemberException))]
    [InlineData(typeof(TypeLoadException))]
    public void A_core_whose_check_changed_shape_is_refused_in_the_guards_own_words(Type thrown)
    {
        Exception changed = (Exception) Activator.CreateInstance(
            thrown,
            "Method not found: 'Void DataStudio.Database.Services.StudioVersionGuard.Ensure(System.String, System.Reflection.Assembly, System.String, System.Func`1<System.Reflection.Assembly>)'.")!;

        InvalidOperationException refusal = FluentActions
            .Invoking(() => TModule.Ensure(WithVersion("3.0.0"), name => WithVersion(name == Core ? "3.0.1" : "3.0.0"), (_, _) => throw changed))
            .Should().Throw<InvalidOperationException>().Which;

        refusal.InnerException.Should().BeSameAs(changed);
        refusal.Message.Should().Be(
            $"{TModule.PackageName} 3.0.0 needs {Core} 3.0.0 exactly, and found {Core} 3.0.1, whose startup check this version of {TModule.PackageName} cannot call. " +
            $"The packages are released together and must be upgraded together: a central PackageVersion or a PackageReference for {Core} must say 3.0.0, or be removed and let {TModule.PackageName} bring it.");
    }

    [Fact]
    public void The_comparisons_own_refusal_is_not_replaced_by_the_skew_sentence()
    {
        InvalidOperationException own = new("the core's own sentence");

        FluentActions.Invoking(() => TModule.Ensure(WithVersion("3.0.0"), _ => WithVersion("3.0.0"), (_, _) => throw own))
            .Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(own);
    }

    [Fact]
    public void Any_other_load_failure_is_not_dressed_up_as_a_version_problem()
    {
        var corrupt = new BadImageFormatException("not an assembly");

        // The first assembly the guard compares is the one that fails to load, so no real assembly's version is read.
        FluentActions.Invoking(() => TModule.Ensure(WithVersion("3.0.0"), name => name == TModule.Required[0] ? throw corrupt : WithVersion("3.0.0"), null))
            .Should().Throw<BadImageFormatException>().Which.Should().BeSameAs(corrupt);
    }

    /// <summary>
    /// The public <c>Add…()</c>, the guard's own methods and the shared check's name no type or member of a package checked - in a call, a field, a token or a local - so the JIT can compile
    /// them, and the guard can explain, when a newer one whose members moved is loaded. The one method that compares through the core's guard, <c>Compare</c>, is the exception that proves
    /// it: it is compiled only once the core is known to be there.
    /// </summary>
    [Fact]
    public void Neither_the_Add_method_nor_the_guard_names_a_member_of_a_checked_package()
    {
        MethodBase[] methods = [TModule.Add, .. MethodsOf(TModule.Guard), .. MethodsOf(SharedCheck).Where(static x => x.Name != "Compare")];

        methods.Should().HaveCountGreaterThan(4, "the public method, the guard's check and the shared one are all scanned");
        methods.SelectMany(Named).Should().BeEmpty(
            "a member of another package here is resolved when the method is compiled - before the guard can run - and a deployment without it then fails with a bare " +
            "FileNotFoundException instead of the guard's reason");
    }

    /// <summary>Anti-vacuity: the scan does see the checked packages' members, in the methods that are meant to hold them.</summary>
    [Fact]
    public void The_scan_finds_the_checked_packages_members_where_they_are_meant_to_be()
    {
        Named(TModule.AddServices).Should().NotBeEmpty("the module's registration registers the kit's services");
        Named(SharedCheck.GetMethod("Compare", Declared)!).Should().NotBeEmpty("Compare asks the core's guard");
    }

    [Fact]
    public void What_names_a_checked_package_is_never_inlined_into_what_runs_before_the_guard()
    {
        MethodInfo[] methods =
        [
            TModule.AddServices,
            TModule.Guard.GetMethod("Ensure", Type.EmptyTypes)!,
            SharedCheck.GetMethod("Compare", Declared)!,
            SharedCheck.GetMethod("Load", Declared)!,
        ];

        foreach (MethodInfo method in methods)
        {
            method.Should().NotBeNull();
            method.MethodImplementationFlags.HasFlag(MethodImplAttributes.NoInlining).Should().BeTrue(
                $"{method.Name} must be compiled on its own: inlined, its tokens would be resolved with its caller's");
        }
    }

    /// <summary>The check compiled into the module from <c>src/Shared/</c>: no test project can name it, since it is embedded in its assembly.</summary>
    private static Type SharedCheck => TModule.ModuleAssembly.GetType("DataStudio.Internal.ModuleVersionGuard", throwOnError: true)!;

    private static string Informational(Assembly assembly) =>
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;

    /// <summary>A throwaway in-memory assembly carrying <paramref name="informationalVersion" />, so every pair of versions the guard can meet goes through the real <c>Ensure</c>.</summary>
    private static AssemblyBuilder WithVersion(string informationalVersion)
    {
        CustomAttributeBuilder[] attributes =
        [
            new(typeof(AssemblyInformationalVersionAttribute).GetConstructor([typeof(string)])!, [informationalVersion]),
            new(typeof(AssemblyConfigurationAttribute).GetConstructor([typeof(string)])!, ["Release"]),
        ];

        return AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("GuardProbe" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run, attributes);
    }

    private static IEnumerable<MethodBase> MethodsOf(Type type) =>
        new[] { type }
            .Concat(type.GetNestedTypes(Declared))
            .SelectMany(static x => x.GetMethods(Declared).Cast<MethodBase>().Concat(x.GetConstructors(Declared)))
            .Where(static method => method.GetMethodBody() is not null);

    /// <summary>Each type or member of a checked package a method's body names, as <c>opcode member</c> or <c>local type</c>.</summary>
    private static IEnumerable<string> Named(MethodBase method)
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

                if (TypesOf(member).Any(IsGuarded))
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

        foreach (LocalVariableInfo local in body.LocalVariables.Where(static x => Expand(x.LocalType).Any(IsGuarded)))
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

    /// <summary>
    /// A type of a package the module checks, but the shell's: <c>DataStudioBuilder</c> is <c>Add…()</c>'s own first parameter and the loader resolves it before the body runs whatever the
    /// body names, so the guard cannot cover the shell, whose other types are named by the registration method alone.
    /// </summary>
    private static bool IsGuarded(Type type) =>
        !type.IsGenericParameter
        && type.Assembly.GetName().Name is { } assembly
        && assembly != Shell
        && TModule.Required.Contains(assembly, StringComparer.Ordinal);
}
