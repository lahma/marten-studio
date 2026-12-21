using System.Text.RegularExpressions;

using DataStudio.Database.Services.Query;
using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Marten.Tests.Query;

/// <summary>The tone of the chip family that an index verdict's level is drawn in (#207): green is success, amber warning, red danger.</summary>
public class IndexVerdictToneTests
{
    [Theory]
    [InlineData("green", "success")]
    [InlineData("amber", "warning")]
    [InlineData("red", "danger")]
    [InlineData("", "danger")]
    [InlineData(null, "danger")]
    public void A_level_is_drawn_in_its_tone(string? level, string tone)
    {
        IndexVerdictTone.Of(level).Should().Be(tone);
    }

    /// <summary>
    /// Every level a verdict can have is drawn in a tone the chip family declares: the tone word is the end of a class the markup builds (<c>ms-chip-</c> and the word), so a
    /// word the stylesheet has no rule for, or a level this does not know, is a badge with no colour.
    /// </summary>
    [Fact]
    public void Every_level_of_a_verdict_has_a_tone_the_stylesheet_declares()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        foreach (IndexVerdictLevel level in Enum.GetValues<IndexVerdictLevel>())
        {
            string tone = IndexVerdictTone.Of(level.ToString().ToLowerInvariant());

            Regex.IsMatch(css, @"(?m)^\.ms-chip-" + Regex.Escape(tone) + @"\s*\{", RegexOptions.None, TimeSpan.FromSeconds(5))
                .Should().BeTrue("the tone of " + level + " is ms-chip-" + tone + ", which the stylesheet has to declare");
        }
    }

    /// <summary>The three levels are three different tones: a verdict is read by its colour.</summary>
    [Fact]
    public void The_levels_of_a_verdict_are_drawn_in_different_tones()
    {
        IndexVerdictLevel[] levels = [.. Enum.GetValues<IndexVerdictLevel>()];

        levels.Select(static x => IndexVerdictTone.Of(x.ToString().ToLowerInvariant())).Should().OnlyHaveUniqueItems();
    }
}
