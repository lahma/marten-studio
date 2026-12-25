using System.Data.Common;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;

using Npgsql;

using DataStudio.Database.Services;
using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services;
using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// Nothing puts the message of an exception on screen or in the audit unless it knows whose words they are: what the application's code throws can hold a connection string. A component
/// says an exception it did not expect through <c>PageFailures</c>, a service through <c>StudioHostFailure</c>, <c>PostgresFailure</c> or <c>StudioActionLog.RecordFailure</c>: each names the type,
/// and the event that has the words. Either may use the message of a type that is the studio's own sentence (<see cref="IStudioSentence" />); a service's other places are listed here, with why.
/// </summary>
/// <remarks>
/// A name is judged by its nearest declaration above it (a <c>catch</c>, a parameter, a local or a pattern of an exception's type), narrowed by the <c>when</c> beside it, so a message read
/// off anything else (a result, a toast) is nothing to this rule. A message that is only searched is not quoted.
/// </remarks>
public class PageFailureWordsTests
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(5);

    /// <summary>A variable of a type named as an exception is - a catch block's, a parameter, a local, a pattern's - or one a pattern takes from an exception's inside.</summary>
    private static readonly Regex Declaration = new(
        @"(?:\b(?<type>\w*Exception)\??|\bInnerException:\s*\{\s*\})\s+(?<name>[A-Za-z_]\w*)\s*(?=when\b|in\b|&&|\|\||[=:),;?}])",
        RegexOptions.Compiled,
        RegexTimeout);

    /// <summary>What narrows a declaration: the <c>when</c> of its catch block, its case or its arm.</summary>
    private static readonly Regex Filter = new(
        @"\G\s*\)?\s*when\b(?<filter>[^{;]*?)(?:\{|=>|(?<!:):(?!:))",
        RegexOptions.Compiled,
        RegexTimeout);

    /// <summary>The types a filter's pattern lets through; one after <c>not</c> is not.</summary>
    private static readonly Regex Narrowed = new(@"(?<!\bnot\s)\b(?:[A-Za-z_][\w.:]*[.:])?(?<type>\w*Exception)\b", RegexOptions.Compiled, RegexTimeout);

    /// <summary>The words of a variable: its message or its text, or those of an exception inside it, but not a message that is only searched or compared.</summary>
    private static readonly Regex Words = new(
        @"\b(?<name>[A-Za-z_]\w*)[!?]?(?:\.(?:InnerException|GetBaseException\(\))[!?]?)*\.(?:Message\b(?!\s*(?:==|\.\s*(?:Contains|StartsWith|EndsWith)\s*\())|ToString\(\))",
        RegexOptions.Compiled,
        RegexTimeout);

    /// <summary>A class named as an exception is, or a marker of the studio's, with what it derives from.</summary>
    private static readonly Regex Marked = new(@"\b(?:class\s+(?<name>\w*Exception)|interface\s+(?<name>IStudio\w+))\b(?:\([^)]*\))?\s*:\s*(?<bases>[^{;]*)", RegexOptions.Compiled, RegexTimeout);

    /// <summary>The types that may be quoted: every one the studio's code marks as its own sentence, read from the source because no one suite loads every module.</summary>
    private static readonly HashSet<string> Sentences = ReadSentences();

    /// <summary>The one other: what the parser says of the JSON the visitor is typing, which the editor marks the place of.</summary>
    private static readonly (string File, string Type) Editor = ("src/DataStudio/Components/Json/JsonEditor.razor", nameof(JsonException));

    /// <summary>
    /// The places outside the components that quote an exception that is not the studio's own sentence, each with how often and why its words may be read there. The count is part of it: another
    /// quotation in the same file is a new decision.
    /// </summary>
    private static readonly (string File, string Type, int Count, string Why)[] Deliberate =
    [
        // The rule itself, and the server log it points at.
        ("src/DataStudio.Database.Core/Services/StudioHostFailure.cs", nameof(Exception), 2, "after StudioSentence.Is"),
        ("src/DataStudio.Database/Services/PageFailures.cs", nameof(Exception), 1, "after StudioSentence.Is"),
        ("src/DataStudio.Database/Services/StudioActionLog.cs", nameof(Exception), 2, "after StudioSentence.Is, and the reason of event 9201, which only the server log has"),
        ("src/DataStudio.Database.Core/Services/Sources/StudioSourceRegistry.cs", nameof(Exception), 1, "event 9210"),
        ("src/DataStudio.Marten/Services/MartenStoreRegistry.cs", nameof(Exception), 1, "event 9210"),
        ("src/DataStudio.Fisher/Services/FisherStoreRegistry.cs", nameof(Exception), 1, "event 9210"),

        // A database's or its driver's own words, where the page shows them: the console's to who ran the statement, the others masked by their callers.
        ("src/DataStudio.Postgres.Diagnostics/Services/PostgresFailure.cs", nameof(Exception), 2, "only of Npgsql's exception or the socket's"),
        ("src/DataStudio.Postgres.Diagnostics/Internal/Sql/ReadOnlySqlSession.cs", nameof(DbException), 1, "the statement a visitor ran"),
        ("src/DataStudio.Postgres.Diagnostics/Internal/Sql/ReadOnlySqlSession.cs", nameof(NotSupportedException), 1, "the driver refusing the statement a visitor ran"),
        ("src/DataStudio.Postgres/Services/Database/PostgresEngine.cs", nameof(NpgsqlException), 1, "the connection of the statement a visitor ran"),
        ("src/DataStudio.Postgres/Services/Query/PostgresConsoleEngine.cs", nameof(NpgsqlException), 1, "the connection of the statement a visitor ran"),
        ("src/DataStudio.Postgres/Services/Query/PostgresConsoleEngine.cs", nameof(SocketException), 1, "the connection of the statement a visitor ran"),
        ("src/DataStudio.Postgres/Services/Query/SqlConsoleService.cs", nameof(NpgsqlException), 3, "the connection of the plan a visitor ran, its audit and event 9205"),
        ("src/DataStudio.Postgres/Services/Query/SqlConsoleService.cs", nameof(SocketException), 3, "the connection of the plan a visitor ran, its audit and event 9205"),
        ("src/DataStudio.Marten/Services/Query/LinqQueryService.cs", nameof(NpgsqlException), 1, "the connection of the query a visitor ran, masked"),
        ("src/DataStudio.Marten/Services/Query/LinqQueryService.cs", nameof(SocketException), 1, "the connection of the query a visitor ran, masked"),
        ("src/DataStudio.Sqlite/Services/Database/SqliteRowSource.cs", "SqliteException", 2, "searched for what it says; a sentence of the module's is shown"),
        ("src/DataStudio.Firebird/Services/Database/FirebirdConsoleErrors.cs", "FbException", 1, "the statement a visitor ran"),
        ("src/DataStudio.Firebird/Services/Database/FirebirdRowErrors.cs", "FbException", 1, "the server's words about the row read, under the module's sentence"),
        ("src/DataStudio.Firebird/Services/Database/FirebirdRowErrors.cs", nameof(Exception), 1, "in the arm of the module's own two types"),
        ("src/DataStudio.Firebird/Services/Firebird/FirebirdMeasureService.cs", "FbException", 1, "searched for the privilege it names"),

        // What a visitor typed: the parser's words about JSON, and the serializer's about JSON the document's type cannot hold.
        ("src/DataStudio/Services/Json/CSharpRecordGenerator.cs", nameof(JsonException), 1, "JSON that does not parse"),
        ("src/DataStudio/Services/Json/JsonCanonicalizer.cs", nameof(JsonException), 1, "JSON that does not parse"),
        ("src/DataStudio/Services/Json/JsonModelBuilder.cs", nameof(JsonException), 1, "JSON that does not parse"),
        ("src/DataStudio/Services/Json/JsonPrettyPrinter.cs", nameof(JsonException), 1, "JSON that does not parse"),
        ("src/DataStudio.JasperFx/Services/Query/SearchGrammar.cs", nameof(JsonException), 1, "JSON that does not parse"),
        ("src/DataStudio.JasperFx/Services/Documents/StoreEditPreview.cs", nameof(ArgumentException), 1, "the store refusing the edit"),
        ("src/DataStudio.JasperFx/Services/Documents/StoreEditPreview.cs", nameof(JsonException), 1, "the store refusing the edit"),
        ("src/DataStudio.Marten/Services/Documents/DocumentWriteService.cs", nameof(JsonException), 1, "JSON that does not parse"),
        ("src/DataStudio.Marten/Services/Documents/DocumentWriteService.cs", nameof(Exception), 1, "JSON the document's type cannot hold"),
        ("src/DataStudio.Fisher/Services/Documents/FisherWritePreviews.cs", nameof(JsonException), 1, "JSON that does not parse"),
        ("src/DataStudio.Fisher/Services/Documents/FisherWritePreviews.cs", nameof(Exception), 1, "JSON the document's type cannot hold"),
        ("src/DataStudio.Fisher/Services/Documents/FisherDocumentWriteService.cs", nameof(ArgumentException), 3, "Fisher's writer refusing the edit or the id"),

        // What the page is for: a projection's own exception, Marten's refusal of a query, and what a schema check found.
        ("src/DataStudio.JasperFx/Services/Events/StreamStepDtos.cs", nameof(Exception), 1, "what a projection's Create or Apply threw (docs/security.md)"),
        ("src/DataStudio.Marten/Services/Query/LinqQueryComposer.cs", nameof(Exception), 1, "Marten's own refusal of a shape, by its two types"),
        ("src/DataStudio.Marten/Services/Schema/SchemaDataService.cs", "DatabaseValidationException", 1, "the objects that differ"),
        ("src/DataStudio.Marten/Services/Schema/SchemaDataService.cs", "SchemaMigrationException", 1, "the change that is not an update"),

        ("src/DataStudio.Database/Services/Database/DatabaseObjectAssembler.cs", "CatalogException", 1, "no exception thrown: one a Firebird database declares, whose text is catalog data"),

        // The modules that share no code with the database side have their own sentences.
        ("src/DataStudio.Kafka/Services/KafkaActionLog.cs", "KafkaCapabilityDeniedException", 1, "the Kafka module's own sentence"),
        ("src/DataStudio.Kafka.Dekaf/Wire/DekafScanReader.cs", nameof(Exception), 1, "searched for the partition it names"),
        ("src/DataStudio.Wolverine/Services/WolverineActionLog.cs", "WolverineCapabilityDeniedException", 1, "the Wolverine module's own sentence"),
    ];

    [Fact]
    public void A_service_quotes_only_a_sentence_of_the_studios_or_at_a_place_listed_here()
    {
        string[] files = [.. SourceScanner.ShippedSourceFiles().Select(SourceScanner.Relative).Where(static x => x.EndsWith(".cs", StringComparison.Ordinal)).Except(ComponentFiles())];
        files.Should().HaveCountGreaterThan(500, "scanning nothing would pass for the wrong reason");

        Dictionary<(string File, string Type), int> quotes = files
            .SelectMany(static file => Quotes(File.ReadAllText(RepositoryRoot.Combine(file.Split('/')))).Select(x => (File: file, x.Type)))
            .Where(static x => !Sentences.Contains(x.Type))
            .GroupBy(static x => x)
            .ToDictionary(static x => x.Key, static x => x.Count());

        Dictionary<(string File, string Type), int> listed = Deliberate.ToDictionary(static x => (x.File, x.Type), static x => x.Count);

        string[] offenders =
        [
            .. quotes
                .Where(x => x.Value > listed.GetValueOrDefault(x.Key))
                .Select(static x => $"{x.Key.File}: {x.Value} of {x.Key.Type}")
                .Order(StringComparer.Ordinal),
        ];

        offenders.Should().BeEmpty(
            "the words of an exception that a service did not expect can hold a connection string, and its result and the audit are on a page: say StudioHostFailure.Words, or LoggedWords where no event "
            + "is written, and audit with RecordFailure. A sentence of the studio's own is thrown as a StudioSentenceException. Offenders: " + string.Join("; ", offenders));

        listed.Where(x => x.Value > quotes.GetValueOrDefault(x.Key)).Select(static x => $"{x.Key.File}: {x.Value} of {x.Key.Type}")
            .Should().BeEmpty("a place that no longer quotes is taken off the list");
    }

    [Fact]
    public void A_component_quotes_only_an_exception_that_is_the_studios_own_sentence()
    {
        string[] files = ComponentFiles();
        files.Should().HaveCountGreaterThan(150, "scanning nothing would pass for the wrong reason");
        files.Should().Contain(["src/DataStudio.Database/Services/ScopedRead.cs", "src/DataStudio.Marten/Components/Pages/Query/LinqQueryPanel.razor", Editor.File]);

        List<(string File, string Type, string Text)> quotes =
            [.. files.SelectMany(static file => Quotes(File.ReadAllText(RepositoryRoot.Combine(file.Split('/')))).Select(x => (file, x.Type, x.Text)))];

        quotes.Should().Contain(x => x.Type == nameof(StudioCapabilityDeniedException), "the scan sees the messages a page may say");
        quotes.Should().Contain(x => x.File == Editor.File, "or the exemption is for nothing");

        string[] offenders =
        [
            .. quotes
                .Where(static x => !Sentences.Contains(x.Type) && (x.File, x.Type) != Editor)
                .Select(static x => $"{x.File}: {x.Text} of {x.Type}")
                .Order(StringComparer.Ordinal),
        ];

        offenders.Should().BeEmpty(
            "the words of an exception that a page did not expect can hold a connection string: say Failures.Words(nameof(ThePage), exception), which names its type and logs it. Offenders: "
            + string.Join("; ", offenders));
    }

    /// <summary>The anti-vacuity check: the scan finds each way to quote an exception, and lets through what is not one.</summary>
    [Theory]
    [InlineData("try { } catch (Exception exception) { error = exception.Message; }", "Exception")]
    [InlineData("try { } catch (Exception e) when (e is TimeoutException) { error = $\"It failed: {e.Message}\"; }", "TimeoutException")]
    [InlineData("try { } catch (Exception e) when (e is not OperationCanceledException) { error = e.Message; }", "Exception")]
    [InlineData("try { } catch (Exception e) when (e is TimeoutException || retried) { error = e.Message; }", "Exception")]
    [InlineData("try { } catch (Exception e) when (e is (NpgsqlException and not PostgresException) && open) { error = e.Message; }", "NpgsqlException")]
    [InlineData("try { } catch (KeyNotFoundException e) when (StudioSentence.Is(e)) { error = e.Message; }", "IStudioSentence")]
    [InlineData("try { } catch (KeyNotFoundException e) when (!StudioSentence.Is(e)) { error = e.Message; }", "KeyNotFoundException")]
    [InlineData("string Of(Exception e) => e switch { System.IO.IOException io => io.Message, _ => null };", "IOException")]
    [InlineData("string Of(Exception e) => e switch { KeyNotFoundException gone when StudioSentence.Is(gone) => gone.Message, _ => null };", "IStudioSentence")]
    [InlineData("switch (e) { case IOException io: return io.Message; }", "IOException")]
    [InlineData("return e is IOException io ? io.Message : null;", "IOException")]
    [InlineData("return e is { InnerException: { } inner } ? inner.Message : null;", "Exception")]
    [InlineData("Exception thrown = e.InnerException ?? e; return thrown.Message;", "Exception")]
    [InlineData("try { } catch (Exception e) { busy = e.Message.Contains(\"busy\"); }", null)]
    [InlineData("try { } catch (System.IO.IOException e) { error = e.ToString(); }", "IOException")]
    [InlineData("try { } catch (Exception e) { error = e.InnerException!.Message; }", "Exception")]
    [InlineData("try { } catch (Exception e) { error = e.InnerException?.Message ?? e.GetType().Name; }", "Exception")]
    [InlineData("Task OnPollFailedAsync(Exception exception) { error = exception.Message; }", "Exception")]
    [InlineData("void Show(string title, Exception? problem) { error = problem?.Message; }", "Exception")]
    [InlineData("try { } catch (StudioCapabilityDeniedException e) { } catch (Exception e) { error = e.Message; }", "Exception")]
    [InlineData("try { } catch (StudioCapabilityDeniedException e) { error = e.Message; } catch (Exception e) { }", "StudioCapabilityDeniedException")]
    [InlineData("try { } catch (Exception e) { error = Failures.Words(nameof(Page), e); }", null)]
    [InlineData("try { } catch (Exception e) { error = result.Message; }", null)]
    [InlineData("try { } catch (Exception e) { /* e.Message would tell too much */ }", null)]
    [InlineData("try { } catch (Exception e) { } // e.Message", null)]
    [InlineData("@* catch (Exception e) { error = e.Message; } *@", null)]
    public void The_scan_finds_a_quoted_exception_and_its_type(string source, string? type) =>
        Quotes(source).Select(static x => x.Type).Should().Equal(type is null ? [] : [type]);

    [Fact]
    public void The_types_that_may_be_quoted_are_the_ones_the_studio_marks()
    {
        string[] loaded =
        [
            .. new[] { typeof(IStudioSentence), typeof(StudioCapabilityDeniedException), typeof(StudioConnectionsBusyException), typeof(StudioDaemonNotHostedException), typeof(MartenLog) }
                .Select(static x => x.Assembly)
                .Distinct()
                .SelectMany(static x => x.GetTypes())
                .Where(static x => typeof(Exception).IsAssignableFrom(x) && typeof(IStudioSentence).IsAssignableFrom(x))
                .Select(static x => x.Name),
        ];

        Sentences.Should().Contain(loaded, "the source is read as the compiler reads it");
        Sentences.Should().Contain(["FirebirdModuleException", "FirebirdTriggerBlockedException", "FisherUnfoldableEventException"], "a base's mark is its derived type's, in every module");
        Sentences.Should().Contain(
            [
                nameof(StudioSentenceException), nameof(StudioRefusedException), nameof(StudioStoreUnavailableException), nameof(StudioCapabilityDeniedException),
                nameof(StudioConnectionsBusyException), nameof(StudioDaemonNotHostedException), nameof(DocumentQueryRefusedException),
            ]);
        Sentences.Should().NotContain([nameof(Exception), nameof(InvalidOperationException), nameof(KeyNotFoundException)]);
    }

    [Fact]
    public void A_filter_of_two_types_lets_both_through() =>
        Quotes("try { } catch (Exception e) when (e is ArgumentException or System.Text.Json.JsonException) { error = e.Message; }")
            .Select(static x => x.Type).Should().Equal("ArgumentException", "JsonException");

    /// <summary>
    /// Every quotation of an exception in <paramref name="source" />: the type its variable was declared with, or each its filter lets through (<see cref="IStudioSentence" /> for one asked
    /// whether it is the studio's own), and the expression.
    /// </summary>
    private static IEnumerable<(string Type, string Text)> Quotes(string source)
    {
        // The declarations are read off the code, the quotations with the strings kept, for one can be in an interpolated string. Both passes keep every place.
        string code = SourceScanner.StripCommentsAndStrings(source);
        Match[] declarations = Declaration.Matches(code).ToArray();

        foreach (Match words in Words.Matches(NoSequenceLockingReadsTests.StripComments(source)))
        {
            Match? declared = declarations.LastOrDefault(x => x.Index < words.Index && x.Groups["name"].Value == words.Groups["name"].Value);

            if (declared is null)
            {
                continue;
            }

            foreach (string type in TypesOf(code, declared))
            {
                yield return (type, words.Value);
            }
        }
    }

    private static HashSet<string> ReadSentences()
    {
        (string Name, string[] Bases)[] types =
        [
            .. SourceScanner.ShippedSourceFiles()
                .Select(File.ReadAllText)
                .Where(static x => x.Contains("Exception", StringComparison.Ordinal) || x.Contains("interface IStudio", StringComparison.Ordinal))
                .SelectMany(static x => Marked.Matches(SourceScanner.StripCommentsAndStrings(x)))
                .Select(static x => (x.Groups["name"].Value, Regex.Matches(x.Groups["bases"].Value, @"\w+", RegexOptions.None, RegexTimeout).Select(static y => y.Value).ToArray())),
        ];

        HashSet<string> sentences = [nameof(IStudioSentence)];
        int before;

        do
        {
            // Another round while one finds something: a type may derive from one that was only just found.
            before = sentences.Count;
            sentences.UnionWith(types.Where(x => x.Bases.Any(sentences.Contains)).Select(static x => x.Name).ToArray());
        }
        while (sentences.Count > before);

        return sentences;
    }

    private static string[] TypesOf(string code, Match declared)
    {
        string name = declared.Groups["name"].Value;
        string filter = Filter.Match(code, declared.Index + declared.Length).Groups["filter"].Value;

        if (!filter.Contains("||", StringComparison.Ordinal))
        {
            if (Regex.IsMatch(filter, @"(?<!!)\bStudioSentence\.Is\(" + name + @"\)", RegexOptions.None, RegexTimeout))
            {
                return [nameof(IStudioSentence)];
            }

            string pattern = Regex.Match(filter, @"\b" + name + @"\s+is\s+(?!not\b)(?<pattern>[^&]*)", RegexOptions.None, RegexTimeout).Groups["pattern"].Value;
            string[] narrowed = [.. Narrowed.Matches(pattern).Select(static x => x.Groups["type"].Value)];

            if (narrowed.Length > 0)
            {
                return narrowed;
            }
        }

        return [declared.Groups["type"].Success ? declared.Groups["type"].Value : nameof(Exception)];
    }

    /// <summary>The Razor files, the C# files beside them, and the kit's read that a page hands its own to, relative to the repository's root.</summary>
    private static string[] ComponentFiles() =>
    [
        .. SourceScanner.ShippedSourceFiles()
            .Select(SourceScanner.Relative)
            .Where(static x => x.EndsWith(".razor", StringComparison.Ordinal) || x.Contains("/Components/", StringComparison.Ordinal) || x.EndsWith("/ScopedRead.cs", StringComparison.Ordinal)),
    ];
}
