using System.Text.RegularExpressions;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Kafka.Tests.Conventions;

/// <summary>
/// D49 for the Kafka engine, its two drivers and the Wolverine adapter: a sentence a host or a visitor reads is spelled in the assembly's words type
/// (<c>KafkaEngineText</c>, <c>KafkaConfluentText</c>, <c>KafkaDekafText</c>, <c>KafkaWolverineText</c>) and nowhere else, so that its baseline
/// (<see cref="KafkaEngineWordsTests" />, and the adapter's own in its suite) holds every one. The source is read here, never the adapter's assembly,
/// because this project must not reference the adapter (hard rule 16).
/// </summary>
/// <remarks>
/// <para>
/// A string literal, plain or interpolated, is refused as an argument of: <c>throw new InvalidOperationException(</c>; <c>problems.Add(</c> (the startup problems every options validation
/// and every driver's <c>Validate</c> collects); the constructor of a source's note (<c>KafkaSourceNote</c>) and of the registry's (<c>KafkaRegistryNote</c>); and the third argument
/// (why) of a <c>KafkaSettingOverride</c>, written with its type or target-typed in a file that names it. An <c>ArgumentException</c>-family throw is a caller's misuse of an
/// internal API and is not a sink. A log template is pinned by the event catalogue (D49: one template per event) and is not read here.
/// </para>
/// <para>
/// The scan reads the source with comments and literals blanked to find where a sink is called, then reads the call's arguments from the original text, so a sink named in a
/// comment or in a string does not count and a literal in an argument does. A comment inside the arguments of a sink would count as the literal it quotes; none is there.
/// </para>
/// </remarks>
public class KafkaEngineWordsScanTests
{
    /// <summary>The four assemblies and the file that holds each one's words, relative to its folder.</summary>
    private static readonly (string Folder, string Words)[] Assemblies =
    [
        ("src/DataStudio.Kafka.Core", "KafkaEngineText.cs"),
        ("src/DataStudio.Kafka.Confluent", "KafkaConfluentText.cs"),
        ("src/DataStudio.Kafka.Dekaf", "KafkaDekafText.cs"),
        ("src/DataStudio.Kafka.Wolverine", "Internal/KafkaWolverineText.cs"),
    ];

    /// <summary>
    /// The sentences that stay where they are, each with the one line that says why it is not a host's or a visitor's. A line that no longer matches fails the test, so the
    /// list cannot outlive the code it excuses.
    /// </summary>
    private static readonly (string File, string Literal, string Reason)[] Invariants =
    [
        ("src/DataStudio.Kafka.Core/Catalog/KafkaCatalogModels.cs", "The field was withheld: ", "reading the value of a withheld field is a caller's bug: every page checks the error first"),
        ("src/DataStudio.Kafka.Core/Scanning/KafkaScanHandle.cs", "The batches of a scan can be read once.", "an invariant of an internal type, thrown at the second read of one handle"),
        ("src/DataStudio.Kafka.Core/Wire/WireErrors.cs", "The wire call failed: ", "reading the value of a failed wire result is a caller's bug: the engine checks the error first"),
        ("src/DataStudio.Kafka.Confluent/ConfluentCluster.cs", "The cluster's connection is another Kafka driver's: the Confluent driver cannot use it.", "unreachable: Validate refuses another driver's connection at startup"),
        ("src/DataStudio.Kafka.Dekaf/Wire/DekafClientSettings.cs", "The cluster's connection is another Kafka driver's: the Dekaf driver cannot use it.", "unreachable: Validate refuses another driver's connection at startup"),
    ];

    [Fact]
    public void No_sentence_is_spelled_in_a_sink_outside_its_assemblys_words_type()
    {
        List<Finding> findings = [];
        int sinks = 0;

        foreach ((string folder, string words) in Assemblies)
        {
            string[] files = [.. Directory.EnumerateFiles(RepositoryRoot.Combine(folder.Split('/')), "*.cs", SearchOption.AllDirectories).Where(static x => !IsBuildOutput(x))];

            files.Should().NotBeEmpty(folder + " has sources to scan");
            File.Exists(RepositoryRoot.Combine([.. folder.Split('/'), .. words.Split('/')])).Should().BeTrue(folder + " has its words type, " + words);

            int inThisAssembly = 0;

            foreach (string file in files)
            {
                string relative = SourceScanner.Relative(file);

                if (relative.EndsWith("/" + words, StringComparison.Ordinal) && relative.StartsWith(folder + "/", StringComparison.Ordinal))
                {
                    continue;
                }

                (int count, IReadOnlyList<Finding> found) = Scan(relative, File.ReadAllText(file));
                inThisAssembly += count;
                findings.AddRange(found);
            }

            inThisAssembly.Should().BeGreaterThan(0, folder + " calls at least one sink: a scan that saw none read nothing");
            sinks += inThisAssembly;
        }

        sinks.Should().BeGreaterThan(40, "the four assemblies call a good many sinks, all of them with a words member");

        List<Finding> unexcused = [];
        HashSet<int> used = [];

        foreach (Finding finding in findings)
        {
            int index = Array.FindIndex(Invariants, x => x.File == finding.File && finding.Literal.Contains(x.Literal, StringComparison.Ordinal));

            if (index < 0)
            {
                unexcused.Add(finding);
            }
            else
            {
                used.Add(index);
            }
        }

        unexcused.Select(static x => x.ToString()).Should().BeEmpty(
            "a sentence a host or a visitor reads is a member of its assembly's words type (D49), where its baseline pins it; an internal invariant is added to the list with a reason");

        Enumerable.Range(0, Invariants.Length).Where(x => !used.Contains(x)).Select(x => Invariants[x].File + ": " + Invariants[x].Literal).Should().BeEmpty(
            "an allow-listed invariant that the code no longer holds is removed from the list");
    }

    [Fact]
    public void The_scan_finds_a_planted_sentence_and_ignores_a_comment_a_string_and_a_caller_error()
    {
        const string Planted = """
            namespace X;
            internal static class Planted
            {
                void A(List<string> problems, string label)
                {
                    throw new InvalidOperationException("Some sentence.");
                    throw new InvalidOperationException($"Another {label} sentence.");
                    problems.Add("A problem.");
                    problems.Add(label + ": another problem.");
                    var note = new KafkaSourceNote("a cluster", "why", "text");
                    var registry = new KafkaRegistryNote("source", "text", "what", "reason");
                }
            }
            """;

        const string Quiet = """
            namespace X;
            internal static class Quiet
            {
                void A(List<string> problems, string label)
                {
                    // throw new InvalidOperationException("In a comment.");
                    /* problems.Add("In a block comment."); */
                    string s = "throw new InvalidOperationException(\"In a string.\")";
                    throw new ArgumentException("A caller's misuse of an internal API.", nameof(label));
                    throw new InvalidOperationException(KafkaEngineText.NoDriver);
                    problems.Add(KafkaEngineText.ClusterKeyInvalid(label));
                    problems.AddRange(Other(label));
                    var note = KafkaEngineText.SourceFailed(label);
                }
            }
            """;

        (int plantedSinks, IReadOnlyList<Finding> planted) = Scan("src/Planted.cs", Planted);
        (int quietSinks, IReadOnlyList<Finding> quiet) = Scan("src/Quiet.cs", Quiet);

        plantedSinks.Should().Be(6);
        planted.Select(static x => x.Literal).Should().BeEquivalentTo("\"Some sentence.\"", "$\"Another {label} sentence.\"", "\"A problem.\"", "label + \": another problem.\"", "\"a cluster\", \"why\", \"text\"", "\"source\", \"text\", \"what\", \"reason\"");
        quietSinks.Should().Be(2, "the throw and the problems.Add that name a words member are sinks, and they carry no literal");
        quiet.Should().BeEmpty();
    }

    [Fact]
    public void The_scan_reads_the_why_of_a_setting_override_and_nothing_else_of_it()
    {
        const string Planted = """
            namespace X;
            internal sealed class Reader
            {
                List<KafkaSettingOverride> A()
                {
                    List<KafkaSettingOverride> list = [];
                    list.Add(new KafkaSettingOverride("group.id", "none", "Because it is so."));
                    return
                    [
                        new("allow.auto.create.topics", "false", "Target typed."),
                        new("reconnect.backoff.ms, reconnect.backoff.max.ms", "none", KafkaDekafText.ComesBackPatiently),
                        new("key", Value(), KafkaDekafText.PrefetchSize),
                        new("a", "b", "c", "four arguments are another type"),
                    ];
                }
            }
            """;

        (int sinks, IReadOnlyList<Finding> found) = Scan("src/Reader.cs", Planted);

        sinks.Should().Be(4);
        found.Select(static x => x.Literal).Should().BeEquivalentTo("\"Because it is so.\"", "\"Target typed.\"");

        (_, IReadOnlyList<Finding> elsewhere) = Scan("src/Other.cs", "namespace X; class C { void A() { var x = new(\"a\", \"b\", \"c\"); } }");

        elsewhere.Should().BeEmpty("a target-typed new of three literals is a setting override only in a file that names the type");
    }

    /// <summary>One string literal found in the arguments of a sink.</summary>
    /// <param name="File">The file, relative to the repository root.</param>
    /// <param name="Line">The line of the sink.</param>
    /// <param name="Sink">The sink.</param>
    /// <param name="Literal">The arguments, as written.</param>
    internal sealed record Finding(string File, int Line, string Sink, string Literal)
    {
        public override string ToString() => File + ":" + Line.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + Sink + "(" + Literal + ")";
    }

    private static readonly Regex Throw = new(@"\bthrow\s+new\s+InvalidOperationException\s*\(", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    private static readonly Regex ProblemsAdd = new(@"\bproblems\.Add\s*\(", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    private static readonly Regex NoteConstructor = new(@"\bnew\s+(?:KafkaSourceNote|KafkaRegistryNote)\s*\(", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    private static readonly Regex SettingOverride = new(@"\bnew\s*(?:KafkaSettingOverride)?\s*\(", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    /// <summary>The sinks one source file calls, and the literals among their arguments.</summary>
    /// <param name="file">The file's name for a report.</param>
    /// <param name="source">The file's text.</param>
    private static (int Sinks, IReadOnlyList<Finding> Found) Scan(string file, string source)
    {
        string code = SourceScanner.StripCommentsAndStrings(source);
        List<Finding> found = [];
        int sinks = 0;

        foreach ((Regex regex, string name) in new[] { (Throw, "throw new InvalidOperationException"), (ProblemsAdd, "problems.Add"), (NoteConstructor, "new note") })
        {
            foreach (Match match in regex.Matches(code))
            {
                int open = match.Index + match.Length - 1;
                (int start, int end) = Arguments(code, open);
                string arguments = source[start..end];

                sinks++;

                if (arguments.Contains('"', StringComparison.Ordinal))
                {
                    found.Add(new Finding(file, LineOf(source, match.Index), name, arguments.Trim()));
                }
            }
        }

        if (code.Contains("KafkaSettingOverride", StringComparison.Ordinal))
        {
            foreach (Match match in SettingOverride.Matches(code))
            {
                int open = match.Index + match.Length - 1;
                (int start, int end) = Arguments(code, open);
                List<(int Start, int End)> parts = Split(code, start, end);

                if (parts.Count != 3)
                {
                    continue;
                }

                sinks++;
                string why = source[parts[2].Start..parts[2].End];

                if (why.Contains('"', StringComparison.Ordinal))
                {
                    found.Add(new Finding(file, LineOf(source, match.Index), "new KafkaSettingOverride", why.Trim()));
                }
            }
        }

        return (sinks, found);
    }

    /// <summary>The text between the parenthesis at <paramref name="open" /> and its match, in the blanked code, where a parenthesis in a literal or a comment cannot be seen.</summary>
    private static (int Start, int End) Arguments(string code, int open)
    {
        int depth = 0;

        for (int i = open; i < code.Length; i++)
        {
            if (code[i] == '(')
            {
                depth++;
            }
            else if (code[i] == ')' && --depth == 0)
            {
                return (open + 1, i);
            }
        }

        throw new InvalidOperationException("A sink's call is not closed: the scan cannot follow this file.");
    }

    /// <summary>The top-level arguments of a call, split at the commas that are not inside a bracket.</summary>
    private static List<(int Start, int End)> Split(string code, int start, int end)
    {
        List<(int Start, int End)> parts = [];
        int depth = 0;
        int from = start;

        for (int i = start; i < end; i++)
        {
            if (code[i] is '(' or '[' or '{')
            {
                depth++;
            }
            else if (code[i] is ')' or ']' or '}')
            {
                depth--;
            }
            else if (code[i] == ',' && depth == 0)
            {
                parts.Add((from, i));
                from = i + 1;
            }
        }

        if (end > from || parts.Count > 0)
        {
            parts.Add((from, end));
        }

        return parts;
    }

    private static int LineOf(string source, int index) => source.AsSpan(0, index).Count('\n') + 1;

    private static bool IsBuildOutput(string path) =>
        path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
        || path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}
