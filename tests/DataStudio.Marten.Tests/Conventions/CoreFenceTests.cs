using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The fence between the shared studio and the Marten module, after the move: no C# or Razor file under
/// <c>src/DataStudio.Postgres/</c> names a Marten, JasperFx or Weasel type or namespace, a <c>DataStudio.Marten</c> namespace, or
/// any type, component or global alias the Marten module declares - in code, in a <c>cref</c>, in Razor markup text or in an
/// attribute value.
/// </summary>
/// <remarks>
/// <para>
/// <b>What changed with the move, and what did not.</b> Before PS-2 both halves compiled into one assembly, and this fence
/// read the files a manifest said were bound for the shared one. Since PS-2 the shared studio is <c>DataStudio.Postgres.dll</c>,
/// which references neither Marten nor the Marten module, so the whole of <c>src/DataStudio.Postgres/</c> is the boundary and no
/// manifest is needed for scope: every file under it is fenced, a file added there tomorrow included. A lean in code no
/// longer compiles, and <c>PostgresFenceTests</c> (in DataStudio.Postgres.Tests since PS-3a) holds the assembly and
/// package half of that. What the
/// compiler cannot see is text it does not bind: Razor markup text - <c>&lt;code&gt;MartenOptions.ReadOnly&lt;/code&gt;</c>
/// builds with 0 warnings, and would tell a host of the shared studio to set an option it does not have - and an
/// attribute value Razor takes as a literal. Those are the residual this fence exists for; the rest it keeps because it
/// costs nothing and fails by name where the compiler would fail by error number.
/// </para>
/// <para>
/// <b>How each file is read.</b> As code, with comments and strings blanked by <see cref="SourceScanner" />, for a
/// <c>using</c> of a Marten-family or <c>DataStudio.Marten</c> namespace, a qualified name in one, and any identifier from the
/// stay-behind list; as documentation, for every <c>cref</c>; and, for a Razor file, its markup text (an
/// <c>@Expression</c> sits in it, and a prose word that collides with a Marten module type name fails loudly and is
/// reworded) and every tag's attribute values (<c>href="@Links.To(…)"</c>, <c>Capability="@nameof(…)"</c>, a component
/// parameter's bare C#), which the string pass would have blanked. Comments and C# string literals are prose and never
/// fail it. An import that brings a namespace into every file at once - a <c>global using</c>, a csproj
/// <c>&lt;Using&gt;</c>, an <c>_Imports.razor</c> line - is refused on its own
/// (<see cref="No_import_brings_a_Marten_family_namespace_into_every_shared_file" />), since no per-file scan would see it.
/// </para>
/// <para>
/// <b>The stay-behind list</b> is every top-level type and Razor component declared in a file under
/// <c>src/DataStudio.Marten/</c>, and every <c>global using</c> alias such a file declares (<c>MartenTable</c>), less any name a
/// file under <c>src/DataStudio.Postgres/</c> declares too (<see cref="StayBehindNames" />). It is derived, not curated. A type
/// or an alias is matched wherever its name appears; a component only where it is named as one - a tag, <c>typeof</c>,
/// <c>nameof</c>, <c>@inherits</c> - because <c>Schema</c> is as good a property name as a page name.
/// </para>
/// <para>
/// <b>Not on it, and not fenced here:</b> C# string literals. Several shared services still name
/// <c>MartenOptions.*</c> in refusal and log text; routing those through the settings is the Postgres module's own
/// packet's work, and a string pass here would fail on every one of them at once.
/// </para>
/// </remarks>
public class CoreFenceTests
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// A line's own indentation: whitespace that is not a line break. Every pattern here that begins at a line begins with this and never
    /// with <c>\s*</c>, which also takes the blank lines that follow and walks the whole run of them again from each of its lines.
    /// </summary>
    /// <remarks>
    /// The scanner blanks a string or a comment to spaces and keeps its line breaks, so a SQL builder's raw string is hundreds of blank
    /// lines. With <c>^\s*</c> the largest file took 0.4 s by itself, and on a busy machine it passed <see cref="RegexTimeout" /> and the
    /// fence failed with a timeout that named no file (task g52t).
    /// <see cref="A_pattern_that_begins_at_a_line_reads_a_long_run_of_blank_lines_in_time" /> holds it.
    /// </remarks>
    private const string Indent = @"^[^\S\n]*";

    /// <summary>The shared studio's root, repository-relative: every file under it is fenced.</summary>
    private const string SharedRoot = "src/DataStudio.Postgres/";

    /// <summary>The engine's folder: the shared studio's, since the 0.11 split, in an assembly of its own - inside the same fence.</summary>
    private const string DiagnosticsRoot = "src/DataStudio.Postgres.Diagnostics/";

    /// <summary>The shell's folder (v2 step 3): an assembly of its own since then, and inside the same fence - it names no Marten, as nothing beneath the modules does.</summary>
    private const string ShellRoot = "src/DataStudio/";

    /// <summary>The database core's folder, which the engine is built on (no ASP.NET Core, no driver): inside the same fence, since the scope, the source seam and the log values moved there.</summary>
    private const string DatabaseCoreRoot = "src/DataStudio.Database.Core/";

    /// <summary>The database kit's folder (3.0): the pages and services every database module shares, in an assembly of its own and inside the same fence.</summary>
    private const string DatabaseKitRoot = "src/DataStudio.Database/";

    private static readonly string[] SharedRoots = [SharedRoot, DiagnosticsRoot, DatabaseCoreRoot, DatabaseKitRoot, ShellRoot];

    /// <summary>Whether a repository-relative path is a file of the shared studio: the UI's, the shell's or the engine's.</summary>
    private static bool IsShared(string file) => SharedRoots.Any(root => file.StartsWith(root, StringComparison.Ordinal));

    /// <summary>The path below whichever shared root <paramref name="file" /> is under.</summary>
    private static string BelowShared(string file) => file[SharedRoots.First(root => file.StartsWith(root, StringComparison.Ordinal)).Length..];

    /// <summary>The Marten module's root, repository-relative: the stay-behind list is what its files declare.</summary>
    private const string MartenRoot = "src/DataStudio.Marten/";

    /// <summary>The namespaces a shared file may not name: Marten's family, and the Marten module's own.</summary>
    private static readonly string[] Foreign = ["DataStudio.Marten", "Marten", "JasperFx", "Weasel"];

    /// <summary>
    /// <c>using Marten;</c>, <c>using static JasperFx.X;</c>, <c>using A = Weasel.B;</c>, <c>@using Marten.Storage</c>,
    /// <c>using DataStudio.Marten.Services;</c>.
    /// </summary>
    private static readonly Regex ForeignUsing = new(
        Indent + @"@?(?:global\s+)?using\s+(?:static\s+)?(?:\w+\s*=\s*)?(?:global::)?(?:DataStudio\.Marten|Marten|JasperFx|Weasel)\b",
        RegexOptions.Multiline | RegexOptions.CultureInvariant,
        RegexTimeout);

    /// <summary>A qualified name: <c>Marten.Storage.IMartenDatabase</c>, <c>global::JasperFx.Descriptors</c>, <c>DataStudio.Marten.Services.X</c>.</summary>
    private static readonly Regex ForeignQualifiedName = new(
        @"(?<![\w.])(?:global::)?(?:DataStudio\.Marten|Marten|JasperFx|Weasel)\.[A-Za-z_][\w.]*",
        RegexOptions.CultureInvariant,
        RegexTimeout);

    /// <summary>An identifier - after <c>@</c> too, which is how Razor names one in markup (<c>@MartenStoreRegistry.X</c>).</summary>
    private static readonly Regex Identifier = new(@"(?<!\w)[A-Za-z_][A-Za-z0-9_]*", RegexOptions.CultureInvariant, RegexTimeout);

    /// <summary>
    /// One markup tag, attributes and all, with quoted values paired so a <c>&gt;</c> inside one does not end the tag.
    /// </summary>
    private static readonly Regex Tag = new(
        @"<[A-Za-z][\w.:-]*(?:[^<>""]|""[^""]*"")*/?>",
        RegexOptions.CultureInvariant,
        RegexTimeout);

    /// <summary>A Razor comment, a C# block comment, or a whole line that is a C# line comment.</summary>
    private static readonly Regex RazorProse = new(
        @"@\*[\s\S]*?\*@|/\*[\s\S]*?\*/|^[ \t]*//[^\n]*",
        RegexOptions.Multiline | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex Cref = new(@"cref\s*=\s*""(?<value>[^""]*)""", RegexOptions.CultureInvariant, RegexTimeout);

    private static readonly Regex TypeDeclaration = new(
        @"\b(?:class|struct|interface|enum|record(?:\s+(?:class|struct))?)\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)",
        RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex NamespaceDeclaration = new(
        Indent + @"@?namespace\s+(?<name>[\w.]+)\s*(?:[;{]|$)",
        RegexOptions.Multiline | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex RazorNamespace = new(Indent + @"@namespace\s", RegexOptions.Multiline | RegexOptions.CultureInvariant, RegexTimeout);

    private static readonly Lazy<StayBehindNames> StayBehind = new(CollectStayBehind);

    /// <summary>
    /// The names only the Marten module declares: the types of its <c>.cs</c> files, matched wherever they appear, and its
    /// Razor components, matched only where a component is named as one - a tag, <c>typeof</c>, <c>nameof</c>,
    /// <c>@inherits</c> - because a component's class is its file name, and <c>Schema</c> or <c>Overview</c> is as good
    /// a property name in shared code as it is a page name in the Marten module's.
    /// </summary>
    /// <param name="Types">Types and global aliases declared in the Marten module's <c>.cs</c> files.</param>
    /// <param name="Components">Components declared by the Marten module's <c>.razor</c> files.</param>
    internal sealed record StayBehindNames(IReadOnlySet<string> Types, IReadOnlySet<string> Components)
    {
        /// <summary>Every name, either kind.</summary>
        public IReadOnlySet<string> All { get; } = Types.Union(Components).ToHashSet(StringComparer.Ordinal);

        /// <summary>A set of type names alone, for the theory.</summary>
        public static StayBehindNames OfTypes(params string[] types) =>
            new(types.ToHashSet(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal) { "Overview", "Schema" });
    }

    /// <summary>Every C# and Razor file of the shared studio, repository-relative, build output excluded.</summary>
    private static string[] SharedFiles() =>
        [.. SourceScanner.ShippedSourceFiles().Select(SourceScanner.Relative).Where(static x => IsShared(x)).Order(StringComparer.Ordinal)];

    /// <summary>
    /// The one fence: every C# and Razor file under <c>src/DataStudio.Postgres/</c> names no Marten-family type or namespace,
    /// no Marten module namespace, and nothing the Marten module declares.
    /// </summary>
    [Fact]
    public void Every_file_of_the_shared_studio_names_nothing_Marten_keeps()
    {
        string[] files = SharedFiles();
        files.Should().HaveCountGreaterThan(250, "the shared studio is some 265 files, so a fence over a fraction of it passes for the wrong reason");
        files.Should().Contain(static x => x.EndsWith(".razor", StringComparison.Ordinal), "the markup is the residual this fence is for")
            .And.Contain(static x => x.EndsWith(".cs", StringComparison.Ordinal));

        StayBehindNames stayBehind = StayBehind.Value;
        stayBehind.Types.Should().NotBeEmpty("a fence against nothing passes for the wrong reason");

        List<string> problems = [];

        foreach (string file in files)
        {
            string source = File.ReadAllText(RepositoryRoot.Combine(file.Split('/')));

            SourceScanner.StripCommentsAndStrings(source, out bool unterminated);
            if (unterminated)
            {
                problems.Add(file + ": the scanner could not follow the file to its end");
            }

            bool razor = file.EndsWith(".razor", StringComparison.OrdinalIgnoreCase);

            try
            {
                foreach (string lean in Leans(source, stayBehind, razor))
                {
                    problems.Add(file + ": " + lean);
                }
            }
            catch (RegexMatchTimeoutException timeout)
            {
                throw TimedOut(file, timeout);
            }
        }

        problems.Should().BeEmpty(
            "a file of the shared studio names no Marten, JasperFx or Weasel type, no Marten module namespace and nothing "
            + "the Marten module declares - in code, a cref, markup text or an attribute value:"
            + Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    /// <summary>
    /// Each studio declares namespaces under its own root and nowhere else: every C# file of the shared studio declares,
    /// file-scoped, exactly the namespace its folder gives under <c>DataStudio.Postgres</c>, no Razor file there overrides its
    /// folder's with <c>@namespace</c>, and no Marten module file declares a namespace under <c>DataStudio.Postgres</c>. So every
    /// shared type is a <c>DataStudio.Postgres.*</c> type, which is what its log category, its public name and the "no type on
    /// both sides" rule below are read from.
    /// </summary>
    [Fact]
    public void Each_studio_declares_namespaces_under_its_own_root_and_the_shared_one_by_its_folders()
    {
        List<string> problems = [];
        int sharedFiles = 0;
        int martenFiles = 0;

        foreach (string file in SourceScanner.ShippedSourceFiles().Select(SourceScanner.Relative))
        {
            string code = SourceScanner.StripCommentsAndStrings(File.ReadAllText(RepositoryRoot.Combine(file.Split('/'))));
            string[] declared = [.. NamespaceDeclaration.Matches(code).Select(static x => x.Groups["name"].Value)];

            if (IsShared(file))
            {
                sharedFiles++;

                if (file.EndsWith(".razor", StringComparison.Ordinal))
                {
                    // The shell's folders give their components a namespace of their own (DataStudio.*) with an @namespace in the folder's
                    // _Imports.razor, and nowhere else: a component of any other folder never says one.
                    if (RazorNamespace.IsMatch(code) && !(IsShell(file) && file.EndsWith("/_Imports.razor", StringComparison.Ordinal)
                        && RazorNamespaceName.Match(code).Groups["name"].Value == SharedNamespace(file)))
                    {
                        problems.Add(file + ": @namespace overrides the folder's namespace");
                    }
                }
                else if (declared is not [{ } only] || (only != SharedNamespace(file) && !IsBuilderCall(file, only)))
                {
                    problems.Add(file + ": declares [" + string.Join(", ", declared) + "], not " + SharedNamespace(file));
                }
            }
            else if (file.StartsWith(MartenRoot, StringComparison.Ordinal))
            {
                martenFiles++;

                problems.AddRange(declared
                    .Where(static x => x == "DataStudio.Postgres" || x.StartsWith("DataStudio.Postgres.", StringComparison.Ordinal))
                    .Select(x => file + ": DataStudio.Marten declares " + x + ", the shared studio's namespace"));
            }
        }

        sharedFiles.Should().BeGreaterThan(250, "every file of the shared studio is read");
        martenFiles.Should().BeGreaterThan(100, "every file of the Marten module is read");
        problems.Should().BeEmpty(string.Join(Environment.NewLine, problems));
    }

    /// <summary>
    /// The one kind of file whose namespace is not its folder's (v2 step 4): a module's <c>Add…()</c> extension on the shell's builder, declared in the
    /// shell's own namespace <c>DataStudio</c> so that one <c>using DataStudio;</c> lights up every installed module.
    /// </summary>
    private static bool IsBuilderCall(string file, string declared) =>
        declared == "DataStudio" && file.EndsWith("DataStudioBuilderExtensions.cs", StringComparison.Ordinal);

    /// <summary>
    /// The namespace a file's folder gives under <paramref name="root" /> - except the diagnostics read model's folder, whose
    /// public types live in the root namespace beside the registration types (API design API8, D31): a host writes
    /// <c>using DataStudio.Postgres;</c> and nothing more.
    /// </summary>
    private static string FolderNamespace(string root, string pathBelowRoot)
    {
        int slash = pathBelowRoot.LastIndexOf('/');

        if (slash >= 0 && string.Equals(pathBelowRoot[..slash], PublicReadModelFolder, StringComparison.Ordinal))
        {
            return root;
        }

        return slash < 0 ? root : root + "." + pathBelowRoot[..slash].Replace('/', '.');
    }

    /// <summary>The root namespace of the shell (A3): <c>src/DataStudio/</c> declares <c>DataStudio.*</c> by its folders, as the rest of the shared studio declares <c>DataStudio.Postgres.*</c>.</summary>
    private const string ShellRootNamespace = "DataStudio";

    private const string ShellFolder = ShellRoot;

    private static bool IsShell(string file) => file.StartsWith(ShellFolder, StringComparison.Ordinal);

    /// <summary>The namespace a file of the shared studio declares by its folder: <c>DataStudio.*</c> below <c>Shell/</c>, <c>DataStudio.Database.*</c> below the database core and the database kit, <c>DataStudio.Postgres.*</c> elsewhere.</summary>
    private static string SharedNamespace(string file) =>
        IsShell(file) ? FolderNamespace(ShellRootNamespace, file[ShellFolder.Length..])
        : file.StartsWith(DatabaseCoreRoot, StringComparison.Ordinal) ? FolderNamespace("DataStudio.Database", file[DatabaseCoreRoot.Length..])
        : file.StartsWith(DatabaseKitRoot, StringComparison.Ordinal) ? FolderNamespace("DataStudio.Database", file[DatabaseKitRoot.Length..])
        : FolderNamespace("DataStudio.Postgres", BelowShared(file));

    private static readonly Regex RazorNamespaceName = new(Indent + @"@namespace\s+(?<name>[\w.]+)", RegexOptions.Multiline | RegexOptions.CultureInvariant, RegexTimeout);

    /// <summary>The one folder below the shared studio's root whose files declare the root namespace: the public read model.</summary>
    private const string PublicReadModelFolder = "Diagnostics";

    /// <summary>
    /// No type is declared on both sides at the same place in the namespace tree - <c>DataStudio.Marten.X.T</c> beside
    /// <c>DataStudio.Postgres.X.T</c>. That is the shape a partial class split across the move leaves behind: the part that
    /// stayed compiles as a second type of the same name, and every file that imports both namespaces (the Marten module's
    /// <c>_Imports.razor</c> imports both halves of every split folder) sees an ambiguity the compiler reports only where
    /// the name is used. The stay-behind list cannot see it, because a name both sides declare is left off that list on
    /// purpose (<see cref="CollectStayBehind" />).
    /// </summary>
    [Fact]
    public void No_type_is_declared_on_both_sides_of_the_move()
    {
        List<(string File, string Code, bool Shared)> files = [];

        foreach (string path in SourceScanner.ShippedSourceFiles())
        {
            string file = SourceScanner.Relative(path);
            bool shared = IsShared(file);

            if (!shared && !file.StartsWith(MartenRoot, StringComparison.Ordinal))
            {
                continue;
            }

            // A component is a class named for its file in its folder's namespace (neither side overrides it with
            // @namespace - the rule above holds the shared side), so it is read as that declaration.
            string code = file.EndsWith(".razor", StringComparison.Ordinal)
                ? "namespace " + (shared ? SharedNamespace(file) : FolderNamespace("DataStudio.Marten", file[MartenRoot.Length..]))
                    + ";\ninternal partial class " + Path.GetFileNameWithoutExtension(file) + " { }"
                : SourceScanner.StripCommentsAndStrings(File.ReadAllText(path));

            files.Add((file, code, shared));
        }

        files.Should().Contain(static x => x.Shared).And.Contain(static x => !x.Shared);
        files.Should().Contain(static x => x.File.EndsWith(".razor", StringComparison.Ordinal) && x.Shared)
            .And.Contain(static x => x.File.EndsWith(".razor", StringComparison.Ordinal) && !x.Shared, "components are compared too");

        SplitDeclarations(files).Should().BeEmpty("a partial type does not survive being split between two assemblies");
    }

    /// <summary>The split-declaration rule, on synthetic files: a partial split across the line is found; a namesake elsewhere in the tree is not.</summary>
    [Theory]
    [InlineData("namespace DataStudio.Postgres.A;\ninternal sealed partial class Counter { }", "namespace DataStudio.Marten.A;\ninternal sealed partial class Counter { }", "A.Counter")]
    [InlineData("namespace DataStudio.Postgres;\ninternal sealed class Counter { }", "namespace DataStudio.Marten;\ninternal sealed class Counter { }", "Counter")]
    [InlineData("namespace DataStudio.Postgres.A;\ninternal sealed record ReferencedBy(int X);", "namespace DataStudio.Marten.B;\ninternal sealed class ReferencedBy { }", "")]
    [InlineData("namespace DataStudio.Postgres.A;\ninternal sealed class Counter { }", "namespace DataStudio.Marten.A;\ninternal static class CounterExtensions { }", "")]
    public void A_type_split_across_the_move_is_found(string shared, string stays, string expected)
    {
        SplitDeclarations([("shared.cs", shared, true), ("stays.cs", stays, false)]).Should().Equal(
            expected.Length == 0 ? Array.Empty<string>() : new[] { expected });
    }

    /// <summary>
    /// Every type name declared in a shared file and in one that stays at the same namespace below each studio's root.
    /// </summary>
    private static List<string> SplitDeclarations(IEnumerable<(string File, string Code, bool Shared)> files)
    {
        HashSet<string> shared = new(StringComparer.Ordinal);
        HashSet<string> stays = new(StringComparer.Ordinal);

        foreach ((string _, string code, bool isShared) in files)
        {
            string ns = NamespaceDeclaration.Match(code) is { Success: true } m ? m.Groups["name"].Value : string.Empty;
            string below = BelowRoot(ns, isShared ? "DataStudio.Postgres" : "DataStudio.Marten");

            foreach (string name in TopLevelTypes(code))
            {
                (isShared ? shared : stays).Add(below.Length == 0 ? name : below + "." + name);
            }
        }

        return [.. shared.Intersect(stays).Order(StringComparer.Ordinal)];
    }

    /// <summary><paramref name="ns" /> without its studio's root: <c>DataStudio.Marten.Services.Health</c> is <c>Services.Health</c>.</summary>
    private static string BelowRoot(string ns, string root) =>
        ns == root ? string.Empty
        : ns.StartsWith(root + ".", StringComparison.Ordinal) ? ns[(root.Length + 1)..]
        : "(" + ns + ")";

    /// <summary>
    /// No type the shared studio declares is named for the Marten module. The move renamed the five shared types that were
    /// (design Appendix D) - the endpoint guard, marker and tracker, the convention builder and the health check - and a
    /// <c>MartenStudio*</c> name (the 1.x product's) in <c>DataStudio.Postgres.dll</c> would be one a host of the shared studio meets in a stack
    /// trace and a log category. Types about Marten's own objects (<c>StoreDeclaredObject</c>) are a seam's vocabulary and
    /// keep their names.
    /// </summary>
    [Fact]
    public void No_type_the_shared_studio_declares_is_named_for_Marten()
    {
        Dictionary<string, List<string>> declaredIn = new(StringComparer.Ordinal);

        foreach (string file in SourceScanner.ShippedSourceFiles())
        {
            string relative = SourceScanner.Relative(file);
            IEnumerable<string> names = relative.EndsWith(".razor", StringComparison.Ordinal)
                ? [Path.GetFileNameWithoutExtension(file)]
                : TopLevelTypes(SourceScanner.StripCommentsAndStrings(File.ReadAllText(file)));

            foreach (string name in names)
            {
                (declaredIn.TryGetValue(name, out List<string>? where) ? where : declaredIn[name] = []).Add(relative);
            }
        }

        string[] named =
        [
            .. declaredIn
                .Where(static x => x.Key.StartsWith("MartenStudio", StringComparison.Ordinal))
                .SelectMany(static x => x.Value.Where(static f => IsShared(f)).Select(f => f + ": " + x.Key)),
        ];

        named.Should().BeEmpty("the shared studio's types take neutral names: " + string.Join(", ", named));

        // Not vacuous: the five renamed types are the shared studio's, and only its.
        foreach (string renamed in new[] { "StudioEndpointAuthorizationGuard", "StudioEndpointMarker", "StudioMappedEndpoints", "StudioConventionBuilder", "StudioHealthCheck" })
        {
            declaredIn.Should().ContainKey(renamed);
            declaredIn[renamed].Should().ContainSingle().Which.Should().Match<string>(static x => IsShared(x), "{0} moved and was renamed with its file", renamed);
        }

        // Since v2 no type of any module carries the product's old name either (the last one's runtime is MartenHealthRuntime): the
        // rule reads the Marten module's own types, so it is not vacuous, and none of them is named for the Marten module.
        declaredIn.Should().ContainKey("MartenHealthRuntime", "the Marten module's own types are read, or the rule reads nothing");
        declaredIn.Keys.Should().NotContain(static x => x.StartsWith("MartenStudio", StringComparison.Ordinal), "the product is Data Studio and the module is Marten");
    }

    /// <summary>
    /// The collector's own anti-vacuity check: the types the Marten module keeps are on the list, and the shared ones are not.
    /// </summary>
    [Fact]
    public void The_stay_behind_list_holds_Marten_types_and_none_of_the_shared_ones()
    {
        StayBehindNames stayBehind = StayBehind.Value;

        stayBehind.Types.Should().Contain(
            ["MartenOptions", "MartenStoreResource", "MartenStoreRegistry", "MartenStoreRegistration", "ResolvedScope",
             "StudioScopeResolver", "TenantDiscovery", "MartenSettings", "MartenDescriptor", "MartenLog",
             "MartenServiceBridges", "MartenTable"],
            "each is declared in a .cs file under src/DataStudio.Marten/ - MartenTable as a global alias");

        stayBehind.Components.Should().Contain(
            ["OverviewHealth", "Schema"],
            "each is a component under src/DataStudio.Marten/");

        stayBehind.All.Should().NotContain(
            ["StudioScope", "StudioState", "IStudioSettings", "StudioDescriptor", "IStudioSourceProvider", "ResolvedSource",
             "StudioLog", "StudioRouteTable", "NavMenu", "StudioDocument", "ComponentModel", "StoreAvailability", "TenantList",
             "ReferencedBy"],
            "each is declared under src/DataStudio.Postgres/ - ReferencedBy by RelationshipModels.cs as well as by a Marten page, "
            + "and a name both halves declare is not one the fence can attribute");
    }

    /// <summary>The anti-vacuity theory: the scan finds each kind of lean, and ignores each kind of prose.</summary>
    [Theory]
    // Found: a Marten-family using, in C# and in Razor.
    [InlineData("using Marten;\nclass C { }", "using")]
    [InlineData("using Marten.Storage;\nclass C { }", "using")]
    [InlineData("using static JasperFx.Core.Strings;\nclass C { }", "using")]
    [InlineData("using Db = Weasel.Postgresql.PostgresqlDatabase;\nclass C { }", "using")]
    [InlineData("@using JasperFx.Descriptors\n<p>x</p>", "using")]
    [InlineData("global using Marten;", "using")]
    // Found: a Marten module namespace, which only the Marten module has after the move.
    [InlineData("using DataStudio.Marten.Services;\nclass C { }", "using")]
    [InlineData("@using DataStudio.Marten.Components.Pages\n<p>x</p>", "using")]
    [InlineData("class C { DataStudio.Marten.Components.Foo? f; }", "qualified")]
    [InlineData("<p>@DataStudio.Marten.Components.Foo.Bar</p>", "qualified")]
    // Found: a qualified name, in code and in a cref.
    [InlineData("class C { Marten.IDocumentStore? store; }", "qualified")]
    [InlineData("class C { bool b = x is global::JasperFx.Descriptors.DatabaseCardinality.Single; }", "qualified")]
    [InlineData("/// <see cref=\"Marten.Storage.IMartenDatabase\" />\nclass C { }", "cref")]
    [InlineData("/// <inheritdoc cref=\"T:Weasel.Core.IDatabase\" />\nclass C { }", "cref")]
    [InlineData("/// <see cref=\"DataStudio.Marten.Services.Foo\" />\nclass C { }", "cref")]
    // Found: a stay-behind type, in code, in markup and in a cref - and a stay-behind global alias, which is matched as one.
    [InlineData("class C { MartenStoreRegistry? registry; }", "identifier")]
    [InlineData("class C { MartenTable? table; }", "identifier")]
    [InlineData("@inject IOptions<MartenOptions> Options\n<p>x</p>", "identifier")]
    [InlineData("<p><code>MartenOptions.ReadOnly</code></p>", "identifier")]
    [InlineData("<p>@MartenStoreRegistry.DefaultStoreKey</p>", "identifier")]
    [InlineData("/// <see cref=\"MartenOptions.Path\" />\nclass C { }", "cref")]
    // Found: a Marten module component, named as a component.
    [InlineData("<div><Overview /></div>", "component")]
    [InlineData("class C { Type t = typeof(Overview); }", "component")]
    [InlineData("@inherits Schema\n<p>x</p>", "component")]
    [InlineData("/// <see cref=\"Overview\" />\nclass C { }", "cref")]
    // Ignored: a member that shares a component's name, prose and strings, and the shared assembly's own names.
    [InlineData("record R(string Schema, int Overview);", null)]
    [InlineData("class C { string s = x.Schema + Overview; }", null)]
    [InlineData("<p>Overview of the Schema</p>", null)]
    [InlineData("// using Marten;\nclass C { }", null)]
    [InlineData("/// <c>MartenStoreRegistry</c> used to do this.\nclass C { }", null)]
    [InlineData("class C { string s = \"Marten.IDocumentStore\"; }", null)]
    [InlineData("class C { string s = \"MartenOptions.ReadOnly\"; }", null)]
    [InlineData("@* MartenOptions.ReadOnly *@\n<p>x</p>", null)]
    [InlineData("using DataStudio.Postgres.Services;\nnamespace DataStudio.Postgres.Components;\nclass C { DataStudio.Postgres.Services.StudioScope? s; }", null)]
    [InlineData("<p>registered with Marten.</p>", null)]
    [InlineData("<p>DataStudio.Marten's Query page renders it.</p>", null)]
    [InlineData("<p>MartenDocs renders it.</p>", null)]
    [InlineData("/// <see cref=\"StudioScope\" />\nclass C { }", null)]
    [InlineData("internal enum Owner { StoreDocument, StoreEventStore }", null)]
    public void The_scanner_finds_each_kind_of_lean_and_ignores_prose(string source, string? expected)
    {
        StayBehindNames stayBehind = StayBehindNames.OfTypes("MartenStoreRegistry", "MartenOptions", "MartenTable");

        IReadOnlyList<string> found = Leans(source, stayBehind);

        if (expected is null)
        {
            found.Should().BeEmpty();
        }
        else
        {
            found.Should().ContainSingle().Which.Should().StartWith(expected);
        }
    }

    /// <summary>
    /// The Razor half of the anti-vacuity theory: an attribute value is code, which the string pass alone would blank,
    /// and a comment or plain attribute text still is not.
    /// </summary>
    [Theory]
    [InlineData("<span title=\"@MartenOptions.Title\">x</span>", "identifier")]
    [InlineData("<CapabilityDisabled Capability=\"@nameof(MartenStoreRegistry)\" />", "identifier")]
    [InlineData("<StatCard Value=\"MartenStoreRegistry.DefaultStoreKey\" />", "identifier")]
    [InlineData("<span title=\"Set MartenOptions.ReadOnly to false\">x</span>", "identifier")]
    [InlineData("<a href=\"@Marten.Links.To(x)\">x</a>", "qualified")]
    [InlineData("<a href=\"@($\"{JasperFx.Core.Paths.Root}/x\")\">x</a>", "qualified")]
    [InlineData("<a href=\"@DataStudio.Marten.Services.Links.To(x)\">x</a>", "qualified")]
    [InlineData("<Overview Title=\"x\" />", "component")]
    [InlineData("<p title=\"registered with Marten.\">x</p>", null)]
    [InlineData("<button class=\"ms-btn\" title=\"Store unavailable: retry\">x</button>", null)]
    [InlineData("@* <a href=\"@MartenStoreRegistry.X\">x</a> *@\n<p>x</p>", null)]
    [InlineData("<p>x</p>\n@code {\n    // <a href=\"@MartenStoreRegistry.X\">\n}", null)]
    public void The_scanner_reads_a_razor_attribute_value_as_code(string source, string? expected)
    {
        IReadOnlyList<string> found = Leans(source, StayBehindNames.OfTypes("MartenStoreRegistry", "MartenOptions"), razor: true);

        if (expected is null)
        {
            found.Should().BeEmpty();
        }
        else
        {
            found.Should().ContainSingle().Which.Should().StartWith(expected);
        }
    }

    /// <summary>
    /// An import that reaches every file at once is invisible to a per-file scan, so it is refused on its own: no
    /// <c>global using</c> and no <c>_Imports.razor</c> line under <c>src/DataStudio.Postgres/</c>, and no <c>&lt;Using&gt;</c>
    /// item in its project file or in a <c>Directory.Build.*</c> file, names a Marten, JasperFx, Weasel or <c>DataStudio.Marten</c>
    /// namespace. The Marten module's own imports are its business since the move: they reach only its own files.
    /// </summary>
    [Fact]
    public void No_import_brings_a_Marten_family_namespace_into_every_shared_file()
    {
        List<string> problems = [];

        string[] files = SharedFiles();
        files.Should().Contain(static x => x.EndsWith("/_Imports.razor", StringComparison.Ordinal), "the shared studio's imports are scanned");

        foreach (string file in files)
        {
            string code = SourceScanner.StripCommentsAndStrings(File.ReadAllText(RepositoryRoot.Combine(file.Split('/'))));
            bool imports = Path.GetFileName(file).Equals("_Imports.razor", StringComparison.OrdinalIgnoreCase);

            try
            {
                foreach (Match match in ForeignUsing.Matches(code))
                {
                    if (imports || match.Value.TrimStart().StartsWith("global", StringComparison.Ordinal))
                    {
                        problems.Add(file + ": " + match.Value.Trim());
                    }
                }
            }
            catch (RegexMatchTimeoutException timeout)
            {
                throw TimedOut(file, timeout);
            }
        }

        string[] projectFiles =
        [
            .. Directory.EnumerateFiles(RepositoryRoot.Combine("src", StudioProjects.Shared), "*.csproj", SearchOption.TopDirectoryOnly),
            .. Directory.EnumerateFiles(RepositoryRoot.Combine("src", StudioProjects.Diagnostics), "*.csproj", SearchOption.TopDirectoryOnly),
            .. Directory.EnumerateFiles(RepositoryRoot.Combine("src", "DataStudio.Database.Core"), "*.csproj", SearchOption.TopDirectoryOnly),
            .. RepositoryProjectFiles
                .Select(static x => RepositoryRoot.Combine(x))
                .Where(File.Exists),
        ];

        projectFiles.Select(SourceScanner.Relative).Should().Contain(
            "src/DataStudio.Postgres/DataStudio.Postgres.csproj", "scanning no project file would pass for the wrong reason")
            .And.Contain("src/DataStudio.Postgres.Diagnostics/DataStudio.Postgres.Diagnostics.csproj", "the engine's project is inside the fence too")
            .And.Contain("src/DataStudio.Database.Core/DataStudio.Database.Core.csproj", "and so is the database core's");

        foreach (string file in projectFiles)
        {
            foreach (Match match in ProjectUsing.Matches(File.ReadAllText(file)))
            {
                problems.Add(SourceScanner.Relative(file) + ": " + match.Value);
            }
        }

        problems.Should().BeEmpty(
            "an import that reaches every file would put a Marten or DataStudio.Marten namespace in every shared file without a "
            + "line of it saying so: " + string.Join(", ", problems));
    }

    /// <summary>The project-file and global-import half of the rule, on synthetic input.</summary>
    [Theory]
    [InlineData("<ItemGroup><Using Include=\"Marten\" /></ItemGroup>", true)]
    [InlineData("<ItemGroup>\n  <Using Include=\"JasperFx.Events\" Static=\"true\" />\n</ItemGroup>", true)]
    [InlineData("<ItemGroup><Using Include='Weasel.Postgresql' Alias='W' /></ItemGroup>", true)]
    [InlineData("<ItemGroup><Using Include=\"DataStudio.Marten.Services\" /></ItemGroup>", true)]
    [InlineData("<ItemGroup><Using Include=\"DataStudio.Postgres.Services\" /></ItemGroup>", false)]
    [InlineData("<ItemGroup><PackageReference Include=\"Marten\" /></ItemGroup>", false)]
    [InlineData("<!-- <Using Include=\"Marten\" /> -->", true)]
    public void A_project_using_of_a_Marten_family_namespace_is_found(string project, bool expected)
    {
        // A commented-out item is reported too: the rule is about the file's text, and a comment that would only need
        // its markers removed to import Marten everywhere is worth a look either way.
        ProjectUsing.IsMatch(project).Should().Be(expected);
    }

    /// <summary>The repository-wide MSBuild files every <c>src/</c> project imports.</summary>
    private static readonly string[] RepositoryProjectFiles = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"];

    /// <summary>A csproj or props <c>&lt;Using Include="…"&gt;</c> of a Marten-family or <c>DataStudio.Marten</c> namespace.</summary>
    /// <summary>What a scan of every file throws when a pattern runs out of time on one of them: the file, which the engine's own message does not name.</summary>
    private static TimeoutException TimedOut(string file, RegexMatchTimeoutException timeout) =>
        new("A pattern of this fence took longer than " + RegexTimeout.TotalSeconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
            + " s on " + file + ": " + timeout.Pattern, timeout);

    /// <summary>
    /// Every pattern of this class that begins at a line reads a long run of blank lines within its time: its cost grows with the text,
    /// not with the square of the run (<see cref="Indent" />).
    /// </summary>
    /// <remarks>
    /// Four thousand blank lines, ten times the longest run in <c>src/</c>. A pattern that begins <c>^\s*</c> needs most of a minute for
    /// them on an idle machine, far past <see cref="RegexTimeout" />, so this fails wherever it runs; one that begins with a line's own
    /// indentation needs milliseconds, so a busy machine does not fail it.
    /// </remarks>
    [Fact]
    public void A_pattern_that_begins_at_a_line_reads_a_long_run_of_blank_lines_in_time()
    {
        string blank = string.Concat(Enumerable.Repeat(new string(' ', 60) + "\n", 4000)) + "class X {}";

        (string Name, Regex Pattern)[] anchored =
        [
            .. typeof(CoreFenceTests)
                .GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                .Where(static x => x.FieldType == typeof(Regex))
                .Select(static x => (x.Name, Pattern: (Regex) x.GetValue(null)!))
                .Where(static x => x.Pattern.Options.HasFlag(RegexOptions.Multiline)),
        ];

        anchored.Select(static x => x.Name).Should().Contain(
            [nameof(ForeignUsing), nameof(NamespaceDeclaration), nameof(RazorNamespace), nameof(RazorNamespaceName), nameof(GlobalAlias), nameof(FileScopedNamespace)],
            "a guard over no pattern passes for the wrong reason");

        foreach ((string name, Regex pattern) in anchored)
        {
            pattern.MatchTimeout.Should().Be(RegexTimeout, name + " has the class's limit");

            Action scan = () => _ = pattern.Count(blank);

            scan.Should().NotThrow(name + " reads a run of blank lines once, not once from each of its lines: " + pattern);
        }
    }

    private static readonly Regex ProjectUsing = new(
        @"<Using\s+Include\s*=\s*[""'](?:DataStudio\.Marten|Marten|JasperFx|Weasel)(?:\.[\w.]*)?[""'][^>]*>",
        RegexOptions.CultureInvariant,
        RegexTimeout);

    /// <summary>Every lean in <paramref name="source" />, each as "kind: what", each once.</summary>
    /// <param name="source">The file's text.</param>
    /// <param name="stayBehind">The names only the Marten module declares.</param>
    /// <param name="razor">
    /// Whether it is a Razor file, whose every tag - attribute values included, which the string pass blanks - is read as
    /// code too: an attribute value is where Razor puts an expression.
    /// </param>
    private static List<string> Leans(string source, StayBehindNames stayBehind, bool razor = false)
    {
        List<string> found = [];
        string code = SourceScanner.StripCommentsAndStrings(source);

        if (razor)
        {
            string markup = RazorProse.Replace(source, static x => new string(' ', x.Length));
            code += "\n" + string.Join("\n", Tag.Matches(markup).Select(static x => x.Value));
        }

        foreach (Match match in ForeignUsing.Matches(code))
        {
            found.Add("using: " + match.Value.Trim());
        }

        // A qualified name on a using line is the using's finding, not a second one.
        string withoutUsings = ForeignUsing.Replace(code, static x => new string(' ', x.Length));
        foreach (Match match in ForeignQualifiedName.Matches(withoutUsings))
        {
            found.Add("qualified: " + match.Value.TrimEnd('.'));
        }

        // An identifier inside a qualified name is that name's finding too.
        string withoutQualified = ForeignQualifiedName.Replace(withoutUsings, static x => new string(' ', x.Length));
        foreach (string name in Identifiers(withoutQualified).Where(stayBehind.Types.Contains).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            found.Add("identifier: " + name);
        }

        foreach (Match match in ComponentUse.Matches(withoutQualified))
        {
            if (stayBehind.Components.Contains(match.Groups["name"].Value))
            {
                found.Add("component: " + match.Value.Trim());
            }
        }

        foreach (Match match in Cref.Matches(source))
        {
            string value = match.Groups["value"].Value;
            string bare = value.Length > 2 && value[1] == ':' ? value[2..] : value;

            if (Foreign.Any(x => bare.StartsWith(x + ".", StringComparison.Ordinal) || bare.StartsWith("global::" + x + ".", StringComparison.Ordinal))
                || Identifiers(bare).Any(stayBehind.Types.Contains)
                || stayBehind.Components.Contains(bare))
            {
                found.Add("cref: " + value);
            }
        }

        // A tag read twice - once in the markup, once with its attributes - is one finding.
        return [.. found.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>A component named as one: <c>&lt;Name</c>, <c>typeof(Name)</c>, <c>nameof(Name)</c>, <c>@inherits Name</c>.</summary>
    private static readonly Regex ComponentUse = new(
        @"(?:<|\btypeof\s*\(\s*|\bnameof\s*\(\s*|@inherits\s+)(?<name>[A-Z][A-Za-z0-9_]*)\b",
        RegexOptions.CultureInvariant,
        RegexTimeout);

    private static IEnumerable<string> Identifiers(string code) =>
        Identifier.Matches(code).Select(static x => x.Value);

    /// <summary>
    /// Every top-level type and component declared in a file under <c>src/DataStudio.Marten/</c>, and every global alias such a
    /// file declares, less every name a file under <c>src/DataStudio.Postgres/</c> declares too - a name both halves declare (a
    /// Marten page and a shared record both called <c>ReferencedBy</c>) is one the text cannot attribute, and the compiler
    /// resolves it by namespace.
    /// </summary>
    private static StayBehindNames CollectStayBehind()
    {
        HashSet<string> types = new(StringComparer.Ordinal);
        HashSet<string> components = new(StringComparer.Ordinal);
        HashSet<string> shared = new(StringComparer.Ordinal);

        foreach (string file in SourceScanner.ShippedSourceFiles())
        {
            string relative = SourceScanner.Relative(file);
            bool isShared = IsShared(relative);

            if (!isShared && !relative.StartsWith(MartenRoot, StringComparison.Ordinal))
            {
                continue;
            }

            if (relative.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
            {
                // A component's class is its file name; the types its @code declares are nested in it.
                (isShared ? shared : components).Add(Path.GetFileNameWithoutExtension(file));
                continue;
            }

            string code = SourceScanner.StripCommentsAndStrings(File.ReadAllText(file));

            // A global alias reaches every file of the assembly, as a type does: MartenTableFacts.cs's MartenTable names a
            // shared type, but under a name the shared assembly does not have.
            foreach (string name in TopLevelTypes(code).Concat(GlobalAliases(code)))
            {
                (isShared ? shared : types).Add(name);
            }
        }

        types.ExceptWith(shared);
        components.ExceptWith(shared);
        return new StayBehindNames(types, components);
    }

    /// <summary>The names <paramref name="code" /> declares with <c>global using Name = …;</c>.</summary>
    internal static IEnumerable<string> GlobalAliases(string code) =>
        GlobalAlias.Matches(code).Select(static x => x.Groups["name"].Value);

    private static readonly Regex GlobalAlias = new(
        Indent + @"global\s+using\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*=",
        RegexOptions.Multiline | RegexOptions.CultureInvariant,
        RegexTimeout);

    /// <summary>The alias collector, on synthetic files: a global alias is found; a local alias and a plain using are not.</summary>
    [Theory]
    [InlineData("global using MartenTable = DataStudio.Postgres.Services.Sources.StudioTable;\nnamespace N;", "MartenTable")]
    [InlineData("  global using Db = Marten.Storage.IMartenDatabase;\nglobal using Other=System.String;", "Db,Other")]
    [InlineData("using Local = System.String;\nnamespace N;", "")]
    [InlineData("global using System.Text;\nglobal using static System.Math;", "")]
    public void The_collector_takes_global_aliases_too(string source, string expected)
    {
        string[] names = expected.Length == 0 ? Array.Empty<string>() : expected.Split(',');

        GlobalAliases(SourceScanner.StripCommentsAndStrings(source)).Should().Equal(names);
    }

    private static readonly Regex FileScopedNamespace = new(Indent + @"namespace\s+[\w.]+\s*;", RegexOptions.Multiline | RegexOptions.CultureInvariant, RegexTimeout);

    /// <summary>
    /// The types declared at namespace level in <paramref name="code" />: brace depth 0 under a file-scoped namespace,
    /// 1 inside a block-scoped one. A nested type is invisible to another file and so is no lean to fence.
    /// </summary>
    internal static IEnumerable<string> TopLevelTypes(string code)
    {
        int namespaceDepth = FileScopedNamespace.IsMatch(code) ? 0 : 1;

        int depth = 0;
        int position = 0;
        foreach (Match match in TypeDeclaration.Matches(code))
        {
            for (; position < match.Index; position++)
            {
                if (code[position] == '{')
                {
                    depth++;
                }
                else if (code[position] == '}')
                {
                    depth--;
                }
            }

            // Every type here is PascalCase; a lower-case "name" is a keyword the pattern caught after a constraint
            // (where T : class where U : …), and a keyword in the list would fence half the language.
            string name = match.Groups["name"].Value;
            if (depth == namespaceDepth && char.IsUpper(name[0]))
            {
                yield return name;
            }
        }
    }

    /// <summary>The collector's nesting rule, on a synthetic file of each namespace shape.</summary>
    [Theory]
    [InlineData("namespace N;\ninternal sealed class Outer { private sealed record Inner(int X); }\ninternal enum Kind { A }", "Outer,Kind")]
    [InlineData("namespace N\n{\n    internal sealed class Outer { private sealed class Inner { } }\n    internal record struct Pair(int A);\n}", "Outer,Pair")]
    [InlineData("namespace N;\ninternal static class Bridges { extension(Foo) { } }\ninternal interface IThing { }", "Bridges,IThing")]
    public void The_collector_takes_namespace_level_types_only(string source, string expected)
    {
        TopLevelTypes(SourceScanner.StripCommentsAndStrings(source)).Should().Equal(expected.Split(','));
    }
}
