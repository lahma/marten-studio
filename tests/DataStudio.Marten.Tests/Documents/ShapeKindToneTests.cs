using System.Text.RegularExpressions;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Marten.Tests.Documents;

/// <summary>The tone of the chip family that a shape finding's kind is drawn in (task mczr): the tones the stylesheet kept for <c>ms-shape-kind-*</c> before the badge became a chip.</summary>
public class ShapeKindToneTests
{
    /// <summary>A failure is a loss: every kind is danger.</summary>
    [Fact]
    public void Every_kind_of_failure_is_danger()
    {
        foreach (ShapeFailureKind kind in Enum.GetValues<ShapeFailureKind>())
        {
            ShapeKindTone.Of(kind).Should().Be("danger", kind + " is a failure to read or write");
        }
    }

    /// <summary>A member that was dropped, nulled, retyped or rewritten is a warning; one that was respelled or defaulted is information.</summary>
    [Theory]
    [InlineData("Dropped", "warning")]
    [InlineData("Nulled", "warning")]
    [InlineData("Retyped", "warning")]
    [InlineData("Rewritten", "warning")]
    [InlineData("Respelled", "info")]
    [InlineData("Defaulted", "info")]
    public void A_members_kind_is_drawn_in_its_tone(string kind, string tone)
    {
        ShapeKindTone.Of(Enum.Parse<ShapeMemberKind>(kind)).Should().Be(tone);
    }

    /// <summary>The tone word is the end of a class the markup builds, so each one is a tone the stylesheet declares.</summary>
    [Fact]
    public void Every_kind_has_a_tone_the_stylesheet_declares()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        string[] tones = [.. Enum.GetValues<ShapeFailureKind>().Select(static x => ShapeKindTone.Of(x)), .. Enum.GetValues<ShapeMemberKind>().Select(static x => ShapeKindTone.Of(x))];

        foreach (string tone in tones.Distinct(StringComparer.Ordinal))
        {
            Regex.IsMatch(css, @"(?m)^\.ms-chip-" + Regex.Escape(tone) + @"\s*\{", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().BeTrue("ms-chip-" + tone + " is declared");
        }
    }
}
