using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;

using DataStudio.Marten.Tests.Conventions;

using Fisher;

namespace DataStudio.Fisher.Tests.Conventions;

/// <summary>
/// D54: the Fisher module never calls an API of Fisher, JasperFx or Weasel that provisions a file, creates or migrates a table, or registers a tenant - which every "preview" and every read of the store's own
/// diagnostics does first (MAP-P401 §2.1 and §2.2). A read path that reached one would write because somebody opened a page. The module reads its tables with its own statements, on the SQLite module's
/// read-only connection, and that is all it does until a gated write names its call here.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two layers, one list.</b> The <em>source</em> layer reads <c>src/DataStudio.Fisher</c> after comments and strings are blanked and matches a member access to a listed name, so it can mistake a studio method
/// of the same name; the <em>compiled</em> layer reads the IL of <c>DataStudio.Fisher.dll</c> and matches a call, a virtual call or a method group whose target is declared in Fisher, JasperFx or Weasel, so it
/// sees a lambda's body and never a studio method that shares a name. A method token it cannot resolve is a failure, not a skip. Both are held to <see cref="Allowed" />, which holds one pure read today (the store's
/// <c>IEventStore.Subject</c>, a uri built from its name); 4.4's writes add their own entries, each named with the capability that gates it.
/// </para>
/// <para>
/// <b>What is listed.</b> The names MAP-P401 marks as provisioning or registering - <c>DatabaseFor</c>, <c>ExistingDatabaseFor</c>, <c>RefreshAsync</c>, <c>Tenancy.Default</c> (a dynamic tenancy registers the
/// default tenant), <c>MasterTableTenantSource.AllAsync</c> (creates the registry file and writes its seed rows), <c>OpenConnectionAsync</c>, any session, <c>CreateMigrationAsync</c>,
/// <c>CreateAllMigrationsAsync</c>, <c>AssertDatabaseMatchesConfigurationAsync</c>, <c>PreviewHighWaterAdvanceAsync</c>, <c>AdvanceHighWaterMarkToLatestAsync</c>, <c>AllProjectionProgress</c>,
/// <c>BuildProjectionDaemonAsync</c> - and every member of <c>IDocumentStoreDiagnostics</c>, <c>IDocumentStoreDiagnosticsWriter</c>, <c>IEventStore</c> and the session interfaces. It is not proven complete;
/// <c>FisherReadsLeaveTheFileAloneTests</c> is what sees a read that provisions anything else.
/// </para>
/// </remarks>
public partial class FisherStorageEnsuringCallTests
{
    /// <summary>The members that provision, create, migrate or register, by a name the studio does not share.</summary>
    private static readonly string[] Members =
    [
        "DatabaseFor", "ExistingDatabaseFor", "RefreshAsync", "RefreshTenantsAsync", "OpenConnectionAsync", "EnsureMigratedAsync",
        "CreateMigrationAsync", "CreateAllMigrationsAsync", "AssertDatabaseMatchesConfigurationAsync", "ApplyAllConfiguredChangesToDatabaseAsync",
        "PreviewHighWaterAdvanceAsync", "AdvanceHighWaterMarkToLatestAsync", "AllProjectionProgress",
        "BuildProjectionDaemonAsync", "BuildProjectionDaemonsAsync",
        "QuerySession", "LightweightSession", "OpenSession", "OpenReadOnlyEventStore",
        "DocumentTypesAsync", "QueryDocumentsAsync", "LoadDocumentJsonAsync", "SaveDocumentJsonAsync", "DeleteDocumentAsync", "UndeleteDocumentAsync", "PreviewDocumentJsonAsync",
        "GetRecentStreamsAsync", "ReadStreamAsync", "GetStreamMetadataAsync", "EnsureDocumentTableAsync", "EnsureEventStorageAsync",
    ];

    /// <summary>The interfaces of which every member is listed.</summary>
    private static readonly string[] Types =
    [
        "IDocumentStoreDiagnostics", "IDocumentStoreDiagnosticsWriter", "IEventStore", "IQuerySession", "IDocumentSession", "IDocumentOperations", "ISessionFactory",
    ];

    /// <summary>Calls the module may make today, by type and member, each with the capability that gates it and why. Empty: the module only reads.</summary>
    private static readonly (string Type, string Member, string Needs)[] Allowed =
    [
        // A pure read, listed because the scan bans every IEventStore member: at rc.4 IEventStore.Subject is
        // StoreSubject.For(Options.StoreName) (DocumentStore.EventStore.cs:68), a uri built from the store's name.
        ("DataStudio.Fisher.Services.FisherStoreRegistry", "get_Subject",
            "nothing: a uri built from the store's name, to match a store to its IEventStore; it opens no connection and registers nothing"),
    ];

    private static readonly Regex SourceCall = new(
        @"\.\s*(?:" + string.Join("|", Members) + @")\s*(?:<[^>;]*>)?\s*\(|\bTenancy\s*\.\s*Default\b|\bMasterTableTenantSource\b[^;]*\.\s*AllAsync\s*\(",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromSeconds(5));

    [Fact]
    public void No_source_file_of_the_module_calls_an_api_that_provisions()
    {
        string[] files = SourceFiles();
        files.Should().NotBeEmpty();

        string[] offenders =
        [
            .. files.Where(static x => SourceCall.IsMatch(Strip(File.ReadAllText(x))))
                .Select(static x => Path.GetRelativePath(RepositoryRoot.Combine("src"), x).Replace('\\', '/')),
        ];

        offenders.Where(x => !Allowed.Any(a => x.Contains(a.Type, StringComparison.Ordinal))).Should().BeEmpty("a read never provisions: a gated write names its call in Allowed");
    }

    [Fact]
    public void No_method_of_the_compiled_module_calls_an_api_that_provisions()
    {
        IlScan.Result scan = IlScan.Scan(typeof(FisherOptions).Assembly, Provisions);

        scan.Unresolved.Should().BeEmpty("a call the scan cannot judge is a failure, never a skip");
        scan.Calls.Keys.Where(x => !Allowed.Any(a => a.Type == x.Type && a.Member == x.Member)).Should().BeEmpty();
        Allowed.Should().OnlyContain(static x => !string.IsNullOrWhiteSpace(x.Needs), "every allowed call says what gates it");
    }

    [Fact]
    public void The_compiled_scan_sees_each_way_of_calling_one()
    {
        IlScan.Result scan = IlScan.Scan(typeof(FisherStorageEnsuringCallTests).Assembly, Provisions);
        string[] found = [.. scan.Calls.Where(static x => x.Key.Type == typeof(FisherStorageEnsuringCallTests).FullName).Select(static x => x.Key.Member).Distinct().Order(StringComparer.Ordinal)];

        found.Should().Contain(
            ["CreateMigrationAsync", "DatabaseFor", "DocumentTypesAsync", "GetRecentStreamsAsync", "LightweightSession", "QuerySession", "get_Default"],
            "the scan reads a direct call, an interface member, a property, a lambda's body and a method group");
        scan.Calls.Values.SelectMany(static x => x).Should().NotContain(nameof(Probe.Harmless), "a studio method that shares a name is not a Fisher call");
    }

    [Theory]
    [InlineData("var x = store.Tenancy.DatabaseFor(\"t\");", true)]
    [InlineData("await store.Advanced.CreateMigrationAsync();", true)]
    [InlineData("var d = tenancy.Default;", false)]
    [InlineData("var d = store.Tenancy.Default;", true)]
    [InlineData("// store.Tenancy.DatabaseFor(\"t\")", false)]
    [InlineData("var s = \"store.QuerySession()\";", false)]
    [InlineData("var s = store.QuerySession();", true)]
    [InlineData("var s = new MasterTableTenantSource(x).AllAsync();", true)]
    [InlineData("var s = directory.AllAsync();", false)]
    public void The_source_scan_sees_a_call_and_not_a_comment_or_a_string(string code, bool matches)
    {
        SourceCall.IsMatch(Strip(code)).Should().Be(matches);
    }

    // ---- the scans ----

    private static bool Provisions(MethodBase target)
    {
        Type? owner = target.DeclaringType;
        string assembly = owner?.Assembly.GetName().Name ?? string.Empty;

        if (owner is null || !(assembly == "Fisher" || assembly.StartsWith("Fisher.", StringComparison.Ordinal) || assembly.StartsWith("JasperFx", StringComparison.Ordinal) || assembly.StartsWith("Weasel", StringComparison.Ordinal)))
        {
            return false;
        }

        return Members.Contains(target.Name, StringComparer.Ordinal)
            || Types.Contains(owner.Name.Split('`')[0], StringComparer.Ordinal)
            || (target.Name == "get_Default" && owner.Name.Contains("Tenancy", StringComparison.Ordinal))
            || (target.Name == "AllAsync" && owner.Name.Contains("MasterTable", StringComparison.Ordinal));
    }

    private static string[] SourceFiles() =>
    [
        .. Directory.EnumerateFiles(RepositoryRoot.Combine("src", "DataStudio.Fisher"), "*.*", SearchOption.AllDirectories)
            .Where(static x => (x.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
                && !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
    ];

    /// <summary>The code with its comments, string literals and character literals blanked, so a name in a sentence is not a call.</summary>
    private static string Strip(string source)
    {
        System.Text.StringBuilder result = new(source.Length);
        int i = 0;

        while (i < source.Length)
        {
            char c = source[i];

            if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
            {
                while (i < source.Length && source[i] != '\n')
                {
                    i++;
                }
            }
            else if (c == '/' && i + 1 < source.Length && source[i + 1] == '*')
            {
                int end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? source.Length : end + 2;
            }
            else if (c == '"' && i + 2 < source.Length && source[i + 1] == '"' && source[i + 2] == '"')
            {
                int end = source.IndexOf("\"\"\"", i + 3, StringComparison.Ordinal);
                i = end < 0 ? source.Length : end + 3;
                result.Append("\"\"");
            }
            else if (c == '"')
            {
                bool verbatim = i > 0 && source[i - 1] == '@' || (i > 1 && source[i - 1] == '$' && source[i - 2] == '@') || (i > 1 && source[i - 1] == '@' && source[i - 2] == '$');
                i++;

                while (i < source.Length)
                {
                    if (!verbatim && source[i] == '\\')
                    {
                        i += 2;
                    }
                    else if (verbatim && source[i] == '"' && i + 1 < source.Length && source[i + 1] == '"')
                    {
                        i += 2;
                    }
                    else if (source[i] == '"')
                    {
                        i++;
                        break;
                    }
                    else
                    {
                        i++;
                    }
                }

                result.Append("\"\"");
            }
            else if (c == '\'' && i + 2 < source.Length)
            {
                int end = source.IndexOf('\'', i + (source[i + 1] == '\\' ? 3 : 2));
                i = end < 0 ? i + 1 : end + 1;
                result.Append("' '");
            }
            else
            {
                result.Append(c);
                i++;
            }
        }

        return result.ToString();
    }

    /// <summary>Calls into Fisher, JasperFx and Weasel that provision, written the ways a studio could write them; never run.</summary>
    private static class Probe
    {
        public static global::Fisher.Storage.FisherDatabase Direct(IDocumentStore store) => store.Tenancy.DatabaseFor("tenant");

        public static Task<Weasel.Core.SchemaMigration> Interface(IDocumentStore store) => store.Advanced.CreateMigrationAsync();

        public static global::Fisher.Storage.FisherDatabase Property(global::Fisher.Storage.ITenancy tenancy) => tenancy.Default;

        public static IQuerySession Session(IDocumentStore store) => store.QuerySession();

        public static IDocumentSession Writing(DocumentStore store) => store.LightweightSession();

        public static Func<CancellationToken, Task<IReadOnlyList<JasperFx.Documents.DocumentTypeRef>>> MethodGroup(JasperFx.Documents.IDocumentStoreDiagnostics diagnostics) =>
            diagnostics.DocumentTypesAsync;

        public static Func<Task> Lambda(JasperFx.Documents.IDocumentStoreDiagnostics diagnostics) => () => diagnostics.DocumentTypesAsync(default);

        public static Task<IReadOnlyList<JasperFx.Descriptors.StreamSummary>> Explorer(JasperFx.Events.IEventStore store) => store.GetRecentStreamsAsync(default!, default);

        public static int Harmless(Namesake namesake) => namesake.DatabaseFor("x");
    }

    private sealed class Namesake
    {
        private readonly int offset = 1;

        public int DatabaseFor(string name) => name.Length + offset;
    }

    /// <summary>Reads method bodies for calls whose target a predicate counts.</summary>
    private static class IlScan
    {
        private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private static readonly Dictionary<short, OpCode> ByValue = typeof(OpCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(static field => (OpCode) field.GetValue(null)!)
            .GroupBy(static code => code.Value)
            .ToDictionary(static group => group.Key, static group => group.First());

        public static Result Scan(Assembly assembly, Func<MethodBase, bool> counts)
        {
            Dictionary<(string Type, string Member), List<string>> calls = [];
            List<string> unresolved = [];

            foreach (Type type in assembly.GetTypes())
            {
                foreach (MethodBase method in type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
                {
                    if (method.GetMethodBody()?.GetILAsByteArray() is not { } il)
                    {
                        continue;
                    }

                    foreach (MethodBase target in Targets(method, il, unresolved).Where(counts))
                    {
                        (string Type, string Member) key = (Outermost(type).FullName!, target.Name);

                        if (!calls.TryGetValue(key, out List<string>? sources))
                        {
                            calls[key] = sources = [];
                        }

                        sources.Add(method.Name);
                    }
                }
            }

            return new Result(calls, unresolved);
        }

        private static IEnumerable<MethodBase> Targets(MethodBase method, byte[] il, List<string> unresolved)
        {
            int position = 0;

            while (position < il.Length)
            {
                short value = il[position] == 0xFE && position + 1 < il.Length ? unchecked((short) (0xFE00 | il[++position])) : il[position];
                position++;

                OpCode code = ByValue[value];

                if (code == OpCodes.Call || code == OpCodes.Callvirt || code == OpCodes.Ldftn || code == OpCodes.Ldvirtftn || code == OpCodes.Newobj)
                {
                    int token = BitConverter.ToInt32(il, position);

                    if (Resolve(method, token) is { } target)
                    {
                        yield return target;
                    }
                    else
                    {
                        unresolved.Add($"{method.DeclaringType?.FullName}.{method.Name}: {code.Name} 0x{token:x8}");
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

        private static MethodBase? Resolve(MethodBase method, int token)
        {
            try
            {
                return method.Module.ResolveMethod(
                    token,
                    method.DeclaringType is { IsGenericType: true } owner ? owner.GetGenericArguments() : null,
                    method.IsGenericMethod ? method.GetGenericArguments() : null);
            }
            catch (ArgumentException)
            {
                return null;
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

        public sealed record Result(Dictionary<(string Type, string Member), List<string>> Calls, List<string> Unresolved);
    }
}
