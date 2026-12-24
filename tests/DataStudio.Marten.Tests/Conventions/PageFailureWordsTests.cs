using System.Text.Json;
using System.Text.RegularExpressions;

using DataStudio.Database.Services;
using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services;
using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// No component puts the message of an exception on screen unless it knows whose words they are: what the application's code throws can hold a connection string. It says
/// an exception it did not expect through <c>PageFailures</c>, which names the type and logs the rest, and may use the message only of a type that is the studio's own
/// sentence (<see cref="IStudioSentence" />).
/// </summary>
/// <remarks>
/// A name is judged by its nearest declaration above it, a <c>catch</c> or a parameter of an exception's type, so a message read off anything else (a result, a toast)
/// is nothing to this rule, and neither is one read through a local copy of the exception.
/// </remarks>
public class PageFailureWordsTests
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(5);

    /// <summary>A catch block's variable or a parameter, of a type named as an exception is.</summary>
    private static readonly Regex Declaration = new(
        @"(?:\bcatch\s*\(|[(,])\s*(?:[A-Za-z_][\w.]*\.)?(?<type>\w*Exception)\??\s+(?<name>[A-Za-z_]\w*)\s*[),]",
        RegexOptions.Compiled,
        RegexTimeout);

    /// <summary>The words of a variable: its message or its text, or those of an exception inside it.</summary>
    private static readonly Regex Words = new(
        @"\b(?<name>[A-Za-z_]\w*)[!?]?(?:\.(?:InnerException|GetBaseException\(\))[!?]?)*\.(?:Message\b|ToString\(\))",
        RegexOptions.Compiled,
        RegexTimeout);

    /// <summary>The types a component may quote: every one the studio's code marks as its own sentence, wherever it is declared.</summary>
    private static readonly HashSet<string> Sentences =
    [
        .. new[] { typeof(IStudioSentence), typeof(StudioCapabilityDeniedException), typeof(StudioConnectionsBusyException), typeof(StudioDaemonNotHostedException), typeof(MartenLog) }
            .Select(static x => x.Assembly)
            .Distinct()
            .SelectMany(static x => x.GetTypes())
            .Where(static x => typeof(Exception).IsAssignableFrom(x) && typeof(IStudioSentence).IsAssignableFrom(x))
            .Select(static x => x.Name),
    ];

    /// <summary>The one other: what the parser says of the JSON the visitor is typing, which the editor marks the place of.</summary>
    private static readonly (string File, string Type) Editor = ("src/DataStudio/Components/Json/JsonEditor.razor", nameof(JsonException));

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
    [InlineData("try { } catch (Exception e) when (e is TimeoutException) { error = $\"It failed: {e.Message}\"; }", "Exception")]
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
    public void The_types_a_component_may_quote_are_found_in_every_assembly_that_declares_one()
    {
        Sentences.Should().Contain(
            [
                nameof(StudioSentenceException), nameof(StudioRefusedException), nameof(StudioStoreUnavailableException), nameof(StudioCapabilityDeniedException),
                nameof(StudioConnectionsBusyException), nameof(StudioDaemonNotHostedException), nameof(DocumentQueryRefusedException),
            ]);
        Sentences.Should().NotContain([nameof(Exception), nameof(InvalidOperationException), nameof(KeyNotFoundException)]);
    }

    /// <summary>Every quotation of an exception in <paramref name="source" />: the type its variable was declared with, and the expression.</summary>
    private static IEnumerable<(string Type, string Text)> Quotes(string source)
    {
        // The declarations are read off the code, the quotations with the strings kept, for one can be in an interpolated string. Both passes keep every place.
        Match[] declarations = Declaration.Matches(SourceScanner.StripCommentsAndStrings(source)).ToArray();

        foreach (Match words in Words.Matches(NoSequenceLockingReadsTests.StripComments(source)))
        {
            Match? declared = declarations.LastOrDefault(x => x.Index < words.Index && x.Groups["name"].Value == words.Groups["name"].Value);

            if (declared is not null)
            {
                yield return (declared.Groups["type"].Value, words.Value);
            }
        }
    }

    /// <summary>The Razor files, the C# files beside them, and the kit's read that a page hands its own to, relative to the repository's root.</summary>
    private static string[] ComponentFiles() =>
    [
        .. SourceScanner.ShippedSourceFiles()
            .Select(SourceScanner.Relative)
            .Where(static x => x.EndsWith(".razor", StringComparison.Ordinal) || x.Contains("/Components/", StringComparison.Ordinal) || x.EndsWith("/ScopedRead.cs", StringComparison.Ordinal)),
    ];
}
