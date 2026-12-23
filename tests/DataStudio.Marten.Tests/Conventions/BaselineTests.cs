namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// <see cref="Baseline" /> fails on what a baseline is there to catch: every public API, word and golden file of the suites is only as good as this comparison.
/// </summary>
public sealed class BaselineTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("datastudio-baseline-");

    private string BaselinePath => Path.Combine(_folder.FullName, "Words.Of_a_page.txt");

    private string Verified => Path.Combine(_folder.FullName, "Words.Of_a_page.verified.txt");

    private string Received => Path.Combine(_folder.FullName, "Words.Of_a_page.received.txt");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void The_same_text_passes_whatever_its_line_endings_and_removes_an_earlier_received_file()
    {
        File.WriteAllText(Verified, "one\ntwo\n");
        File.WriteAllText(Received, "an earlier failure");

        Baseline.Compare(BaselinePath, "one\r\ntwo\r\n").Should().BeNull();

        File.Exists(Received).Should().BeFalse();
    }

    [Fact]
    public void A_changed_line_fails_with_both_lines_and_the_received_file_is_the_new_baseline()
    {
        File.WriteAllText(Verified, "one\ntwo\nthree\n");

        string? failure = Baseline.Compare(BaselinePath, "one\r\n2 \u00e4\r\nthree\r\n");

        failure.Should().EndWith("\n@@ line 2 @@\n- two\n+ 2 \u00e4\n").And.Contain(Received);
        File.ReadAllBytes(Received).Should().Equal("one\n2 \u00e4\nthree\n"u8.ToArray(), "it is UTF-8 without a byte-order mark, with line feeds");
    }

    [Theory]
    [InlineData("one\n  two\n", "@@ line 2 @@\n- two\n+   two\n")]
    [InlineData("one\ntwo \n", "@@ line 2 @@\n- two\n+ two \n")]
    [InlineData("one\ntwo", "@@ line 3 @@\n- \n")]
    [InlineData("one\n", "@@ line 2 @@\n- two\n")]
    public void A_change_of_whitespace_or_a_missing_end_fails_with_its_line(string text, string changes)
    {
        File.WriteAllText(Verified, "one\ntwo\n");

        Baseline.Compare(BaselinePath, text).Should().EndWith("\n" + changes);
    }

    [Theory]
    [InlineData("one\n")]
    [InlineData("")]
    public void A_text_with_no_baseline_fails_and_leaves_the_file_to_rename(string text)
    {
        Baseline.Compare(BaselinePath, text).Should().StartWith("Words.Of_a_page.verified.txt does not exist.");

        File.ReadAllText(Received).Should().Be(text);
    }
}
