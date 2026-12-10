using System.Text.RegularExpressions;

using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Query;
using DataStudio.Postgres.Services.Sources;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Database.Services.Query;

namespace DataStudio.Marten.Services.Health.Checks;

/// <summary>
/// The Marten module's <see cref="IHealthPlanAdvisor" />: what a sequential scan of a document table filters on - a duplicated
/// column, a JSON path whose keys are literals, a containment test - judged by the Query page's own index advisor
/// (<see cref="IndexAdvisor" />) against the indexes the sweep read.
/// </summary>
/// <remarks>
/// Pure: the document type is the one the Marten module described the table with (<see cref="MartenTables.Table" />), and the
/// filter is the plan's deparsed text. A table that is not a visible document type's is not one it advises on.
/// </remarks>
internal sealed partial class MartenStatementPlanAdvisor : IHealthPlanAdvisor
{
    /// <summary>The one instance: it holds nothing.</summary>
    public static MartenStatementPlanAdvisor Instance { get; } = new();

    /// <inheritdoc />
    public HealthScanAdvice? AdviseSequentialScan(StudioTable table, string? filter, IReadOnlyList<IndexFacts> indexesOnTable)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(indexesOnTable);

        if (table.Kind != StudioTableKind.DocumentTable || table.DocumentType is not { } type)
        {
            return null;
        }

        DocumentTableInfo info = DocumentTableInfo.FromDocumentType(type);
        Filter read = FilterOf(filter, info);

        IReadOnlyList<StoreIndex> onTable = [.. indexesOnTable.Select(static x => new StoreIndex(x.Row.Name, x.Row.Definition))];
        bool testsTenantId = info.TenancyStyle == JasperFx.MultiTenancy.TenancyStyle.Conjoined && JsonIndexExpression.TestsTenantId(filter);
        List<HealthIndexVerdict> verdicts = [];

        for (int i = 0; i < read.Members.Count; i++)
        {
            (string subject, DocumentPredicate predicate) = read.Members[i];

            // A use of the JSON is judged by the expression the filter compares; a duplicated column by its name, as the Query page does.
            IndexVerdict verdict = read.Operands[i] is { } operand
                ? IndexAdvisor.EvaluateOperand(info, onTable, operand, filter, testsTenantId)
                : predicate is DocumentPredicate.FieldCompare byName && info.FindDuplicated(byName.Path) is { } column
                    ? IndexAdvisor.EvaluateDuplicatedColumn(info, onTable, column, testsTenantId)
                    : IndexAdvisor.Evaluate(info, onTable, predicate, testsTenantId);

            if (verdict.Level != IndexVerdictLevel.Green && verdict.Suggestion is { } suggestion)
            {
                verdicts.Add(new HealthIndexVerdict(subject, verdict.Reason, suggestion));
            }
        }

        return new HealthScanAdvice([.. read.Members.Select(static x => x.Subject).Distinct(StringComparer.Ordinal)], read.UnnamedMember, verdicts);
    }

    /// <summary>What a whole-table read filters on, as far as its deparsed filter says.</summary>
    /// <param name="Members">Each member it filters on, with the predicate the advisor judges.</param>
    /// <param name="UnnamedMember">Whether it filters on a JSON member whose key is a placeholder.</param>
    internal sealed record Filter(IReadOnlyList<(string Subject, DocumentPredicate Predicate)> Members, bool UnnamedMember)
    {
        /// <summary>
        /// What each of <see cref="Members" /> compares, in the same order: the expression the filter wrote around a use of the JSON, or
        /// <see langword="null" /> for a duplicated column found by its name, which is judged by <see cref="IndexAdvisor.Evaluate(DocumentTableInfo, IReadOnlyList{StoreIndex}, DocumentPredicate, bool, IReadOnlyDictionary{string, SearchMember})" />.
        /// </summary>
        public IReadOnlyList<JsonOperand?> Operands { get; init; } = [];
    }

    /// <summary>
    /// The members <paramref name="filter" /> - a plan's deparsed <c>Filter</c> - reads: each use of the JSON (<see cref="JsonUses" />), a
    /// duplicated column by its name; and whether it reads a JSON member through a placeholder.
    /// </summary>
    internal static Filter FilterOf(string? filter, DocumentTableInfo table)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (string.IsNullOrWhiteSpace(filter))
        {
            return new Filter([], false) { Operands = [] };
        }

        // Postgres parenthesises every operator it deparses; none of the shapes below needs them.
        string flat = filter.Replace('(', ' ').Replace(')', ' ');
        List<(string Subject, DocumentPredicate Predicate)> members = [];
        List<JsonOperand?> operands = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        bool unnamed = false;

        void Add(string subject, DocumentPredicate predicate, JsonOperand? operand)
        {
            if (seen.Add(subject + "\u001f" + predicate.GetType().Name + "\u001f" + operand?.Expression + "\u001f" + operand?.Use))
            {
                members.Add((subject, predicate));
                operands.Add(operand);
            }
        }

        // A placeholder where a key should be names nothing: it is the statement's, not a member.
        foreach (Match match in JsonChain().Matches(flat))
        {
            if (JsonStep().Matches(match.Groups["chain"].Value).Any(static x => x.Groups["key"].Value.StartsWith('$')))
            {
                unnamed = true;
            }
        }

        foreach (Match match in JsonPathOperator().Matches(flat))
        {
            if (!match.Groups["path"].Success)
            {
                unnamed = true;
            }
        }

        foreach (JsonUse use in JsonUses.Read(filter))
        {
            if (use.Operand.Length == 0)
            {
                continue;
            }

            bool whole = use.Path.Count == 0;
            string path = string.Join('.', use.Path);
            bool gin = use.IndexUse is JsonIndexUse.Containment or JsonIndexUse.KeyExists;
            DuplicatedColumnInfo? column = !whole && !gin ? table.FindDuplicated(use.Path) : null;

            string subject = use.IndexUse switch
            {
                JsonIndexUse.Containment when whole => "JSON containment (@>)",
                JsonIndexUse.Containment => path + " containment (@>)",
                JsonIndexUse.KeyExists when whole => "JSON key existence (?)",
                JsonIndexUse.KeyExists => path + " key existence (?)",
                _ when column is not null => path + " (from the JSON, not its duplicated column " + column.ColumnName + ")",
                _ => path,
            };

            DocumentPredicate predicate = use.IndexUse switch
            {
                JsonIndexUse.Containment or JsonIndexUse.KeyExists => new DocumentPredicate.Contains("{}"),
                JsonIndexUse.Prefix or JsonIndexUse.Pattern or JsonIndexUse.UnknownPattern or JsonIndexUse.Negated when use.Operator == JsonOperator.Pattern
                    => new DocumentPredicate.FieldLike(use.Path, string.Empty),
                _ => new DocumentPredicate.FieldCompare(use.Path, ComparisonOperator.Equal, new SearchValue.Text(string.Empty)),
            };

            Add(subject, predicate, new JsonOperand(subject, use.Path, use.OperandText, use.IndexUse, use.Wrapper));
        }

        // A duplicated column by its own name, outside any literal - which is where a JSON key would be.
        string unquoted = Literal().Replace(flat, "''");

        foreach (DuplicatedColumnInfo column in table.DuplicatedColumns)
        {
            if (Regex.IsMatch(
                    unquoted,
                    "(?<![A-Za-z0-9_$])(?:[A-Za-z_][A-Za-z0-9_]*\\.)?" + Regex.Escape(column.ColumnName) + "(?![A-Za-z0-9_$])",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                    TimeSpan.FromSeconds(1)))
            {
                Add(column.MemberPath + " (duplicated column " + column.ColumnName + ")",
                    new DocumentPredicate.FieldCompare(column.MemberPath.Split('.'), ComparisonOperator.Equal, new SearchValue.Text(string.Empty)), null);
            }
        }

        return new Filter(members, unnamed) { Operands = operands };
    }

    /// <summary><c>data -&gt; 'A' -&gt;&gt; 'B'</c>, a key a literal or a placeholder, optionally qualified by an alias.</summary>
    [GeneratedRegex(
        @"(?<![A-Za-z0-9_$])(?:[A-Za-z_][A-Za-z0-9_]*\.)?data(?<chain>(?:\s*->>?\s*(?:'(?:[^']|'')*'|\$[0-9]+)(?:\s*::\s*[a-z]+)?)+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex JsonChain();

    /// <summary>One step of a <see cref="JsonChain" />.</summary>
    [GeneratedRegex(@"->>?\s*(?<key>'(?:[^']|'')*'|\$[0-9]+)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex JsonStep();

    /// <summary><c>data #&gt;&gt; '{A,B}'</c>, or with a placeholder for the path.</summary>
    [GeneratedRegex(
        @"(?<![A-Za-z0-9_$])(?:[A-Za-z_][A-Za-z0-9_]*\.)?data\s*#>>?\s*(?:'\{(?<path>[^}']*)\}'|\$[0-9]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex JsonPathOperator();

    /// <summary>A string literal.</summary>
    [GeneratedRegex("'(?:[^']|'')*'", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Literal();
}
