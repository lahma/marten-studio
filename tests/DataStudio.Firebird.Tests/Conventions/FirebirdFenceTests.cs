using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Sources;
using DataStudio.Marten.Tests.Conventions;

using FirebirdSql.Data.FirebirdClient;

namespace DataStudio.Firebird.Tests.Conventions;

/// <summary>
/// The fences around <c>DataStudio.Firebird</c>. Hard rule 16: the module references the shell, <c>DataStudio.Database.Core</c>, the database kit <c>DataStudio.Database</c> and
/// <c>FirebirdSql.Data.FirebirdClient</c> and nothing else - no other driver, store or module - at its project file, its restore graph and its built references, and its source names
/// none of them. And D58's: nothing outside <c>Internal/Sql/</c> names a Firebird connection, command or transaction, the source registry's recognition of a data source aside, so
/// that there is one way to read.
/// </summary>
/// <remarks>
/// <b>A missing restore record fails; it never skips</b> (D19's rule). Each check has a case proving it can fail, and the real checks each assert what they read is not nothing.
/// </remarks>
public class FirebirdFenceTests
{
    private const string Module = "DataStudio.Firebird";

    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly string[] AllowedProjects = ["DataStudio", "DataStudio.Database.Core", "DataStudio.Database"];

    /// <summary>What the module may never reference, as a package, a project or an assembly, by prefix.</summary>
    private static readonly string[] Forbidden =
    [
        "Npgsql", "Marten", "JasperFx", "Weasel", "Fisher",
        "Microsoft.Data.Sqlite", "SQLitePCLRaw",
        "Confluent", "Dekaf", "Wolverine", "librdkafka",
        "DataStudio.Postgres", "DataStudio.Marten", "DataStudio.Kafka", "DataStudio.Sqlite", "DataStudio.Fisher", "DataStudio.Wolverine", "DataStudio.JasperFx",
    ];

    private static readonly string[] ForbiddenWords = ["Npgsql", "Postgres", "Marten", "Kafka", "Sqlite"];

    /// <summary>The types a read goes through, which only the builder folder and the source registry may name.</summary>
    private static readonly Type[] ReadTypes = [typeof(FbConnection), typeof(FbCommand), typeof(FbTransaction)];

    private static readonly Dictionary<short, OpCode> ByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(static field => (OpCode) field.GetValue(null)!)
        .GroupBy(static code => code.Value)
        .ToDictionary(static group => group.Key, static group => group.First());

    private static bool IsForbidden(string name) => Forbidden.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void The_project_file_references_the_shell_the_database_core_the_database_kit_and_the_provider_and_nothing_else()
    {
        XDocument document = XDocument.Load(RepositoryRoot.Combine("src", Module, Module + ".csproj"));

        References(document, "PackageReference").Should().Equal("FirebirdSql.Data.FirebirdClient");
        References(document, "ProjectReference").Should().BeEquivalentTo(AllowedProjects);
    }

    [Fact]
    public void What_the_project_restores_holds_the_provider_and_no_other_driver_store_or_module()
    {
        string assets = RepositoryRoot.Combine("src", Module, "obj", "project.assets.json");

        File.Exists(assets).Should().BeTrue($"src/{Module} has been restored to build this suite, so {assets} must exist; if the restore output moved, move this check with it");

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(assets));
        string[] libraries = [.. document.RootElement.GetProperty("libraries").EnumerateObject().Select(static x => x.Name.Split('/')[0])];

        // Not vacuous: the graph is the real one.
        libraries.Should().Contain(["FirebirdSql.Data.FirebirdClient", "DataStudio.Database.Core", "DataStudio.Database"]);
        libraries.Where(IsForbidden).Should().BeEmpty();
    }

    [Fact]
    public void The_built_assembly_references_no_other_driver_store_or_module()
    {
        string[] references = [.. typeof(FirebirdOptions).Assembly.GetReferencedAssemblies().Select(static x => x.Name!)];

        references.Should().Contain(["FirebirdSql.Data.FirebirdClient", "DataStudio.Database.Core", "DataStudio.Database"]);
        references.Where(IsForbidden).Should().BeEmpty();
    }

    [Fact]
    public void No_source_file_of_the_module_names_another_modules_database_or_store()
    {
        string[] files =
        [
            .. Directory.EnumerateFiles(RepositoryRoot.Combine("src", Module), "*.*", SearchOption.AllDirectories)
                .Where(static x => (x.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
                    && !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    && !x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
        ];

        files.Should().HaveCountGreaterThan(5, "scanning nothing would pass for the wrong reason");

        string[] offenders =
        [
            .. files
                .SelectMany(static x => NamedWords(File.ReadAllText(x)).Select(word => Path.GetRelativePath(RepositoryRoot.FullPath, x).Replace('\\', '/') + ": " + word))
                .Order(StringComparer.Ordinal),
        ];

        offenders.Should().BeEmpty(string.Join("; ", offenders));
    }

    [Theory]
    [InlineData("FirebirdSql.Data.FirebirdClient", false)]
    [InlineData("DataStudio", false)]
    [InlineData("DataStudio.Database.Core", false)]
    [InlineData("Npgsql", true)]
    [InlineData("Microsoft.Data.Sqlite.Core", true)]
    [InlineData("SQLitePCLRaw.core", true)]
    [InlineData("Weasel.Firebird", true)]
    [InlineData("DataStudio.Postgres.Diagnostics", true)]
    [InlineData("DataStudio.Sqlite", true)]
    public void The_name_test_finds_what_the_module_may_not_reference_and_nothing_else(string name, bool forbidden) =>
        IsForbidden(name).Should().Be(forbidden);

    [Theory]
    [InlineData("A database, a source, a tenant and a scope, and Firebird", "")]
    [InlineData("using Npgsql;", "Npgsql")]
    [InlineData("// as the SQLite module does", "Sqlite")]
    public void Another_modules_name_is_found_in_source_text(string text, string expected) =>
        NamedWords(text).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : [expected]);

    /// <summary>D58: one way to read. A type that names a connection, a command or a transaction of the provider's could read outside the read-only transaction.</summary>
    [Fact]
    public void Nothing_outside_the_builder_folder_names_a_connection_a_command_or_a_transaction_but_the_source_recognition()
    {
        string[] offenders =
        [
            .. typeof(FirebirdOptions).Assembly.GetTypes()
                .Where(static type => Outermost(type) != typeof(FirebirdSourceRegistry) && !InBuilderFolder(Outermost(type)))
                .SelectMany(NamedReadTypes)
                .Distinct()
                .Order(StringComparer.Ordinal),
        ];

        offenders.Should().BeEmpty(string.Join("; ", offenders));
    }

    /// <summary>Anti-vacuity: the scan sees them where they are meant to be, in a signature, in a body and in an async method's state machine.</summary>
    [Fact]
    public void The_scan_finds_the_provider_types_in_the_reader_and_in_the_source_recognition()
    {
        NamedIn(typeof(FirebirdReader)).Should().Contain([nameof(FbConnection), nameof(FbTransaction), nameof(FbCommand)]);
        NamedIn(typeof(FirebirdReadSession)).Should().Contain([nameof(FbConnection), nameof(FbTransaction), nameof(FbCommand)]);
        NamedIn(typeof(FirebirdSourceRegistry)).Should().Equal(nameof(FbConnection));
    }

    /// <summary>The code pages of old databases come from a provider that is asked by itself: registered, it would answer the whole application.</summary>
    [Fact]
    public void The_module_registers_no_provider_of_encodings()
    {
        using PEReader file = new(File.OpenRead(typeof(FirebirdOptions).Assembly.Location));
        MetadataReader metadata = file.GetMetadataReader();

        metadata.MemberReferences.Select(x => metadata.GetString(metadata.GetMemberReference(x).Name))
            .Should().Contain(nameof(Encoding.GetEncoding), "the scan sees what the module calls")
            .And.NotContain(nameof(Encoding.RegisterProvider));
    }

    private static bool InBuilderFolder(Type type) => type.Namespace == typeof(FirebirdReader).Namespace;

    private static Type Outermost(Type type) => type.DeclaringType is { } outer ? Outermost(outer) : type;

    /// <summary>The names of the provider's read types that <paramref name="type" /> or a type nested in it names.</summary>
    private static IEnumerable<string> NamedIn(Type type) =>
        typeof(FirebirdOptions).Assembly.GetTypes()
            .Where(x => Outermost(x) == type)
            .SelectMany(NamedReadTypes)
            .Select(static x => x[(x.LastIndexOf(' ') + 1)..])
            .Distinct();

    /// <summary>Each read type <paramref name="type" /> names, as <c>type names FbX</c>: in its base, its fields, its signatures, its locals and its method bodies.</summary>
    private static IEnumerable<string> NamedReadTypes(Type type)
    {
        IEnumerable<Type?> named = new[] { type.BaseType }
            .Concat(type.GetInterfaces())
            .Concat(type.GetFields(Declared).Select(static x => x.FieldType))
            .Concat(type.GetProperties(Declared).Select(static x => x.PropertyType));

        IEnumerable<MethodBase> methods = type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));

        foreach (MethodBase method in methods)
        {
            named = named.Concat(method.GetParameters().Select(static x => x.ParameterType));

            if (method is MethodInfo info)
            {
                named = named.Append(info.ReturnType);
            }

            if (method.GetMethodBody() is { } body)
            {
                named = named.Concat(body.LocalVariables.Select(static x => x.LocalType)).Concat(NamedInBody(method, body));
            }
        }

        return named.SelectMany(Expand)
            .Where(static x => ReadTypes.Contains(x))
            .Select(x => Outermost(type).Name + " names " + x.Name)
            .Distinct();
    }

    /// <summary>Every type the instructions of a body name, directly or as part of a member.</summary>
    private static IEnumerable<Type?> NamedInBody(MethodBase method, MethodBody body)
    {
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

                foreach (Type? part in Parts(member))
                {
                    yield return part;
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

    private static IEnumerable<Type?> Parts(MemberInfo member) => member switch
    {
        Type type => [type],
        MethodInfo method => new[] { method.DeclaringType, method.ReturnType }
            .Concat(method.GetParameters().Select(static x => x.ParameterType))
            .Concat(method.IsGenericMethod ? method.GetGenericArguments() : []),
        ConstructorInfo constructor => new[] { constructor.DeclaringType }.Concat(constructor.GetParameters().Select(static x => x.ParameterType)),
        FieldInfo field => [field.DeclaringType, field.FieldType],
        _ => [member.DeclaringType],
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

    private static IEnumerable<string> NamedWords(string text) =>
        ForbiddenWords.Where(word => Regex.IsMatch(text, Regex.Escape(word), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5)));

    private static IEnumerable<string> References(XDocument project, string kind) =>
        project.Descendants()
            .Where(x => x.Name.LocalName == kind)
            .Select(static x => (string?) x.Attribute("Include") ?? (string?) x.Attribute("Update") ?? string.Empty)
            .Select(x => kind == "ProjectReference" ? Path.GetFileNameWithoutExtension(x.Replace('\\', '/')) : x);
}
