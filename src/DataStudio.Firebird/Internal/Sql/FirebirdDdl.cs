using System.Globalization;
using System.Text;

using DataStudio.Firebird.Services.Database;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>What <see cref="FirebirdDdl.Table" /> composes a table from.</summary>
internal sealed record FirebirdTableParts(
    FirebirdRelationCatalogRow Relation,
    IReadOnlyList<FirebirdColumnRow> Columns,
    IReadOnlyList<FirebirdConstraintRow> Constraints,
    IReadOnlyList<FirebirdIndexRow> Indexes,
    IReadOnlyList<FirebirdSegmentRow> Segments,
    IReadOnlyList<FirebirdForeignKeyRow> ForeignKeys);

/// <summary>
/// The statements that declare an object, composed from the catalog in Firebird's syntax: Firebird keeps the source of a body and no text of the object around it.
/// </summary>
/// <remarks>
/// Every name is quoted, so a script declares exactly the names the catalog has. A body is written after a terminator of its own (<c>SET TERM</c>), as <c>isql</c>
/// runs it. A name Firebird made for itself (<c>INTEG_nn</c>, <c>RDB$nn</c>) is left out, so that running the script again makes its own.
/// </remarks>
internal static class FirebirdDdl
{
    /// <summary>A table with its constraints, its foreign keys, its own indexes and its comments.</summary>
    /// <param name="parts">What the catalog keeps of the table.</param>
    /// <param name="serverMajor">The server's major version: what an identity starts at differs.</param>
    /// <param name="databaseCharacterSet">The database's default character set.</param>
    public static string Table(FirebirdTableParts parts, int serverMajor, string? databaseCharacterSet)
    {
        ArgumentNullException.ThrowIfNull(parts);

        FirebirdRelationCatalogRow relation = parts.Relation;
        bool temporary = relation.Type is 4 or 5;
        string table = Quoted(relation.Name);

        List<string> lines = [.. parts.Columns.Select(x => Column(x, serverMajor, databaseCharacterSet))];
        Dictionary<string, FirebirdIndexRow> indexes = parts.Indexes.ToDictionary(static x => x.Name, StringComparer.Ordinal);
        Dictionary<string, string[]> segments = parts.Segments
            .GroupBy(static x => x.Index, StringComparer.Ordinal)
            .ToDictionary(static x => x.Key, static x => x.Select(s => s.Column).ToArray(), StringComparer.Ordinal);

        foreach (FirebirdConstraintRow constraint in parts.Constraints)
        {
            lines.Add(Constraint(constraint, indexes, segments));
        }

        StringBuilder script = new();
        script.Append("CREATE ").Append(temporary ? "GLOBAL TEMPORARY " : string.Empty).Append("TABLE ").Append(table);

        if (relation.ExternalFile is { } file)
        {
            script.Append(" EXTERNAL FILE ").Append(Literal(file.TrimEnd(' ')));
        }

        script.Append(" (\n  ").AppendJoin(",\n  ", lines).Append("\n)");

        if (temporary)
        {
            script.Append(relation.Type == 4 ? " ON COMMIT PRESERVE ROWS" : " ON COMMIT DELETE ROWS");
        }

        // A temporary table's attributes are a list; a table's own stands alone.
        script.Append(temporary && relation.SqlSecurityDefiner is not null ? "," : string.Empty).Append(Security(relation.SqlSecurityDefiner));
        script.Append(";\n");

        foreach (IGrouping<string, FirebirdForeignKeyRow> key in parts.ForeignKeys
                     .Where(x => x.Table == relation.Name)
                     .GroupBy(static x => x.Name, StringComparer.Ordinal))
        {
            FirebirdForeignKeyRow first = key.First();

            script.Append("\nALTER TABLE ").Append(table).Append(" ADD ").Append(Named(key.Key))
                .Append("FOREIGN KEY (").AppendJoin(", ", key.Select(static x => Quoted(x.Column)))
                .Append(") REFERENCES ").Append(Quoted(first.LinkedTable)).Append(" (").AppendJoin(", ", key.Select(static x => Quoted(x.LinkedColumn))).Append(')')
                .Append(Rule(" ON DELETE ", first.DeleteRule))
                .Append(Rule(" ON UPDATE ", first.UpdateRule))
                .Append(Using(key.Key, first.Index, indexes))
                .Append(";\n");
        }

        HashSet<string> constrained = new(parts.Constraints.Select(static x => x.Index).OfType<string>(), StringComparer.Ordinal);

        foreach (FirebirdIndexRow index in parts.Indexes.Where(x => !x.ForForeignKey && !constrained.Contains(x.Name)))
        {
            script.Append('\n').Append(Index(index, relation.Name, segments.GetValueOrDefault(index.Name) ?? [])).Append(";\n");

            if (index.Inactive)
            {
                script.Append("ALTER INDEX ").Append(Quoted(index.Name)).Append(" INACTIVE;\n");
            }

            script.Append(CommentOn("INDEX " + Quoted(index.Name), index.Comment));
        }

        script.Append(CommentOn("TABLE " + table, relation.Comment));

        foreach (FirebirdColumnRow column in parts.Columns)
        {
            script.Append(CommentOn("COLUMN " + table + "." + Quoted(column.Name), column.Comment));
        }

        return script.ToString();
    }

    /// <summary>The declaration of one column: its type or domain, then what it computes, its identity or its default, then what it refuses and how it sorts.</summary>
    public static string Column(FirebirdColumnRow column, int serverMajor, string? databaseCharacterSet)
    {
        ArgumentNullException.ThrowIfNull(column);

        bool domain = FirebirdTypes.IsUserDomain(column.Field);
        StringBuilder line = new();
        line.Append(Quoted(column.Name));

        // A computed column's type may be one the server worked out and no declaration writes: a script that names none gets it again.
        if (domain || column.ComputedSource is null || !IsInferred(column.Type))
        {
            line.Append(' ').Append(domain ? Quoted(column.Field) : FirebirdTypes.Declared(column.Type, databaseCharacterSet));
        }

        if (column.ComputedSource is { } computed)
        {
            string expression = computed.Trim();

            return line.Append(" COMPUTED BY ").Append(expression.StartsWith('(') ? expression : "(" + expression + ")").ToString();
        }

        if (column.Identity is { } identity)
        {
            line.Append(" GENERATED ").Append(identity == 0 ? "ALWAYS" : "BY DEFAULT").Append(" AS IDENTITY").Append(IdentityOptions(column, serverMajor));
        }

        if (column.Default is { Length: > 0 } value)
        {
            line.Append(' ').Append(value.Trim());
        }

        // An identity refuses null by itself, so only a name the user gave its constraint is written.
        string named = column.NotNullConstraint is { } constraint ? Named(constraint) : string.Empty;

        if (column.ColumnNotNull && (column.Identity is null || named.Length > 0))
        {
            line.Append(' ').Append(named).Append("NOT NULL");
        }

        // A column of a type sorts as its type says unless the type's own collation is its character set's; a column of a domain only where it names its own.
        if ((domain ? column.OwnCollation : FirebirdTypes.Collation(column.Type)) is { } collation)
        {
            line.Append(Collate(collation));
        }

        return line.ToString();
    }

    /// <summary>An integer with decimal places that is neither <c>NUMERIC</c> nor <c>DECIMAL</c>: what Firebird 3.0 gives some computed columns.</summary>
    private static bool IsInferred(FirebirdFieldRow type) => type is { Type: 7 or 8 or 16 or 26, SubType: 0, Scale: < 0 };

    /// <summary>An identity's first value and step, where they are not the ones a server gives; only Firebird 4.0 takes a step.</summary>
    private static string IdentityOptions(FirebirdColumnRow column, int serverMajor)
    {
        List<string> options = [];

        if (column.IdentityStart is { } start && start != (serverMajor >= 4 ? 1 : 0))
        {
            options.Add("START WITH " + Invariant(start));
        }

        if (serverMajor >= 4 && column.IdentityIncrement is { } increment && increment != 1)
        {
            options.Add("INCREMENT BY " + Invariant(increment));
        }

        return options.Count == 0 ? string.Empty : " (" + string.Join(' ', options) + ")";
    }

    /// <summary>A primary key, unique or check constraint as a line of its table.</summary>
    private static string Constraint(FirebirdConstraintRow constraint, Dictionary<string, FirebirdIndexRow> indexes, Dictionary<string, string[]> segments)
    {
        if (constraint.Type == "CHECK")
        {
            return Named(constraint.Name) + (constraint.CheckSource?.Trim() ?? "CHECK (/* " + FirebirdWords.SourceRemoved + " */)");
        }

        string columns = constraint.Index is { } name && segments.TryGetValue(name, out string[]? of) ? string.Join(", ", of.Select(Quoted)) : string.Empty;
        string line = Named(constraint.Name) + (constraint.Type == "PRIMARY KEY" ? "PRIMARY KEY (" : "UNIQUE (") + columns + ")";

        return line + Using(constraint.Name, constraint.Index, indexes);
    }

    /// <summary>
    /// What says which index a key or a unique constraint is made on: written where the user gave the index a name the constraint does not give it, or a direction
    /// of its own. An index Firebird named is left to it.
    /// </summary>
    private static string Using(string constraint, string? index, Dictionary<string, FirebirdIndexRow> indexes) =>
        index is not null && !IsGenerated(index) && indexes.TryGetValue(index, out FirebirdIndexRow? backing) && (index != constraint || backing.Descending)
            ? " USING " + (backing.Descending ? "DESCENDING " : string.Empty) + "INDEX " + Quoted(index)
            : string.Empty;

    /// <summary>An index of its own: its direction, its columns or its expression, and its condition.</summary>
    private static string Index(FirebirdIndexRow index, string table, IReadOnlyList<string> columns)
    {
        StringBuilder statement = new("CREATE ");
        statement.Append(index.Unique ? "UNIQUE " : string.Empty).Append(index.Descending ? "DESCENDING " : string.Empty)
            .Append("INDEX ").Append(Quoted(index.Name)).Append(" ON ").Append(Quoted(table));

        if (index.Expression is { } expression)
        {
            string body = expression.Trim();
            statement.Append(" COMPUTED BY ").Append(body.StartsWith('(') ? body : "(" + body + ")");
        }
        else
        {
            statement.Append(" (").AppendJoin(", ", columns.Select(Quoted)).Append(')');
        }

        if (index.Condition is { } condition)
        {
            statement.Append(' ').Append(condition.Trim());
        }

        return statement.ToString();
    }

    /// <summary>The definition of an index, as the object page shows it.</summary>
    public static string IndexDefinition(FirebirdIndexRow index, string table, IReadOnlyList<string> columns) => Index(index, table, columns);

    /// <summary>A view: its columns' names and its query.</summary>
    public static string View(string name, IReadOnlyList<string> columns, string? source, string? comment)
    {
        ArgumentNullException.ThrowIfNull(columns);

        string statement = "CREATE VIEW " + Quoted(name) + " (" + string.Join(", ", columns.Select(Quoted)) + ")\nAS\n" + (source?.Trim() ?? Removed()) + "\n;\n";

        return statement + CommentOn("VIEW " + Quoted(name), comment);
    }

    /// <summary>A trigger, as a statement that declares it or replaces it.</summary>
    public static string Trigger(FirebirdTriggerRow trigger)
    {
        ArgumentNullException.ThrowIfNull(trigger);

        FirebirdTriggerType type = FirebirdTriggerType.Decode(trigger.Type);
        StringBuilder statement = new("CREATE OR ALTER TRIGGER ");
        statement.Append(Quoted(trigger.Name));

        if (trigger.Table is { } table)
        {
            statement.Append(" FOR ").Append(Quoted(table));
        }

        statement.Append('\n').Append(trigger.Inactive ? "INACTIVE " : "ACTIVE ").Append(type.Clause).Append(" POSITION ").Append(Invariant(trigger.Position));
        statement.Append(Security(trigger.SqlSecurityDefiner));

        if (trigger.Engine is { } engine)
        {
            statement.Append('\n').Append(External(engine, trigger.EntryPoint));
        }
        else
        {
            // A trigger's source starts with its AS; a routine's does not.
            statement.Append('\n').Append(trigger.Source?.Trim() ?? "AS BEGIN " + Removed() + " END");
        }

        return Script([statement.ToString()], CommentOn("TRIGGER " + Quoted(trigger.Name), trigger.Comment));
    }

    /// <summary>A procedure.</summary>
    public static string Procedure(FirebirdRoutineCatalogRow routine, IReadOnlyList<FirebirdParameterRow> parameters, string? databaseCharacterSet)
    {
        ArgumentNullException.ThrowIfNull(routine);
        ArgumentNullException.ThrowIfNull(parameters);

        StringBuilder statement = new("CREATE PROCEDURE ");
        statement.Append(Quoted(routine.Name)).Append(List(parameters, FirebirdParameterKind.Input, databaseCharacterSet));

        string outputs = List(parameters, FirebirdParameterKind.Output, databaseCharacterSet);
        if (outputs.Length > 0)
        {
            statement.Append("\nRETURNS").Append(outputs);
        }

        statement.Append(Security(routine.SqlSecurityDefiner));
        statement.Append('\n').Append(Body(routine));

        return Script([statement.ToString()], CommentOn("PROCEDURE " + Quoted(routine.Name), routine.Comment));
    }

    /// <summary>A function: PSQL, one an engine runs, or a legacy one of a library.</summary>
    public static string Function(FirebirdRoutineCatalogRow routine, IReadOnlyList<FirebirdParameterRow> parameters, string? databaseCharacterSet)
    {
        ArgumentNullException.ThrowIfNull(routine);
        ArgumentNullException.ThrowIfNull(parameters);

        FirebirdParameterRow? result = parameters.FirstOrDefault(static x => x.Kind == FirebirdParameterKind.Return);

        if (routine.Module is { } module)
        {
            IEnumerable<string> arguments = parameters
                .Where(static x => x.Kind == FirebirdParameterKind.Input)
                .Select(x => FirebirdTypes.Declared(x.Type, databaseCharacterSet) + (x.Mechanism == 2 ? " BY DESCRIPTOR" : x.Mechanism == 5 ? " NULL" : string.Empty));

            return "DECLARE EXTERNAL FUNCTION " + Quoted(routine.Name) + "\n  " + string.Join(", ", arguments)
                + "\n  RETURNS " + (result is null ? "INTEGER" : FirebirdTypes.Declared(result.Type, databaseCharacterSet)) + (result?.Mechanism == 0 ? " BY VALUE" : string.Empty)
                + "\n  ENTRY_POINT " + Literal(routine.EntryPoint ?? string.Empty) + " MODULE_NAME " + Literal(module) + ";\n";
        }

        StringBuilder statement = new("CREATE FUNCTION ");
        statement.Append(Quoted(routine.Name)).Append(List(parameters, FirebirdParameterKind.Input, databaseCharacterSet));
        statement.Append("\nRETURNS ").Append(result is null ? "INTEGER" : Declaration(result, databaseCharacterSet));
        statement.Append(routine.Deterministic ? " DETERMINISTIC" : string.Empty).Append(Security(routine.SqlSecurityDefiner));
        statement.Append('\n').Append(Body(routine));

        return Script([statement.ToString()], CommentOn("FUNCTION " + Quoted(routine.Name), routine.Comment));
    }

    /// <summary>A package: its header, then its body.</summary>
    public static string Package(FirebirdPackageCatalogRow package)
    {
        ArgumentNullException.ThrowIfNull(package);

        List<string> statements =
        [
            "CREATE PACKAGE " + Quoted(package.Name) + Security(package.SqlSecurityDefiner) + "\nAS\n" + (package.Header?.Trim() ?? "BEGIN " + Removed() + " END"),
        ];

        if (package.HasBody)
        {
            statements.Add("CREATE PACKAGE BODY " + Quoted(package.Name) + "\nAS\n" + (package.Body?.Trim() ?? "BEGIN " + Removed() + " END"));
        }

        return Script(statements, CommentOn("PACKAGE " + Quoted(package.Name), package.Comment));
    }

    /// <summary>An exception with its message.</summary>
    public static string Exception(FirebirdExceptionRow exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return "CREATE EXCEPTION " + Quoted(exception.Name) + " " + Literal(exception.Message ?? string.Empty) + ";\n"
            + CommentOn("EXCEPTION " + Quoted(exception.Name), exception.Comment);
    }

    /// <summary>A sequence with its first value and step.</summary>
    public static string Sequence(FirebirdSequenceRow sequence)
    {
        ArgumentNullException.ThrowIfNull(sequence);

        return "CREATE SEQUENCE " + Quoted(sequence.Name)
            + (sequence.InitialValue is { } start ? " START WITH " + Invariant(start) : string.Empty)
            + (sequence.Increment is { } step ? " INCREMENT BY " + Invariant(step) : string.Empty) + ";\n"
            + CommentOn("SEQUENCE " + Quoted(sequence.Name), sequence.Comment);
    }

    /// <summary>A domain.</summary>
    public static string Domain(FirebirdDomainRow domain, string? databaseCharacterSet)
    {
        ArgumentNullException.ThrowIfNull(domain);

        StringBuilder statement = new("CREATE DOMAIN ");
        statement.Append(Quoted(domain.Name)).Append(" AS ").Append(FirebirdTypes.Declared(domain.Type, databaseCharacterSet));

        if (domain.Default is { Length: > 0 } value)
        {
            statement.Append(' ').Append(value.Trim());
        }

        if (domain.NotNull)
        {
            statement.Append(" NOT NULL");
        }

        if (domain.Check is { Length: > 0 } check)
        {
            statement.Append(' ').Append(check.Trim());
        }

        if (FirebirdTypes.Collation(domain.Type) is { } collation)
        {
            statement.Append(Collate(collation));
        }

        return statement.Append(";\n").Append(CommentOn("DOMAIN " + Quoted(domain.Name), domain.Comment)).ToString();
    }

    /// <summary>A parameter's declaration: its domain, the column it takes its type from, or the type; then what it refuses and its default.</summary>
    public static string Declaration(FirebirdParameterRow parameter, string? databaseCharacterSet)
    {
        ArgumentNullException.ThrowIfNull(parameter);

        StringBuilder text = new();

        if (parameter is { TypeOfColumn: true, Relation: { } relation, Column: { } column })
        {
            text.Append("TYPE OF COLUMN ").Append(Quoted(relation)).Append('.').Append(Quoted(column));
        }
        else if (FirebirdTypes.IsUserDomain(parameter.Field))
        {
            text.Append(parameter.TypeOfColumn ? "TYPE OF " : string.Empty).Append(Quoted(parameter.Field));
        }
        else
        {
            text.Append(FirebirdTypes.Declared(parameter.Type, databaseCharacterSet));
        }

        // A domain carries its own refusal of null; a parameter declared with one says only what it adds.
        bool domain = FirebirdTypes.IsUserDomain(parameter.Field);

        if (domain ? parameter.OwnNotNull : parameter.NotNull)
        {
            text.Append(" NOT NULL");
        }

        // A type taken from a column brings the column's collation, as a domain brings its own.
        if ((domain || parameter.TypeOfColumn ? parameter.OwnCollation : FirebirdTypes.Collation(parameter.Type)) is { } collation)
        {
            text.Append(Collate(collation));
        }

        if (parameter.Default is { Length: > 0 } value)
        {
            text.Append(' ').Append(value.Trim());
        }

        return text.ToString();
    }

    /// <summary>The parameters of one kind, in parentheses, one to a line; nothing where there are none.</summary>
    private static string List(IReadOnlyList<FirebirdParameterRow> parameters, FirebirdParameterKind kind, string? databaseCharacterSet)
    {
        string[] lines =
        [
            .. parameters.Where(x => x.Kind == kind).OrderBy(static x => x.Position)
                .Select(x => Quoted(x.Name) + " " + Declaration(x, databaseCharacterSet)),
        ];

        return lines.Length == 0 ? string.Empty : " (\n  " + string.Join(",\n  ", lines) + "\n)";
    }

    private static string Body(FirebirdRoutineCatalogRow routine) =>
        routine.Engine is { } engine
            ? External(engine, routine.EntryPoint)
            : "AS\n" + (routine.Source?.Trim() ?? "BEGIN " + Removed() + " END");

    private static string External(string engine, string? entryPoint) => "EXTERNAL NAME " + Literal(entryPoint ?? string.Empty) + " ENGINE " + engine;

    private static string Security(bool? definer) => definer switch
    {
        true => "\nSQL SECURITY DEFINER",
        false => "\nSQL SECURITY INVOKER",
        _ => string.Empty,
    };

    private static string Removed() => "/* " + FirebirdWords.SourceRemoved + " */";

    /// <summary>Statements with a body, under a terminator none of them holds, followed by <paramref name="plain" /> ones.</summary>
    private static string Script(IReadOnlyList<string> statements, string plain)
    {
        string terminator = "^";

        while (statements.Any(x => x.Contains(terminator, StringComparison.Ordinal)))
        {
            terminator += "^";
        }

        return "SET TERM " + terminator + " ;\n\n" + string.Concat(statements.Select(x => x + terminator + "\n\n")) + "SET TERM ; " + terminator + "\n" + plain;
    }

    /// <summary>
    /// The comment of an object, as a statement; nothing where it has none. Of a comment longer than the module reads it carries what was read, under a line that
    /// says so.
    /// </summary>
    private static string CommentOn(string target, string? comment)
    {
        if (string.IsNullOrEmpty(comment))
        {
            return string.Empty;
        }

        string said = string.Empty;

        if (CutAt(comment, FirebirdCatalogQueries.CommentLimit) is { } end)
        {
            comment = comment[..end];
            said = "/* " + FirebirdWords.CommentCut(FirebirdCatalogQueries.CommentLimit) + " */\n";
        }

        return said + "COMMENT ON " + target + " IS " + Literal(comment) + ";\n";
    }

    /// <summary>Where <paramref name="text" /> passes <paramref name="characters" /> characters as the server counts them; null where it does not.</summary>
    private static int? CutAt(string text, int characters)
    {
        int read = 0;
        int end = 0;

        foreach (Rune rune in text.EnumerateRunes())
        {
            if (read++ == characters)
            {
                return end;
            }

            end += rune.Utf16SequenceLength;
        }

        return null;
    }

    private static string Collate(string collation) => " COLLATE " + Quoted(collation);

    /// <summary>A constraint's name, where the user gave it one.</summary>
    private static string Named(string name) => IsGenerated(name) ? string.Empty : "CONSTRAINT " + Quoted(name) + " ";

    /// <summary>Whether Firebird made the name itself.</summary>
    private static bool IsGenerated(string name) =>
        name.StartsWith("INTEG_", StringComparison.Ordinal) || name.StartsWith("RDB$", StringComparison.Ordinal);

    /// <summary>A referential rule, where it is not the default.</summary>
    private static string Rule(string clause, string rule) => rule is "RESTRICT" or "NO ACTION" ? string.Empty : clause + rule;

    private static string Quoted(string name) => FirebirdSqlText.Quote(name) ?? "\"\"";

    private static string Literal(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string Invariant(long value) => value.ToString(CultureInfo.InvariantCulture);
}
