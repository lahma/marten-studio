using System.Reflection;
using System.Reflection.Emit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Fisher.Internal;
using DataStudio.Sqlite;

namespace DataStudio.Fisher.Tests.Conventions;

/// <summary>
/// <c>AddFisher</c> refuses to start beside a newer DataStudio, DataStudio.Sqlite, DataStudio.Database.Core, DataStudio.Database or DataStudio.JasperFx than its own, or another build of its version, and says why - which is
/// what a central <c>PackageVersion</c> at another version produces under transitive pinning. Modelled on the Postgres module's guard tests.
/// </summary>
/// <remarks>
/// In this test host the five assemblies are always present and always the same build, so the failures are driven through the guard's seam - the loader is a parameter - and the
/// property that lets the guard run at all when an assembly is missing, that neither it nor the public method calling it names a member of the core or the kit, is checked on the IL.
/// </remarks>
public class FisherVersionGuardTests
{
    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Assembly Module = typeof(FisherOptions).Assembly;
    private static readonly Assembly Sqlite = typeof(SqliteOptions).Assembly;
    private static readonly Assembly Shell = typeof(DataStudio.Components.StudioRoutes).Assembly;
    private static readonly Assembly Core = typeof(DataStudio.Database.Services.StudioScope).Assembly;
    private static readonly Assembly Kit = typeof(DataStudio.Database.Services.Settings.DatabaseKitRegistration).Assembly;
    private static readonly Assembly StoreKit = typeof(DataStudio.StoreKit.Services.StoreRoutes).Assembly;

    private static readonly Dictionary<short, OpCode> ByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(static field => (OpCode) field.GetValue(null)!)
        .GroupBy(static code => code.Value)
        .ToDictionary(static group => group.Key, static group => group.First());

    [Fact]
    public void Beside_the_packages_it_was_built_with_the_guard_passes()
    {
        string version = Informational(Module);

        version.Should().NotBeNullOrWhiteSpace("the build stamped the module");
        Informational(Sqlite).Should().Be(version, "one build stamps all six");
        Informational(Shell).Should().Be(version);
        Informational(Core).Should().Be(version);
        Informational(Kit).Should().Be(version);
        Informational(StoreKit).Should().Be(version);

        FluentActions.Invoking(() => FisherVersionGuard.Ensure()).Should().NotThrow();
        FluentActions.Invoking(() => new ServiceCollection().AddDataStudio().AddFisher()).Should().NotThrow();
    }

    [Theory]
    [InlineData("DataStudio.Sqlite")]
    [InlineData("DataStudio")]
    [InlineData("DataStudio.Database.Core")]
    [InlineData("DataStudio.Database")]
    [InlineData("DataStudio.JasperFx")]
    public void A_missing_package_is_refused_and_the_central_pin_is_named(string missingName)
    {
        var missing = new FileNotFoundException("Could not load file or assembly '" + missingName + "'.", missingName);
        string required = "3.0.0";
        Assembly module = WithVersion(required);

        InvalidOperationException refusal = FluentActions
            .Invoking(() => FisherVersionGuard.Ensure(
                module,
                () => missingName == "DataStudio.Sqlite" ? throw missing : WithVersion(required),
                () => missingName == "DataStudio" ? throw missing : WithVersion(required),
                () => missingName == "DataStudio.Database.Core" ? throw missing : WithVersion(required),
                () => missingName == "DataStudio.Database" ? throw missing : WithVersion(required),
                () => missingName == "DataStudio.JasperFx" ? throw missing : WithVersion(required)))
            .Should().Throw<InvalidOperationException>().Which;

        refusal.InnerException.Should().BeSameAs(missing);
        refusal.Message.Should()
            .Contain($"DataStudio.Fisher {required} needs {missingName} {required} exactly")
            .And.Contain("deployed without " + missingName)
            .And.Contain("central PackageVersion for " + missingName + " at another version")
            .And.Contain("CentralPackageTransitivePinningEnabled")
            .And.Contain($"pin {missingName} to {required}")
            .And.Contain("let DataStudio.Fisher bring it");
    }

    /// <summary>The core's own sentence for a missing assembly (<c>StudioVersionGuard.MissingMessage</c>) is repeated word for word where the core cannot be named: one test pins both.</summary>
    [Fact]
    public void A_missing_core_is_refused_in_the_cores_own_words()
    {
        string required = "3.0.0";
        var missing = new FileNotFoundException("Could not load file or assembly 'DataStudio.Database.Core'.", "DataStudio.Database.Core");

        string said = FluentActions
            .Invoking(() => FisherVersionGuard.Ensure(WithVersion(required), () => Sqlite, () => Shell, () => throw missing, () => Kit, () => StoreKit))
            .Should().Throw<InvalidOperationException>().Which.Message;

        said.Should().Be(DataStudio.Database.Services.StudioVersionGuard.MissingMessage("DataStudio.Fisher", required, "DataStudio.Database.Core"));
    }

    [Theory]
    [InlineData("DataStudio.Sqlite")]
    [InlineData("DataStudio")]
    [InlineData("DataStudio.Database.Core")]
    [InlineData("DataStudio.Database")]
    [InlineData("DataStudio.JasperFx")]
    public void Another_version_is_refused_and_named(string otherName)
    {
        Assembly module = WithVersion("3.0.0");

        FluentActions.Invoking(() => FisherVersionGuard.Ensure(
                module,
                () => otherName == "DataStudio.Sqlite" ? WithVersion("3.0.1") : WithVersion("3.0.0"),
                () => otherName == "DataStudio" ? WithVersion("3.0.1") : WithVersion("3.0.0"),
                () => otherName == "DataStudio.Database.Core" ? WithVersion("3.0.1") : WithVersion("3.0.0"),
                () => otherName == "DataStudio.Database" ? WithVersion("3.0.1") : WithVersion("3.0.0"),
                () => otherName == "DataStudio.JasperFx" ? WithVersion("3.0.1") : WithVersion("3.0.0")))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should()
            .Contain($"DataStudio.Fisher 3.0.0 needs {otherName} 3.0.0 exactly, and found {otherName} 3.0.1.")
            .And.Contain($"central PackageVersion or a PackageReference for {otherName} must say 3.0.0");
    }

    [Fact]
    public void The_sqlite_module_is_checked_before_the_shell_the_shell_before_the_core_the_core_before_the_kit_and_the_kit_before_the_store_kit()
    {
        Assembly module = WithVersion("3.0.0");

        FluentActions.Invoking(() => FisherVersionGuard.Ensure(module, () => WithVersion("3.0.1"), () => WithVersion("3.0.2"), () => WithVersion("3.0.3"), () => WithVersion("3.0.4"), () => WithVersion("3.0.5")))
            .Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("needs DataStudio.Sqlite 3.0.0 exactly");

        FluentActions.Invoking(() => FisherVersionGuard.Ensure(module, () => WithVersion("3.0.0"), () => WithVersion("3.0.2"), () => WithVersion("3.0.3"), () => WithVersion("3.0.4"), () => WithVersion("3.0.5")))
            .Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("needs DataStudio 3.0.0 exactly");

        FluentActions.Invoking(() => FisherVersionGuard.Ensure(module, () => WithVersion("3.0.0"), () => WithVersion("3.0.0"), () => WithVersion("3.0.3"), () => WithVersion("3.0.4"), () => WithVersion("3.0.5")))
            .Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("needs DataStudio.Database.Core 3.0.0 exactly");

        FluentActions.Invoking(() => FisherVersionGuard.Ensure(module, () => WithVersion("3.0.0"), () => WithVersion("3.0.0"), () => WithVersion("3.0.0"), () => WithVersion("3.0.4"), () => WithVersion("3.0.5")))
            .Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("needs DataStudio.Database 3.0.0 exactly");

        FluentActions.Invoking(() => FisherVersionGuard.Ensure(module, () => WithVersion("3.0.0"), () => WithVersion("3.0.0"), () => WithVersion("3.0.0"), () => WithVersion("3.0.0"), () => WithVersion("3.0.5")))
            .Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("needs DataStudio.JasperFx 3.0.0 exactly");
    }

    [Fact]
    public void Two_commits_of_one_release_version_are_named_in_full()
    {
        FluentActions.Invoking(() => FisherVersionGuard.Ensure(
                WithVersion("3.0.0+5f1c2a9d", "Release"), () => WithVersion("3.0.0+5f1c2a9d", "Release"), () => WithVersion("3.0.0+5f1c2a9d", "Release"), () => WithVersion("3.0.0+0b7e3c41", "Release"), () => WithVersion("3.0.0+5f1c2a9d", "Release")))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain("DataStudio.Fisher 3.0.0+5f1c2a9d needs DataStudio.Database.Core 3.0.0+5f1c2a9d exactly, and found DataStudio.Database.Core 3.0.0+0b7e3c41.");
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
            .Invoking(() => FisherVersionGuard.Ensure(WithVersion("3.0.0"), () => Sqlite, () => Shell, () => WithVersion("3.0.1"), () => Kit, (_, _, _, _, _) => throw changed))
            .Should().Throw<InvalidOperationException>().Which;

        refusal.InnerException.Should().BeSameAs(changed);
        refusal.Message.Should().Be(FisherVersionGuard.SkewWording("3.0.0", "3.0.1"))
            .And.Contain("DataStudio.Fisher 3.0.0 needs DataStudio.Database.Core 3.0.0 exactly, and found DataStudio.Database.Core 3.0.1, whose startup check this version of DataStudio.Fisher cannot call.")
            .And.Contain("a central PackageVersion or a PackageReference for DataStudio.Database.Core must say 3.0.0");
    }

    [Fact]
    public void The_comparisons_own_refusal_is_not_replaced_by_the_skew_sentence()
    {
        InvalidOperationException own = new("the core's own sentence");

        FluentActions.Invoking(() => FisherVersionGuard.Ensure(WithVersion("3.0.0"), () => Sqlite, () => Shell, () => Core, () => Kit, (_, _, _, _, _) => throw own))
            .Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(own);
    }

    [Fact]
    public void Any_other_load_failure_is_not_dressed_up_as_a_version_problem()
    {
        var corrupt = new BadImageFormatException("not an assembly");

        // The first assembly the guard compares is the one that fails to load, so no real assembly's version is read: this build's own (3.0.0 locally, the CHANGELOG's on CI) would
        // otherwise be compared with the fake module's and refused before the corrupt load is reached.
        FluentActions.Invoking(() => FisherVersionGuard.Ensure(WithVersion("3.0.0"), () => throw corrupt, () => Shell, () => Core, () => Kit))
            .Should().Throw<BadImageFormatException>().Which.Should().BeSameAs(corrupt);
    }

    /// <summary>
    /// The public <c>AddFisher</c> and the guard's own methods name no type or member of the core or the kit - in a call, a field, a token or a local - so the JIT can compile them, and the
    /// guard can explain, when a newer one whose members moved is loaded. The one method that compares through the core's guard, <c>Compare</c>, is the exception that proves it:
    /// it is compiled only once the core is known to be there.
    /// </summary>
    [Fact]
    public void Neither_AddFisher_nor_the_guard_names_a_member_of_the_sqlite_module_the_core_or_the_kit()
    {
        MethodBase[] methods = [AddFisher, .. GuardMethods().Where(static x => !x.Name.StartsWith("Compare", StringComparison.Ordinal))];

        methods.Should().HaveCountGreaterThan(4, "the public method, the guard's check and its loaders are all scanned");
        methods.SelectMany(Named).Should().BeEmpty(
            "a member of another package here is resolved when the method is compiled - before the guard can run - and a deployment without it then fails with a bare " +
            "FileNotFoundException instead of the guard's reason");
    }

    /// <summary>Anti-vacuity: the scan does see the core's members, in the methods that are meant to hold them.</summary>
    [Fact]
    public void The_scan_finds_the_sqlite_modules_the_cores_and_the_kits_members_where_they_are_meant_to_be()
    {
        Named(typeof(FisherDataStudioBuilderExtensions).GetMethod("AddFisherServices", Declared)!).Should().NotBeEmpty("AddFisherServices registers the kit's services");
        Named(typeof(FisherVersionGuard).GetMethod("Compare", Declared)!).Should().NotBeEmpty("Compare asks the core's guard");
        Named(typeof(FisherVersionGuard).GetMethod("CompareStoreKit", Declared)!).Should().NotBeEmpty("CompareStoreKit asks the core's guard about the store kit");
    }

    [Fact]
    public void What_names_the_core_or_the_kit_is_never_inlined_into_what_runs_before_the_guard()
    {
        MethodInfo[] methods =
        [
            typeof(FisherDataStudioBuilderExtensions).GetMethod("AddFisherServices", Declared)!,
            typeof(FisherVersionGuard).GetMethod(nameof(FisherVersionGuard.Ensure), Type.EmptyTypes)!,
            typeof(FisherVersionGuard).GetMethod("Compare", Declared)!,
            typeof(FisherVersionGuard).GetMethod("CompareStoreKit", Declared)!,
            typeof(FisherVersionGuard).GetMethod("LoadStoreKit", Declared)!,
            typeof(FisherVersionGuard).GetMethod("LoadSqlite", Declared)!,
            typeof(FisherVersionGuard).GetMethod("LoadShell", Declared)!,
            typeof(FisherVersionGuard).GetMethod("LoadDatabaseCore", Declared)!,
            typeof(FisherVersionGuard).GetMethod("LoadDatabaseKit", Declared)!,
        ];

        foreach (MethodInfo method in methods)
        {
            method.Should().NotBeNull();
            method.MethodImplementationFlags.HasFlag(MethodImplAttributes.NoInlining).Should().BeTrue(
                $"{method.Name} must be compiled on its own: inlined, its tokens would be resolved with its caller's");
        }
    }

    private static MethodInfo AddFisher =>
        typeof(FisherDataStudioBuilderExtensions).GetMethod(nameof(FisherDataStudioBuilderExtensions.AddFisher), [typeof(DataStudioBuilder), typeof(Action<FisherOptions>)])!;

    private static string Informational(Assembly assembly) =>
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;

    /// <summary>A throwaway in-memory assembly carrying <paramref name="informationalVersion" />, so every pair of versions the guard can meet goes through the real <c>Ensure</c>.</summary>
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

        return AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("GuardProbe" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run, attributes);
    }

    private static IEnumerable<MethodBase> GuardMethods()
    {
        Type guard = typeof(FisherVersionGuard);

        return new[] { guard }
            .Concat(guard.GetNestedTypes(Declared))
            .SelectMany(static type => type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
            .Where(static method => method.GetMethodBody() is not null);
    }

    /// <summary>Each type or member of the core or the kit a method's body names, as <c>opcode member</c> or <c>local type</c>.</summary>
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
    /// A type of the SQLite module, the core, the kit or the store kit: four of the five assemblies the guard checks, which neither it nor <c>AddFisher</c> may name. The shell's <c>DataStudioBuilder</c> is <c>AddFisher</c>'s own
    /// first parameter and the loader resolves it before the body runs whatever the body names, so the guard cannot cover it, and the body only hands it on; the shell's other types
    /// (<c>StudioRegistrationMarker</c>) are named by <c>AddFisherServices</c> alone.
    /// </summary>
    private static bool IsGuarded(Type type) =>
        !type.IsGenericParameter
        && type != typeof(DataStudioBuilder)
        && type.Assembly.GetName().Name is FisherVersionGuard.SqliteAssemblyName or FisherVersionGuard.DatabaseCoreAssemblyName or FisherVersionGuard.DatabaseKitAssemblyName
            or FisherVersionGuard.StoreKitAssemblyName;
}
