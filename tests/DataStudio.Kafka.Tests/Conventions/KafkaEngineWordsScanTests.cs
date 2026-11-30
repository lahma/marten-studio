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
/// (why) of a <c>KafkaSettingOverride</c>, written with its type or target-typed in a file that names it; and the <c>IncompleteNote:</c> argument of a source's contribution. The notes that are
/// not sentence-shaped have a sink of their own, which a literal in it fails: a correlation note's <c>notes.Add(</c>; a member place's <c>Detail =</c> and <c>KafkaMemberPlace.Unknown(</c>; a scan
/// estimate's basis (<c>new KafkaScanEstimate(</c>); the reason <c>NotPruned(</c> gives; a record read's <c>Without(</c> and an export's <c>Refused(</c>; and the expression body of a window note's
/// <c>Text</c> and of a window's <c>Problem</c>. The predicate errors have theirs, in the engine's <c>Predicates</c> folder only: the arguments of <c>Fail(</c>, <c>Failure(</c>, <c>Error(</c>,
/// <c>Unexpected(</c>, <c>Refuse(</c> and <c>ParseLiteral(</c>, and of <c>new PredicateError(</c> (D39: an error names a position and never repeats a literal). An <c>ArgumentException</c>-family throw is a caller's misuse of an internal API and is not a sink. A log template is pinned by the event catalogue
/// (D49: one template per event) and is not read here.
/// </para>
/// <para>
/// One rule needs no sink: a <b>sentence-shaped</b> string literal (it starts with an uppercase letter, contains a space and ends with a full stop; an interpolated literal is judged by
/// its text without the holes) outside the assembly's words type fails, whatever it is passed to or kept in, a constant, a field, a local or a dictionary entry. It is allowed in the
/// arguments of an <c>ArgumentException</c>-family constructor and in the reasoned lists below (<see cref="Invariants" />, <see cref="Pinned" />): there is no debt list, and every
/// sentence the engine says to a host or a visitor is in its words type.
/// </para>
/// <para>
/// The scan reads the source with comments and literals blanked to find where a sink is called, then reads the call's arguments from the original text, so a sink named in a
/// comment or in a string does not count and a literal in an argument does. A comment inside the arguments of a sink would count as the literal it quotes; none is there.
/// </para>
/// </remarks>
public class KafkaEngineWordsScanTests
{
    /// <summary>
    /// The four assemblies and the file that holds each one's words, relative to its folder. The engine's type is partial, one file for each area (<c>KafkaEngineText.Records.cs</c>
    /// and the others, in the same folder), and all of them are its words.
    /// </summary>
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
        ("src/DataStudio.Kafka.Core/Predicates/PredicateParser.cs", "The search text is not valid.", "the message of the parser's internal control-flow exception, which Parse always catches and never shows"),
        ("src/DataStudio.Kafka.Core/Clusters/KafkaClusterRegistry.cs", "No Kafka cluster is registered under that key.", "a lookup by an internal key, which the engine took from its own registry: a caller's misuse of an internal API, as an ArgumentException would be"),
    ];

    /// <summary>A sentence that stays where it is because its baseline already pins it: <c>KafkaAccessText</c> is the engine's formatter of what a visitor is told of an error.</summary>
    private static readonly (string File, string Literal, string Reason)[] Pinned =
    [
        ("src/DataStudio.Kafka.Core/Catalog/KafkaAccess.cs", "A host that cannot be reached and a listener that does not speak TLS look the same here", "KafkaAccessText.DeadlineNote, pinned in WordsTests_DataStudioKafkaCore with the rest of KafkaAccessText"),
    ];

    private static readonly (string File, string Literal, string Reason)[] Excused = [.. Invariants, .. Pinned];

    [Fact]
    public void No_sentence_is_spelled_in_a_sink_outside_its_assemblys_words_type()
    {
        List<Finding> findings = [];
        Dictionary<string, int> counts = [];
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

                if (IsWordsFile(relative, folder, words))
                {
                    continue;
                }

                (int count, IReadOnlyList<Finding> found) = Scan(relative, File.ReadAllText(file), counts);
                inThisAssembly += count;
                findings.AddRange(found);
            }

            inThisAssembly.Should().BeGreaterThan(0, folder + " calls at least one sink: a scan that saw none read nothing");
            sinks += inThisAssembly;
        }

        sinks.Should().BeGreaterThan(40, "the four assemblies call a good many sinks, all of them with a words member");

        // A sink that matches nothing in the real source is a scan that stopped reading: the code moved (a call renamed, a note rewritten as another shape) and the scan did not.
        string[] names = [.. CallSinks.Select(static x => x.Name), .. ValueSinks.Select(static x => x.Name), "new KafkaSettingOverride", "IncompleteNote:"];

        names.Where(x => counts.GetValueOrDefault(x) == 0).Should().BeEmpty("this sink no longer matches anything: the code moved and the scan did not");

        // The rule that reads every literal sees the sentences of the words types themselves: a rule that found none there would be reading nothing.
        int sentencesInWords = Assemblies.Sum(x => WordsFiles(x.Folder, x.Words).Sum(file => Scan(SourceScanner.Relative(file), File.ReadAllText(file)).Found.Count(static y => y.Sink == SentenceRule)));

        sentencesInWords.Should().BeGreaterThan(40, "the words types spell the sentences of the four assemblies");

        List<Finding> unexcused = [];
        HashSet<int> used = [];

        foreach (Finding finding in findings)
        {
            int index = Array.FindIndex(Excused, x => x.File == finding.File && finding.Literal.Contains(x.Literal, StringComparison.Ordinal));

            if (index >= 0)
            {
                used.Add(index);
            }
            else
            {
                unexcused.Add(finding);
            }
        }

        string.Join("\n", unexcused.Select(static x => x.ToString())).Should().BeEmpty(
            "a sentence a host or a visitor reads is a member of its assembly's words type (D49), where its baseline pins it; an internal invariant is added to the list with a reason");

        string.Join("\n", Enumerable.Range(0, Excused.Length).Where(x => !used.Contains(x)).Select(x => Excused[x].File + ": " + Excused[x].Literal)).Should().BeEmpty(
            "an allow-listed sentence that the code no longer holds is removed from the list");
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
        planted.Where(static x => x.Sink != SentenceRule).Select(static x => x.Literal).Should().BeEquivalentTo("\"Some sentence.\"", "$\"Another {label} sentence.\"", "\"A problem.\"", "label + \": another problem.\"", "\"a cluster\", \"why\", \"text\"", "\"source\", \"text\", \"what\", \"reason\"");
        quietSinks.Should().Be(2, "the throw and the problems.Add that name a words member are sinks, and they carry no literal");
        quiet.Should().BeEmpty();
    }

    [Fact]
    public void The_scan_finds_a_sentence_in_a_constant_a_local_and_an_incomplete_note_and_not_in_a_caller_error_or_a_token()
    {
        const string Planted = """
            namespace X;
            internal sealed class Planted
            {
                private const string InAConst = "A sentence in a const.";
                private static readonly Dictionary<string, string> InADictionary = new() { ["key"] = "A sentence in a dictionary." };

                void A(string label)
                {
                    string inALocal = "A sentence in a local.";
                    string interpolated = $"A sentence about {label} in an interpolated local.";
                    var contribution = new KafkaClusterContribution([], [], Incomplete: true, IncompleteNote: "Listed once started.");
                }
            }
            """;

        const string Quiet = """
            namespace X;
            internal sealed class Quiet
            {
                private const string Token = "NotASentence";
                private const string Format = "{0} and {1}";
                private const string Name = "Some key";
                private const string Lower = "a sentence that starts in lower case.";
                private const string NoStop = "A sentence with no full stop";

                void A(string label)
                {
                    throw new ArgumentException("A caller's misuse of an internal API.", nameof(label));
                    throw new ArgumentNullException(nameof(label), "A null is a caller's misuse too.");
                    // string inAComment = "A sentence in a comment.";
                    var contribution = new KafkaClusterContribution([], [], Incomplete: true, IncompleteNote: KafkaWolverineText.TenantClustersListedAfterStart);
                }
            }
            """;

        (int plantedSinks, IReadOnlyList<Finding> planted) = Scan("src/Planted.cs", Planted);
        (int quietSinks, IReadOnlyList<Finding> quiet) = Scan("src/Quiet.cs", Quiet);

        planted.Where(static x => x.Sink == SentenceRule).Select(static x => x.Literal).Should().BeEquivalentTo(
            "A sentence in a const.", "A sentence in a dictionary.", "A sentence in a local.", "A sentence about  in an interpolated local.", "Listed once started.");
        planted.Where(static x => x.Sink == "IncompleteNote:").Select(static x => x.Literal).Should().Equal("\"Listed once started.\"");
        plantedSinks.Should().Be(1);
        quietSinks.Should().Be(1, "an IncompleteNote of a words member is a sink with no literal");
        quiet.Should().BeEmpty();
    }

    [Fact]
    public void A_sentence_is_shaped_like_one_and_a_token_a_format_and_a_name_are_not()
    {
        SentenceShaped("The batches of a scan can be read once.").Should().BeTrue();
        SentenceShaped("Tenant clusters are listed once the application has started.").Should().BeTrue();
        SentenceShaped("NotASentence.").Should().BeFalse("no space");
        SentenceShaped("{0} and {1}.").Should().BeFalse("no capital");
        SentenceShaped("A sentence with no full stop").Should().BeFalse("no full stop");
        SentenceShaped("a sentence in lower case.").Should().BeFalse("no capital");
        SentenceShaped(string.Empty).Should().BeFalse();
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
        found.Where(static x => x.Sink != SentenceRule).Select(static x => x.Literal).Should().BeEquivalentTo("\"Because it is so.\"", "\"Target typed.\"");

        (_, IReadOnlyList<Finding> elsewhere) = Scan("src/Other.cs", "namespace X; class C { void A() { var x = new(\"a\", \"b\", \"c\"); } }");

        elsewhere.Should().BeEmpty("a target-typed new of three literals is a setting override only in a file that names the type");
    }

    [Fact]
    public void The_scan_finds_a_planted_note_in_each_note_sink_and_ignores_a_words_member()
    {
        const string Planted = """
            namespace X;
            internal sealed class Planted
            {
                KafkaMemberPlace A(List<string> notes, string grammar, long offsets)
                {
                    notes.Add("`" + grammar + "` is never searched.");
                    var estimate = new KafkaScanEstimate(0, null, null, 1, false, "a basis");
                    var pruned = NotPruned(request, null, null, "the topic declares no partitioner");
                    var file = Refused("a refusal");
                    var read = KafkaRecordRead.Without(KafkaRecordReadStatus.NotFound, $"Offset {offsets} is gone.");
                    var place = new KafkaMemberPlace { State = KafkaMemberState.Behind, Detail = $"{offsets} record(s) waiting" };
                    return KafkaMemberPlace.Unknown("the end offset is not known");
                }

                public string? Problem => From >= To ? "the window ends before it starts" : null;

                public sealed record Gap : WindowNote
                {
                    public override string Text => "Records before here are gone";
                }
            }
            """;

        const string Quiet = """
            namespace X;
            internal sealed class Quiet
            {
                KafkaMemberPlace A(List<string> notes, string grammar, long offsets)
                {
                    // notes.Add("In a comment.");
                    notes.Add(KafkaEngineText.CorrelationNeverSearched(grammar));
                    var estimate = new KafkaScanEstimate(0, null, null, 1, false, KafkaEngineText.EstimateTail);
                    var pruned = NotPruned(request, null, null, KafkaEngineText.NotPrunedNoPartitioner);
                    var file = Refused(KafkaEngineText.NoValueText);
                    var read = KafkaRecordRead.Without(KafkaRecordReadStatus.NotFound, KafkaEngineText.RecordNotAnOffset(offsets));
                    var place = new KafkaMemberPlace { State = KafkaMemberState.Behind, Detail = KafkaEngineText.MemberBehind(offsets, 1, grammar) };
                    return KafkaMemberPlace.Unknown(KafkaEngineText.MemberEndOffsetUnknown(grammar, 0));
                }

                public string? Problem => From >= To ? KafkaEngineText.WindowEndsBeforeStart : null;

                public sealed record Gap : WindowNote
                {
                    public override string Text => KafkaEngineText.WindowCompactedTopic;
                }
            }
            """;

        (int plantedSinks, IReadOnlyList<Finding> planted) = Scan("src/Planted.cs", Planted);
        (int quietSinks, IReadOnlyList<Finding> quiet) = Scan("src/Quiet.cs", Quiet);

        plantedSinks.Should().Be(9, "notes.Add, a scan estimate, NotPruned, Refused, Without, Detail, Unknown, Problem and Text are each a sink");
        planted.Where(static x => x.Sink != SentenceRule).Select(static x => x.Sink).Should().BeEquivalentTo(
            "notes.Add", "new KafkaScanEstimate", "NotPruned", "Refused", "Without", "Detail =", "KafkaMemberPlace.Unknown", "Text =>", "Problem =>");
        quietSinks.Should().Be(9);
        quiet.Should().BeEmpty("a note spelled in the words type is a sink with no literal");
    }

    [Fact]
    public void The_scan_finds_a_planted_predicate_error_in_the_predicates_folder_and_nowhere_else()
    {
        const string Planted = """
            namespace X;
            internal static class Planted
            {
                void A(int i, string text, string field)
                {
                    throw Fail(i, 1, PredicateErrorKind.UnexpectedCharacter, "unexpected character.");
                    var failure = Failure(0, text.Length, PredicateErrorKind.TextTooLong, $"the search text is {text.Length} long");
                    error = Error(text, start, i, "has an empty step");
                    throw Unexpected("a value", after);
                    errors.Add(Refuse(clause, field, "numbers compare only JSON paths"));
                    LiteralNode literal = ParseLiteral("'('");
                    errors.Add(new PredicateError(0, 1, "put this value in quotes", PredicateErrorKind.LiteralType));
                }
            }
            """;

        const string Quiet = """
            namespace X;
            internal static class Quiet
            {
                void A(int i, string text, string field)
                {
                    // throw Fail(i, 1, PredicateErrorKind.UnexpectedCharacter, "In a comment.");
                    throw Fail(i, 1, PredicateErrorKind.UnexpectedCharacter, KafkaEngineText.PredicateUnexpectedCharacter);
                    var failure = Failure(0, text.Length, PredicateErrorKind.TextTooLong, KafkaEngineText.PredicateTextTooLong(text.Length));
                    error = Error(text, start, i, KafkaEngineText.JsonPathEmptyStep);
                    throw Unexpected(KafkaEngineText.PredicateExpectedValue, after);
                    errors.Add(Refuse(clause, field, KafkaEngineText.PredicateReasonNumbersOnlyJsonPaths));
                    LiteralNode literal = ParseLiteral(KafkaEngineText.PredicateAfterComma);
                    errors.Add(new PredicateError(0, 1, KafkaEngineText.PredicatePutInQuotes(field), PredicateErrorKind.LiteralType));
                }
            }
            """;

        (int plantedSinks, IReadOnlyList<Finding> planted) = Scan(PredicatesFolder + "Planted.cs", Planted);
        (int quietSinks, IReadOnlyList<Finding> quiet) = Scan(PredicatesFolder + "Quiet.cs", Quiet);
        (int elsewhereSinks, IReadOnlyList<Finding> elsewhere) = Scan("src/DataStudio.Kafka.Core/Wire/Planted.cs", Planted);

        plantedSinks.Should().Be(7, "Fail, Failure, Error, Unexpected, Refuse, ParseLiteral and new PredicateError are each a sink in the predicates folder");
        planted.Where(static x => x.Sink != SentenceRule).Select(static x => x.Sink).Should().BeEquivalentTo("Fail", "Failure", "Error", "Unexpected", "Refuse", "ParseLiteral", "new PredicateError");
        quietSinks.Should().Be(7);
        quiet.Should().BeEmpty("an error spelled in the words type is a sink with no literal");
        elsewhereSinks.Should().Be(0, "a call named Fail or Error elsewhere is not a predicate error");
        elsewhere.Where(static x => x.Sink != SentenceRule).Should().BeEmpty();
    }

    [Fact]
    public void The_scan_finds_a_planted_verdict_a_format_name_a_message_and_an_expression_body_note()
    {
        const string Predicate = """
            namespace X;
            internal static class Planted
            {
                void A(bool assumed)
                {
                    (ClauseVerdictKind kind, string text) = clause.Field switch
                    {
                        HeaderField => (ClauseVerdictKind.Scan, "compared as bytes"),
                        KeyField => (ClauseVerdictKind.Scan, KafkaEngineText.PredicateVerdictKeyBytes(format, assumed)),
                    };
                }
            }
            """;

        const string Planted = """
            namespace X;
            internal static class Planted
            {
                void A(PredicateError error, string topic)
                {
                    var moved = error with { Message = "on " + topic };
                    var verdict = verdict with { Description = verdict.Description + "; not pruned" };
                    var value = new RecordValue { FormatName = "CloudEvents (structured)" };
                }

                public string Note => "The index did nothing";
                public string? Caveat => !IsPruned ? null : "This search read only a part";
                public string? VerdictText => "one partition";
                public string AuditSuffix => "; pruned to partition 3";
            }
            """;

        const string Quiet = """
            namespace X;
            internal static class Quiet
            {
                void A(PredicateError error, string topic)
                {
                    // var moved = error with { Message = "In a comment" };
                    var moved = error with { Message = KafkaEngineText.OnTopic(topic, error.Message) };
                    var verdict = verdict with { Description = KafkaEngineText.VerdictNotPruned(verdict.Description, reason) };
                    var value = new RecordValue { FormatName = KafkaEngineText.ValueFormatCloudEventStructured };
                    var copy = value with { FormatName = KafkaEngineText.ValueFormatCloudEventBinary(data.FormatName) };
                }

                public string Note => KafkaEngineText.IndexPointedNowhere;
                public string? Caveat => !IsPruned ? null : KafkaEngineText.PruningCaveat(one, partitions, count, topic, partitioner, records);
                public string? VerdictText => KafkaEngineText.PruningOnePartition(partitioner, partition, count, records);
                public string AuditSuffix => KafkaEngineText.PruningAudit(one, partitions, topic);
            }
            """;

        const string Decoding = """
            namespace X;
            internal static class Planted
            {
                RecordValue A(byte[] value)
                {
                    var tombstone = Plain(KafkaValueKind.Tombstone, "Tombstone", 0);
                    var bad = Undecodable(value.Length, "JSON", KafkaUndecodableReason.TooLarge);
                    var json = AsJson(value, "JSON", detection);
                    var text = AsText(value, "Text", detection);
                    return Failed(length, "data_base64", KafkaUndecodableReason.InvalidBase64);
                }
            }
            """;

        (int predicateSinks, IReadOnlyList<Finding> verdicts) = Scan(PredicatesFolder + "Planted.cs", Predicate);
        (int plantedSinks, IReadOnlyList<Finding> planted) = Scan("src/DataStudio.Kafka.Core/Scanning/Planted.cs", Planted);
        (int quietSinks, IReadOnlyList<Finding> quiet) = Scan("src/DataStudio.Kafka.Core/Scanning/Quiet.cs", Quiet);
        (int decodingSinks, IReadOnlyList<Finding> decoding) = Scan(DecodingFolder + "Planted.cs", Decoding);
        (int elsewhereSinks, IReadOnlyList<Finding> elsewhere) = Scan("src/DataStudio.Kafka.Core/Wire/Planted.cs", Decoding);
        (int verdictsElsewhere, _) = Scan("src/DataStudio.Kafka.Core/Wire/Planted.cs", Predicate);

        predicateSinks.Should().Be(2, "each clause verdict's tuple is a sink in the predicates folder, with its text or without a literal");
        verdicts.Where(static x => x.Sink != SentenceRule).Select(static x => x.Sink).Should().Equal("ClauseVerdictKind,");
        verdictsElsewhere.Should().Be(0, "a verdict tuple is read in the predicates folder only");

        plantedSinks.Should().Be(7, "Message, Description, FormatName and the bodies of Note, Caveat, VerdictText and AuditSuffix are each a sink");
        planted.Where(static x => x.Sink != SentenceRule).Select(static x => x.Sink).Should().BeEquivalentTo(
            "with { Message =", "Description =", "FormatName =", "Note =>", "Caveat =>", "VerdictText =>", "AuditSuffix =>");
        quietSinks.Should().Be(8);
        quiet.Should().BeEmpty("a note spelled in the words type is a sink with no literal");

        decodingSinks.Should().Be(5);
        decoding.Where(static x => x.Sink != SentenceRule).Select(static x => x.Sink).Should().BeEquivalentTo("Plain", "Undecodable", "AsJson", "AsText", "Failed");
        elsewhereSinks.Should().Be(0, "the format-name calls are read in the decoding folder only");
        elsewhere.Where(static x => x.Sink != SentenceRule).Should().BeEmpty();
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

    /// <summary>Where the predicate errors are made: the sinks of <c>Fail(</c> and its kind are read there and nowhere else, because other folders have calls of those names that are not errors.</summary>
    private const string PredicatesFolder = "src/DataStudio.Kafka.Core/Predicates/";

    /// <summary>Where a value's format name is made.</summary>
    private const string DecodingFolder = "src/DataStudio.Kafka.Core/Decoding/";

    private static readonly Regex Throw = new(@"\bthrow\s+new\s+InvalidOperationException\s*\(", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    private static readonly Regex ProblemsAdd = new(@"\bproblems\.Add\s*\(", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    private static readonly Regex NoteConstructor = new(@"\bnew\s+(?:KafkaSourceNote|KafkaRegistryNote)\s*\(", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    private static readonly Regex SettingOverride = new(@"\bnew\s*(?:KafkaSettingOverride)?\s*\(", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    private static Regex Sink(string pattern) => new(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    /// <summary>
    /// The calls whose arguments are a sentence a visitor or a host reads (D49): startup problems and refusals, and the note kinds that are not sentence-shaped: a correlation note
    /// (<c>notes.Add</c>), a member place's detail, a scan estimate's basis, the reason a topic is not pruned, a record read's text, an export's refusal, a value's format name, and in
    /// the predicates folder a predicate error. A sink with a folder is read in that folder only, because other folders have calls of the same name that are not notes.
    /// </summary>
    private static readonly (Regex Regex, string Name, string? Folder)[] CallSinks =
    [
        (Throw, "throw new InvalidOperationException", null),
        (ProblemsAdd, "problems.Add", null),
        (NoteConstructor, "new note", null),
        (Sink(@"\bnotes\.Add\s*\("), "notes.Add", null),
        (Sink(@"\bKafkaMemberPlace\.Unknown\s*\("), "KafkaMemberPlace.Unknown", null),
        (Sink(@"\bnew\s+KafkaScanEstimate\s*\("), "new KafkaScanEstimate", null),
        (Sink(@"\bNotPruned\s*\("), "NotPruned", null),
        (Sink(@"\bRefused\s*\("), "Refused", null),
        (Sink(@"\bWithout\s*\("), "Without", null),
        (Sink(@"\bPlain\s*\("), "Plain", DecodingFolder),
        (Sink(@"\bUndecodable\s*\("), "Undecodable", DecodingFolder),
        (Sink(@"\bAsJson\s*\("), "AsJson", DecodingFolder),
        (Sink(@"\bAsText\s*\("), "AsText", DecodingFolder),
        (Sink(@"\bFailed\s*\("), "Failed", DecodingFolder),
        (Sink(@"\bFail\s*\("), "Fail", PredicatesFolder),
        (Sink(@"\bFailure\s*\("), "Failure", PredicatesFolder),
        (Sink(@"\bError\s*\("), "Error", PredicatesFolder),
        (Sink(@"\bUnexpected\s*\("), "Unexpected", PredicatesFolder),
        (Sink(@"\bRefuse\s*\("), "Refuse", PredicatesFolder),
        (Sink(@"\bParseLiteral\s*\("), "ParseLiteral", PredicatesFolder),
        (Sink(@"\bnew\s+PredicateError\s*\("), "new PredicateError", PredicatesFolder),
    ];

    /// <summary>
    /// The values that are assigned or returned and not passed, read from the sink to the end of the argument or, for an expression body, of the statement: a member place's
    /// <c>Detail =</c>, a verdict's <c>Description =</c> and a predicate error's <c>with { Message = … }</c>, a value's <c>FormatName =</c>, the tuple of a clause verdict
    /// (<c>(ClauseVerdictKind.Scan, …)</c>, in the predicates folder), and the expression body of a window note's <c>Text</c>, a window's <c>Problem</c>, an index's <c>Note</c> and
    /// <c>Caveat</c>, a pruning's <c>VerdictText</c> and <c>Caveat</c> and its <c>AuditSuffix</c>.
    /// </summary>
    private static readonly (Regex Regex, string Name, bool ToEndOfStatement, string? Folder)[] ValueSinks =
    [
        (Sink(@"\bDetail\s*=(?![=>])"), "Detail =", false, null),
        (Sink(@"\bDescription\s*=(?![=>])"), "Description =", false, null),
        (Sink(@"\bwith\s*\{\s*Message\s*=(?![=>])"), "with { Message =", false, null),
        (Sink(@"\bFormatName\s*=(?![=>])"), "FormatName =", false, null),
        (Sink(@"\(ClauseVerdictKind\.\w+\s*,"), "ClauseVerdictKind,", false, PredicatesFolder),
        (Sink(@"\boverride\s+string\s+Text\s*=>"), "Text =>", true, null),
        (Sink(@"\bstring\??\s+Problem\s*=>"), "Problem =>", true, null),
        (Sink(@"\bstring\??\s+Note\s*=>"), "Note =>", true, null),
        (Sink(@"\bstring\??\s+Caveat\s*=>"), "Caveat =>", true, null),
        (Sink(@"\bstring\??\s+VerdictText\s*=>"), "VerdictText =>", true, null),
        (Sink(@"\bstring\??\s+AuditSuffix\s*=>"), "AuditSuffix =>", true, null),
    ];

    /// <summary>The sinks one source file calls, and the literals among their arguments.</summary>
    /// <param name="file">The file's name for a report.</param>
    /// <param name="source">The file's text.</param>
    private static (int Sinks, IReadOnlyList<Finding> Found) Scan(string file, string source) => Scan(file, source, []);

    /// <summary>The sinks one source file calls, the literals among their arguments, and how many times each sink matched, which is added to <paramref name="counts" />.</summary>
    private static (int Sinks, IReadOnlyList<Finding> Found) Scan(string file, string source, Dictionary<string, int> counts)
    {
        string code = SourceScanner.StripCommentsAndStrings(source);
        List<Finding> found = [];
        int sinks = 0;

        foreach ((Regex regex, string name, string? folder) in CallSinks)
        {
            if (folder is not null && !file.StartsWith(folder, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (Match match in regex.Matches(code))
            {
                int open = match.Index + match.Length - 1;
                (int start, int end) = Arguments(code, open);
                string arguments = source[start..end];

                sinks++;
                counts[name] = counts.GetValueOrDefault(name) + 1;

                if (arguments.Contains('"', StringComparison.Ordinal))
                {
                    found.Add(new Finding(file, LineOf(source, match.Index), name, arguments.Trim()));
                }
            }
        }

        // The notes a visitor or a host reads that are not sentence-shaped: each is a value assigned or returned, whose text is read to the end of its member.
        foreach ((Regex regex, string name, bool toEndOfStatement, string? folder) in ValueSinks)
        {
            if (folder is not null && !file.StartsWith(folder, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (Match match in regex.Matches(code))
            {
                int start = match.Index + match.Length;
                string value = source[start..(toEndOfStatement ? EndOfStatement(code, start) : EndOfArgument(code, start))];

                sinks++;
                counts[name] = counts.GetValueOrDefault(name) + 1;

                if (value.Contains('"', StringComparison.Ordinal))
                {
                    found.Add(new Finding(file, LineOf(source, match.Index), name, value.Trim()));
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
                counts["new KafkaSettingOverride"] = counts.GetValueOrDefault("new KafkaSettingOverride") + 1;
                string why = source[parts[2].Start..parts[2].End];

                if (why.Contains('"', StringComparison.Ordinal))
                {
                    found.Add(new Finding(file, LineOf(source, match.Index), "new KafkaSettingOverride", why.Trim()));
                }
            }
        }

        foreach (Match match in IncompleteNote.Matches(code))
        {
            int start = match.Index + match.Length;
            string value = source[start..EndOfArgument(code, start)];

            sinks++;
            counts["IncompleteNote:"] = counts.GetValueOrDefault("IncompleteNote:") + 1;

            if (value.Contains('"', StringComparison.Ordinal))
            {
                found.Add(new Finding(file, LineOf(source, match.Index), "IncompleteNote:", value.Trim()));
            }
        }

        // The rule that needs no sink: a sentence-shaped literal, wherever it is passed or kept. A caller's misuse of an internal API (an ArgumentException-family message) is the one place it may stand.
        List<(int Start, int End)> callerErrors = [.. ArgumentFamily.Matches(code).Select(x => Arguments(code, x.Index + x.Length - 1))];

        foreach (StringLiteral literal in Literals(source))
        {
            if (SentenceShaped(literal.Text) && !callerErrors.Exists(x => literal.Start >= x.Start && literal.Start < x.End))
            {
                found.Add(new Finding(file, LineOf(source, literal.Start), SentenceRule, literal.Text));
            }
        }

        return (sinks, found);
    }

    /// <summary>The name a finding of the sentence rule carries as its sink.</summary>
    private const string SentenceRule = "a sentence-shaped literal";

    private static readonly Regex IncompleteNote = new(@"\bIncompleteNote\s*:", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    private static readonly Regex ArgumentFamily = new(@"\bnew\s+Argument\w*Exception\s*\(", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    /// <summary>Starts with an uppercase letter, contains a space and ends with a full stop: what a sentence looks like, and not a token, a name or a format string.</summary>
    private static bool SentenceShaped(string text) =>
        text.Length > 0 && char.IsUpper(text[0]) && text.Contains(' ', StringComparison.Ordinal) && text[^1] == '.';

    /// <summary>One string literal of a source file: where it opens and the text it holds (an interpolated one without its holes).</summary>
    private sealed record StringLiteral(int Start, string Text);

    /// <summary>
    /// The string literals of a file, read from the original text: plain, interpolated and verbatim, with comments and character literals skipped. A raw string literal is not read by this
    /// scan and fails it loudly, because skipping one would let a sentence through unseen; none is in these assemblies.
    /// </summary>
    private static List<StringLiteral> Literals(string source)
    {
        List<StringLiteral> literals = [];
        int i = 0;

        while (i < source.Length)
        {
            char c = source[i];

            if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
            {
                i = source.IndexOf('\n', i) is var newline and >= 0 ? newline : source.Length;
            }
            else if (c == '/' && i + 1 < source.Length && source[i + 1] == '*')
            {
                int close = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close < 0 ? source.Length : close + 2;
            }
            else if (c == '\'')
            {
                // A character literal closes within a few characters; an apostrophe that does not is only an apostrophe.
                int close = source.IndexOf('\'', Math.Min(source.Length, i + 1 + (i + 1 < source.Length && source[i + 1] == '\\' ? 2 : 1)));
                i = close > i && close - i <= 8 ? close + 1 : i + 1;
            }
            else if (c == '"')
            {
                bool interpolated = false;
                bool verbatim = false;

                for (int back = i - 1; back >= 0 && back >= i - 3 && source[back] is '$' or '@'; back--)
                {
                    interpolated |= source[back] == '$';
                    verbatim |= source[back] == '@';
                }

                if (i + 2 < source.Length && source[i + 1] == '"' && source[i + 2] == '"')
                {
                    throw new InvalidOperationException("A raw string literal is in a scanned file: this scan cannot read it, and skipping it would let a sentence through unseen.");
                }

                (string text, int next) = ReadLiteral(source, i + 1, interpolated, verbatim);
                literals.Add(new StringLiteral(i, text));
                i = next;
            }
            else
            {
                i++;
            }
        }

        return literals;
    }

    /// <summary>The text of the literal whose opening quote is just before <paramref name="from" />, and where the file goes on.</summary>
    private static (string Text, int Next) ReadLiteral(string source, int from, bool interpolated, bool verbatim)
    {
        System.Text.StringBuilder text = new();
        int i = from;

        while (i < source.Length)
        {
            char c = source[i];

            if (c == '"')
            {
                if (verbatim && i + 1 < source.Length && source[i + 1] == '"')
                {
                    text.Append('"');
                    i += 2;
                    continue;
                }

                return (text.ToString(), i + 1);
            }

            if (c == '\\' && !verbatim && i + 1 < source.Length)
            {
                text.Append(source[i + 1]);
                i += 2;
            }
            else if (interpolated && c == '{' && i + 1 < source.Length && source[i + 1] == '{')
            {
                text.Append('{');
                i += 2;
            }
            else if (interpolated && c == '{')
            {
                // A hole: its expression is code, whose own literals are read when they stand alone; here it only has to be skipped, to its closing brace.
                int depth = 0;

                while (i < source.Length)
                {
                    if (source[i] == '{')
                    {
                        depth++;
                    }
                    else if (source[i] == '}' && --depth == 0)
                    {
                        break;
                    }

                    i++;
                }

                i++;
            }
            else
            {
                text.Append(c);
                i++;
            }
        }

        throw new InvalidOperationException("A string literal is not closed: the scan cannot follow this file.");
    }

    /// <summary>Where the argument that starts at <paramref name="start" /> ends: at the comma or the closing parenthesis that is not inside a bracket, in the blanked code.</summary>
    private static int EndOfArgument(string code, int start)
    {
        int depth = 0;

        for (int i = start; i < code.Length; i++)
        {
            if (code[i] is '(' or '[' or '{')
            {
                depth++;
            }
            else if (code[i] is ')' or ']' or '}')
            {
                if (depth-- == 0)
                {
                    return i;
                }
            }
            else if (code[i] == ',' && depth == 0)
            {
                return i;
            }
        }

        throw new InvalidOperationException("An argument is not closed: the scan cannot follow this file.");
    }

    /// <summary>Where the expression that starts at <paramref name="start" /> ends: at the semicolon that is not inside a bracket, in the blanked code.</summary>
    private static int EndOfStatement(string code, int start)
    {
        int depth = 0;

        for (int i = start; i < code.Length; i++)
        {
            if (code[i] is '(' or '[' or '{')
            {
                depth++;
            }
            else if (code[i] is ')' or ']' or '}')
            {
                depth--;
            }
            else if (code[i] == ';' && depth == 0)
            {
                return i;
            }
        }

        throw new InvalidOperationException("An expression body is not closed: the scan cannot follow this file.");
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

    /// <summary>The files that are an assembly's words: the file named, and for a partial type the files beside it, <c>KafkaEngineText.*.cs</c>.</summary>
    private static IEnumerable<string> WordsFiles(string folder, string words)
    {
        string path = RepositoryRoot.Combine([.. folder.Split('/'), .. words.Split('/')]);
        string directory = Path.GetDirectoryName(path)!;
        string stem = Path.GetFileNameWithoutExtension(path);

        return [path, .. Directory.EnumerateFiles(directory, stem + ".*.cs", SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal)];
    }

    private static bool IsWordsFile(string relative, string folder, string words)
    {
        string path = folder + "/" + words;
        string directory = path[..(path.LastIndexOf('/') + 1)];
        string stem = path[directory.Length..^".cs".Length];

        return relative == path
            || (relative.StartsWith(directory + stem + ".", StringComparison.Ordinal) && relative.EndsWith(".cs", StringComparison.Ordinal) && !relative[directory.Length..].Contains('/', StringComparison.Ordinal));
    }

    private static int LineOf(string source, int index) => source.AsSpan(0, index).Count('\n') + 1;

    private static bool IsBuildOutput(string path) =>
        path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
        || path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}
