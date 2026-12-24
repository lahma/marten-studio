using AngleSharp.Dom;

namespace DataStudio.Marten.Tests.Support;

/// <summary>
/// Whether a table's headings stand where its numbers do. The stylesheet aligns a number cell by its class and a heading only where a rule names the
/// heading's class too (<c>.ms-table thead th.…</c>), so a column is right when its heading carries one of those.
/// </summary>
internal static class NumberHeadings
{
    /// <summary>The classes that stand a heading at the right: the ones the stylesheet's heading rule names.</summary>
    private static readonly string[] HeadingClasses =
    [
        "ms-num", "ms-storage-number", "ms-db-col-number", "ms-stmts-number", "ms-plan-num", "ms-advisor-number",
        "ms-row-kind-number", "ms-query-kind-number", "ms-repl-number", "ms-sessions-io", "ms-table-cell-number",
    ];

    /// <summary>The classes that stand a cell at the right: a heading's, and the one only a cell takes.</summary>
    private static readonly string[] CellClasses = [.. HeadingClasses, "ms-db-cell-number"];

    /// <summary>Fails unless the table's columns of numbers are the ones named, in their order, and every one's heading stands over them.</summary>
    /// <param name="table">The table.</param>
    /// <param name="numbers">The headings of the columns of numbers.</param>
    public static void ShouldStandOverTheNumbers(IElement table, params string[] numbers)
    {
        (IReadOnlyList<string> found, IReadOnlyList<string> left) = Of(table);

        found.Should().Equal(numbers);
        left.Should().BeEmpty("a number column's heading stands over its numbers");
    }

    /// <summary>The headings of the columns whose cells are numbers, and of those the ones that would stand left of them.</summary>
    /// <param name="table">The table.</param>
    public static (IReadOnlyList<string> Numbers, IReadOnlyList<string> Left) Of(IElement table)
    {
        List<IElement> headings = [.. table.QuerySelectorAll("thead > tr:last-child > *")];
        List<List<IElement>> rows =
        [
            .. table.QuerySelectorAll("tbody > tr")
                .Select(static x => x.Children.ToList())
                .Where(x => x.Count == headings.Count),
        ];

        List<string> numbers = [];
        List<string> left = [];

        for (int column = 0; column < headings.Count; column++)
        {
            if (!rows.Any(x => CellClasses.Any(x[column].ClassList.Contains)))
            {
                continue;
            }

            string name = headings[column].TextContent.Trim();
            numbers.Add(name);

            if (!HeadingClasses.Any(headings[column].ClassList.Contains))
            {
                left.Add(name);
            }
        }

        return (numbers, left);
    }
}
