using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sources;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>
/// SQLite's five affinity rules as the module states them (<see cref="SqliteAffinity" />), checked against SQLite itself on a real file, and the note the catalog read puts on a column of an
/// ordinary table whose declared type does not name its affinity.
/// </summary>
public sealed class SqliteAffinityTests
{
    [Theory]
    [InlineData("INT", "Integer")]
    [InlineData("BIGINT", "Integer")]
    [InlineData("FLOATING POINT", "Integer")]
    [InlineData("VARCHAR(40)", "Text")]
    [InlineData("NCHAR(5)", "Text")]
    [InlineData("CLOB", "Text")]
    [InlineData("text", "Text")]
    [InlineData("BLOB", "Blob")]
    [InlineData("", "Blob")]
    [InlineData("   ", "Blob")]
    [InlineData(null, "Blob")]
    [InlineData("REAL", "Real")]
    [InlineData("FLOAT", "Real")]
    [InlineData("double   precision", "Real")]
    [InlineData("NUMERIC(12,2)", "Numeric")]
    [InlineData("DECIMAL(10,5)", "Numeric")]
    [InlineData("BOOLEAN", "Numeric")]
    [InlineData("DATE", "Numeric")]
    [InlineData("DATETIME", "Numeric")]
    [InlineData("UUID", "Numeric")]
    [InlineData("JSONB", "Numeric")]
    [InlineData("ANY", "Numeric")]
    [InlineData("STRING", "Numeric")]
    public void The_rules_give_each_declared_type_its_affinity(string? declaredType, string expected) =>
        SqliteAffinity.Of(declaredType).ToString().Should().Be(expected);

    [Fact]
    public void The_rules_agree_with_what_SQLite_stores_in_a_column_of_each_declared_type()
    {
        string[] types =
        [
            "INT", "BIGINT", "FLOATING POINT", "VARCHAR(40)", "NCHAR(5)", "CLOB", "text", "BLOB", "", "REAL", "FLOAT", "double   precision", "NUMERIC(12,2)", "DECIMAL(10,5)", "BOOLEAN",
            "DATE", "DATETIME", "UUID", "JSONB", "ANY", "STRING",
        ];

        using TempFolder folder = new();
        using SqliteConnection connection = new(TestDatabase.HostString(folder.File("affinity.db")));
        connection.Open();

        for (int i = 0; i < types.Length; i++)
        {
            TestDatabase.Execute(connection, "CREATE TABLE c" + i + " (v " + types[i] + ")");
            TestDatabase.Execute(connection, "INSERT INTO c" + i + " VALUES ('5'), (5)");

            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT typeof(v) FROM c" + i + " ORDER BY rowid";

            List<string> stored = [];
            using (SqliteDataReader reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    stored.Add(reader.GetString(0));
                }
            }

            // The text '5' and the integer 5 as the affinity stores them: Integer and Numeric make both an integer, Real a real, Text makes both text, and Blob keeps each as given.
            string[] expected = SqliteAffinity.Of(types[i]) switch
            {
                SqliteColumnAffinity.Integer or SqliteColumnAffinity.Numeric => ["integer", "integer"],
                SqliteColumnAffinity.Real => ["real", "real"],
                SqliteColumnAffinity.Text => ["text", "text"],
                _ => ["text", "integer"],
            };

            stored.Should().Equal(expected, "'5' and 5 declared as '" + types[i] + "' have " + SqliteAffinity.Of(types[i]) + " affinity by the rules");
        }
    }

    [Theory]
    [InlineData("INT")]
    [InlineData("integer")]
    [InlineData("TEXT")]
    [InlineData("REAL")]
    [InlineData("BLOB")]
    [InlineData("NUMERIC")]
    [InlineData("  text  ")]
    public void A_declared_type_that_is_one_of_SQLites_own_names_needs_no_note(string declaredType) =>
        SqliteAffinity.Note(declaredType).Should().BeNull();

    [Fact]
    public void Any_other_declared_type_is_badged_with_its_affinity_and_the_sentence_behind_it()
    {
        ColumnTypeNote? varchar = SqliteAffinity.Note("VARCHAR(40)");
        ColumnTypeNote? untyped = SqliteAffinity.Note(string.Empty);

        varchar.Should().NotBeNull();
        varchar!.Label.Should().Be("TEXT affinity");
        varchar.Title.Should().StartWith("TEXT affinity: the declared type contains CHAR, CLOB or TEXT.").And.Contain("enforces no length");

        untyped.Should().NotBeNull();
        untyped!.Label.Should().Be("BLOB affinity");
    }

    [Fact]
    public async Task The_catalog_badges_the_columns_of_an_ordinary_table_and_no_other_relation()
    {
        using TempFolder folder = new();
        string path = folder.File("catalog.db");

        using (SqliteConnection connection = new(TestDatabase.HostString(path)))
        {
            connection.Open();
            TestDatabase.Execute(connection, "CREATE TABLE t (a VARCHAR(40), b INTEGER, c UUID, d)");
            TestDatabase.Execute(connection, "CREATE TABLE s (a INT, b TEXT, c ANY) STRICT");
            TestDatabase.Execute(connection, "CREATE VIEW v AS SELECT a, c FROM t");
        }

        using ServiceProvider host = SqliteHost.Build();
        SqliteCatalogSource source = new(host.GetRequiredService<IDatabaseSettings>());
        SqliteDatabase database = new("affinity", TestDatabase.HostString(path), null);

        async Task<IReadOnlyDictionary<string, string?>> NotesAsync(string table)
        {
            CatalogRelationDetail detail = await source.ReadRelationAsync(database, "main", table, CancellationToken.None) ?? throw new InvalidOperationException(table);
            return detail.Columns.ToDictionary(static x => x.Name, static x => x.TypeNote?.Label);
        }

        IReadOnlyDictionary<string, string?> t = await NotesAsync("t");
        t["a"].Should().Be("TEXT affinity");
        t["b"].Should().BeNull();
        t["c"].Should().Be("NUMERIC affinity");
        t["d"].Should().Be("BLOB affinity");

        (await NotesAsync("s")).Values.Should().OnlyContain(static x => x == null, "a STRICT table's types are enforced");
        (await NotesAsync("v")).Values.Should().OnlyContain(static x => x == null, "a view's column has the affinity of its expression");
    }
}
