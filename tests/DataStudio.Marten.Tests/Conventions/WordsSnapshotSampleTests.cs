using System.Globalization;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The snapshot gives each parameter of a words method a sample of its own, so that a sentence that swaps, repeats or drops an argument shows it in its
/// baseline: with one sample a type, <c>"sample"</c> and <c>"sample"</c> read the same either way round.
/// </summary>
public class WordsSnapshotSampleTests
{
    [Fact]
    public void Two_strings_two_ints_and_two_time_spans_each_show_their_own_sample_in_order()
    {
        string snapshot = WordsSnapshot.OfStatic(typeof(InOrder));

        snapshot.Should().Contain("[Strings(\"<first>\", \"<second>\")]\n<first> then <second>\n");
        snapshot.Should().Contain("[Ints(3, 5)]\n3 then 5\n");
        snapshot.Should().Contain("[Spans(01:30:00, 00:00:45)]\n5400 then 45\n");
        snapshot.Should().Contain("[Dates(11/02/2026 06:00:00 +00:00, 11/02/2026 07:30:00 +00:00)]\n06:00 then 07:30\n");
        snapshot.Should().Contain("[Mixed(\"<label>\", 3, 1234, 5)]\n<label> 3 1234 5\n", "an int is told apart by its position among the ints, a long by its own");
        snapshot.Should().Contain("[Lists([\"<names> 1\", \"<names> 2\"])]\n<names> 1, <names> 2\n");
    }

    [Fact]
    public void A_method_that_swaps_its_arguments_has_a_baseline_line_that_differs_from_the_one_that_does_not()
    {
        string inOrder = LineOf(WordsSnapshot.OfStatic(typeof(InOrder)), "Strings");
        string swapped = LineOf(WordsSnapshot.OfStatic(typeof(Swapped)), "Strings");

        inOrder.Should().Be("<first> then <second>");
        swapped.Should().Be("<second> then <first>");
        swapped.Should().NotBe(inOrder);

        LineOf(WordsSnapshot.OfStatic(typeof(Swapped)), "Ints").Should().Be("5 then 3");
        LineOf(WordsSnapshot.OfStatic(typeof(Repeated)), "Strings").Should().Be("<first> then <first>", "a repeated argument shows as the same placeholder twice");
    }

    [Fact]
    public void A_method_with_more_parameters_of_a_type_than_the_snapshot_has_samples_for_fails_rather_than_repeating_one()
    {
        Action snapshot = () => WordsSnapshot.OfStatic(typeof(TooMany));

        snapshot.Should().Throw<InvalidOperationException>().WithMessage("*more parameters of type Int32*");
    }

    private static string LineOf(string snapshot, string method)
    {
        string[] lines = snapshot.Split('\n');
        int header = Array.FindIndex(lines, x => x.StartsWith("[" + method + "(", StringComparison.Ordinal));

        header.Should().BeGreaterThanOrEqualTo(0, "the snapshot has a line for " + method);

        return lines[header + 1];
    }

    private static string Invariant(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static class InOrder
    {
        public static string Strings(string first, string second) => first + " then " + second;

        public static string Ints(int first, int second) => Invariant(first) + " then " + Invariant(second);

        public static string Spans(TimeSpan first, TimeSpan second) =>
            Invariant((long) first.TotalSeconds) + " then " + Invariant((long) second.TotalSeconds);

        public static string Dates(DateTimeOffset first, DateTimeOffset second) =>
            first.ToString("HH:mm", CultureInfo.InvariantCulture) + " then " + second.ToString("HH:mm", CultureInfo.InvariantCulture);

        public static string Mixed(string label, int count, long size, int other) =>
            label + " " + Invariant(count) + " " + Invariant(size) + " " + Invariant(other);

        public static string Lists(IReadOnlyList<string> names) => string.Join(", ", names);
    }

    private static class Swapped
    {
        public static string Strings(string first, string second) => second + " then " + first;

        public static string Ints(int first, int second) => Invariant(second) + " then " + Invariant(first);
    }

    private static class Repeated
    {
        public static string Strings(string first, string second) => first + " then " + first;
    }

    private static class TooMany
    {
        public static string Ints(int a, int b, int c, int d, int e, int f, int g) => string.Concat(a, b, c, d, e, f, g);
    }
}
