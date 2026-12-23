using System.Text;

namespace DataStudio.Database.Internal.Sql;

/// <summary>
/// The select list of one statement, one item per line, counting ordinals as it goes - and what an item needs added to the <c>from</c> clause, written after the relation.
/// </summary>
/// <param name="sql">The statement being written, which holds nothing but its <c>select</c> yet.</param>
internal sealed class RowSqlSelectList(StringBuilder sql)
{
    private readonly List<string> fromAdditions = [];
    private int count;

    /// <summary>How many additions the <c>from</c> clause has, which is how a dialect numbers the aliases of its own.</summary>
    public int FromAdditionCount => fromAdditions.Count;

    /// <summary>Writes one item and answers its ordinal.</summary>
    /// <param name="expression">The expression.</param>
    public int Add(string expression)
    {
        if (count > 0)
        {
            sql.Append(",\n       ");
        }

        sql.Append(expression);
        return count++;
    }

    /// <summary>Adds a clause to the <c>from</c>, on a line of its own after the relation.</summary>
    /// <param name="clause">The clause, as the dialect writes it: names it quoted itself, and never a value.</param>
    public void AddToFrom(string clause) => fromAdditions.Add(clause);

    /// <summary>Writes the additions to the <c>from</c>, one per line.</summary>
    /// <param name="statement">The statement, its relation already written.</param>
    public void AppendFromAdditions(StringBuilder statement)
    {
        foreach (string clause in fromAdditions)
        {
            statement.Append(clause).Append('\n');
        }
    }
}

/// <summary>The parameters of one statement, named once each.</summary>
internal sealed class RowSqlParameters
{
    private readonly List<RowSqlParameter> all = [];

    /// <summary>Every parameter, in the order it was bound.</summary>
    public IReadOnlyList<RowSqlParameter> All => all;

    /// <summary>Binds a value under a name of its own and answers the text that stands for it.</summary>
    /// <param name="name">The name, without the <c>@</c>.</param>
    /// <param name="kind">What the value is for.</param>
    /// <param name="value">The value.</param>
    /// <exception cref="InvalidOperationException">The name is already bound.</exception>
    public string Add(string name, RowSqlParameterKind kind, object value)
    {
        if (all.Any(x => string.Equals(x.Name, name, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("Parameter @" + name + " is already bound.");
        }

        all.Add(new RowSqlParameter(name, kind, value));
        return "@" + name;
    }

    /// <summary>A parameter shared by every cell that needs it - one cap, however many columns.</summary>
    /// <param name="name">The name, without the <c>@</c>.</param>
    /// <param name="kind">What the value is for.</param>
    /// <param name="value">The value, bound the first time the name is asked for.</param>
    public string Once(string name, RowSqlParameterKind kind, object value)
    {
        if (!all.Any(x => string.Equals(x.Name, name, StringComparison.Ordinal)))
        {
            all.Add(new RowSqlParameter(name, kind, value));
        }

        return "@" + name;
    }
}
