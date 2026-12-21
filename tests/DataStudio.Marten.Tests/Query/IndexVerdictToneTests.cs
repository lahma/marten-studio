using DataStudio.Database.Services.Query;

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

    [Fact]
    public void Every_level_of_a_verdict_has_a_tone_the_stylesheet_declares()
    {
        foreach (IndexVerdictLevel level in Enum.GetValues<IndexVerdictLevel>())
        {
            string tone = IndexVerdictTone.Of(level.ToString().ToLowerInvariant());

            tone.Should().BeOneOf("success", "warning", "danger");
        }
    }
}
