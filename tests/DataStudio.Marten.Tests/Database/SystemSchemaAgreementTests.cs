using DataStudio.Marten.Services;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Postgres;

namespace DataStudio.Marten.Tests.Database;

/// <summary>
/// "Is this one of the engine's own schemas?" has one answer per module (D51): the gate asks the registered engine, a kit page asks the module's descriptor, and for Postgres and for
/// Marten both are the Postgres descriptor's function, so a refusal a page words states the rule the gate applied.
/// </summary>
public class SystemSchemaAgreementTests
{
    [Theory]
    [InlineData("pg_catalog", true)]
    [InlineData("pg_toast", true)]
    [InlineData("pg_temp_3", true)]
    [InlineData("pg_toast_temp_3", true)]
    [InlineData("information_schema", true)]
    [InlineData("public", false)]
    [InlineData("pgx", false)]
    [InlineData("PG_catalog", false)]
    [InlineData("Information_Schema", false)]
    [InlineData("", false)]
    public void The_gates_engine_and_both_descriptors_say_the_same_for_Postgres_and_for_Marten(string schema, bool system)
    {
        PostgresEngine.ForRole().IsSystemSchema(schema).Should().Be(system);
        PostgresDescriptor.Instance.IsSystemSchema(schema).Should().Be(system);
        MartenDescriptor.Instance.IsSystemSchema(schema).Should().Be(system);
    }
}
