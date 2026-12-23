using DataStudio.Marten.Tests.Conventions;
using DataStudio.Wolverine.Services;

namespace DataStudio.Wolverine.Tests.Conventions;

/// <summary>
/// D49 for the Wolverine module: every sentence its words hold, in a baseline of its own, so that a change of wording is read as a diff. A constant is written as it is; a method that builds a
/// sentence from plain values is called with sample values named after their parameters, so that a sentence that swaps or drops an argument shows in the baseline.
/// </summary>
public class WolverineWordsTests
{
    [Fact]
    public void The_Wolverine_modules_words_are_pinned() =>
        Baseline.Verify("Verify/WordsTests_DataStudioWolverine.txt", WordsSnapshot.OfStatic(typeof(WolverineText)));

    [Fact]
    public void No_sentence_of_the_Wolverine_modules_words_says_a_removed_product_name()
    {
        string words = WordsSnapshot.OfStatic(typeof(WolverineText));

        System.Text.RegularExpressions.Regex.Matches(words, @"Marten Studio|Postgres Studio|KStudio").Select(static x => x.Value).Should().BeEmpty();
        words.Should().Contain("[ProductName]").And.Contain("Wolverine");
    }
}
