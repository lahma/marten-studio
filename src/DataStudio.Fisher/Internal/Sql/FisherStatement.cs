using System.Text;

using Microsoft.Data.Sqlite;

namespace DataStudio.Fisher.Internal.Sql;

/// <summary>
/// One read, ready to run: its text and its parameters, named <c>$p0</c>, <c>$p1</c>, ... Every value a visitor could shape is a parameter; the text holds identifiers (quoted by
/// <see cref="FisherSqlText.Quote" />) and constants only (hard rule 4).
/// </summary>
/// <param name="Text">The statement.</param>
/// <param name="Parameters">The parameters, in the order they were added.</param>
internal sealed record FisherStatement(string Text, IReadOnlyList<KeyValuePair<string, object>> Parameters)
{
    /// <summary>Builds the command on <paramref name="connection" />, which the caller opened and guards.</summary>
    internal SqliteCommand CreateCommand(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        SqliteCommand command = connection.CreateCommand();
        command.CommandText = Text;

        foreach (KeyValuePair<string, object> parameter in Parameters)
        {
            command.Parameters.Add(new SqliteParameter(parameter.Key, parameter.Value));
        }

        return command;
    }
}

/// <summary>Writes a <see cref="FisherStatement" />: text from constants and quoted identifiers, and each value as the next parameter.</summary>
internal sealed class FisherStatementWriter
{
    private readonly StringBuilder text = new();
    private readonly List<KeyValuePair<string, object>> parameters = [];

    /// <summary>Appends constant text.</summary>
    public FisherStatementWriter Append(string constant)
    {
        text.Append(constant);
        return this;
    }

    /// <summary>Appends constant text and a line break.</summary>
    public FisherStatementWriter Line(string constant)
    {
        text.Append(constant).Append('\n');
        return this;
    }

    /// <summary>Appends an identifier, quoted.</summary>
    public FisherStatementWriter Identifier(string name)
    {
        text.Append(FisherSqlText.Quote(name));
        return this;
    }

    /// <summary>Appends <c>alias.column</c>, both quoted - or the column alone when <paramref name="alias" /> is <see langword="null" />.</summary>
    public FisherStatementWriter Column(string? alias, string column)
    {
        if (alias is not null)
        {
            text.Append(FisherSqlText.Quote(alias)).Append('.');
        }

        text.Append(FisherSqlText.Quote(column));
        return this;
    }

    /// <summary>Appends a parameter holding <paramref name="value" /> as Fisher stores it (<see cref="FisherSqlText.Bind" />).</summary>
    public FisherStatementWriter Value(object value)
    {
        string name = "$p" + parameters.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        parameters.Add(new KeyValuePair<string, object>(name, FisherSqlText.Bind(value)));
        text.Append(name);
        return this;
    }

    /// <summary>The statement.</summary>
    public FisherStatement Build() => new(text.ToString(), parameters.ToArray());
}
