using System.Reflection;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>
/// How the kit writes a schema for a person, both ways: <c>schema.name</c> where the engine has schemas, as this module's does, and the name alone where it has none, so that no page shows the one
/// an address and the catalog's records carry there.
/// </summary>
public class SchemaNamesTests
{
    private static readonly DatabaseText With = SqliteText.Instance;

    private static readonly DatabaseText Without = Schemaless();

    [Fact]
    public void A_name_carries_its_schema_where_the_engine_has_schemas()
    {
        With.HasSchemas.Should().BeTrue("a module that says nothing has schemas");
        With.NameOf("main", "orders").Should().Be("main.orders");
        With.SchemaPrefix("main").Should().Be("main.");
        With.Place("main", "in the schemas you can see").Should().Be("in main");
        With.Place(null, "in the schemas you can see").Should().Be("in the schemas you can see");
        DatabaseObjectAssembler.NotFound("main", "orders", With)
            .Should().Be("There is no object 'main.orders' among the schemas this studio shows you.");
        DatabaseDenials.SchemaDenial("nope", ["main"], With, static _ => false).Should().StartWith("Schema 'nope' is not one");
        With.HostRefusedRead("14").Should().EndWith("its own words are withheld: the schemas they may name could not be checked for you");
    }

    [Fact]
    public void Without_schemas_a_name_stands_alone_and_no_sentence_speaks_of_one()
    {
        Without.NameOf("PUBLIC", "ORDERS").Should().Be("ORDERS");
        Without.SchemaPrefix("PUBLIC").Should().BeEmpty();
        Without.Place("PUBLIC", "in the schemas you can see").Should().Be("in this database");
        Without.Place(null, "in the schemas you can see").Should().Be("in this database");
        DatabaseObjectAssembler.NotFound("PUBLIC", "ORDERS", Without).Should().Be("There is no object 'ORDERS' in this database.");
        DatabaseAccess.Target("PUBLIC", "ORDERS", Without).Should().Be("ORDERS", "the Activity page shows a target");
        DatabaseDenials.SchemaDenial("nope", ["PUBLIC"], Without, static _ => false).Should().Be("There is nothing at this address in this database.");
        Without.ScopeReadRefused("14").Should().EndWith("Its own words are withheld.").And.NotContain("schema");
        Without.RelationshipsReadRefusedWithheld("14").Should().EndWith("Its own words are withheld.").And.NotContain("schema");
    }

    /// <summary>This module's words with the one flag turned: an engine with no schemas differs in nothing else that these members read.</summary>
    private static DatabaseText Schemaless()
    {
        object copy = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(SqliteText.Instance, null)!;
        typeof(DatabaseText).GetProperty(nameof(DatabaseText.HasSchemas), BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(copy, false);

        return (DatabaseText) copy;
    }
}
