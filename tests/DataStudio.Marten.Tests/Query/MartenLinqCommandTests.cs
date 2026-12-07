using JasperFx;

using Marten;
using Marten.Services;

using DataStudio.Marten.Services.Query;

using Npgsql;

// StartsWith("A") is the overload Dynamic LINQ produces and Marten translates; the char overload is another method.
#pragma warning disable CA1866

namespace DataStudio.Marten.Tests.Query;

/// <summary>
/// Marten's SQL for a LINQ query, built the way <c>ToCommand</c> builds it but without the table creation
/// <c>ToCommand</c> does - pinned at whatever Marten this run resolved, since the members are internal to Marten.
/// </summary>
/// <remarks>
/// No database anywhere: the store points at a host that does not resolve, so anything that tried to reach Postgres
/// - which is exactly what <c>ToCommand</c>'s <c>EnsureStorageExists</c> does - fails loudly instead of passing.
/// </remarks>
public class MartenLinqCommandTests
{
    [Fact]
    public void The_internal_builder_resolves_at_this_Marten()
    {
        MartenLinqCommand.IsAvailable.Should().BeTrue(
            "IMartenLinqQueryable.BuildLinqParser and LinqQueryParser.BuildDiagnosticCommand exist at every Marten the module supports (10.0.0-rc.6 on, the floor); "
            + "LINQ mode is unconditional (D28), so this fails, and no live LINQ test skips, when they do not");
        DynamicLinqAdapter.Current.Should().NotBeNull("JasperFx's DynamicQuery resolves at every supported Marten (D28)");
    }

    [Fact]
    public void Marten_builds_its_statement_with_no_database()
    {
        using DocumentStore store = LinqTestStore.Create();
        using IDocumentSession session = store.LightweightSession(SessionOptions.ForDatabase(store.Storage.Database));

        MartenLinqStatement statement = MartenLinqCommand.Build(session.Query<LinqOrder>().Where(x => x.Name == "a"), session.TenantId);

        statement.Command.CommandText.Should().Contain(LinqTestStore.Schema + ".mt_doc_linqorder as d");
        statement.Command.CommandText.Should().Contain("d.id").And.Contain("d.data");
        statement.Command.Parameters.Cast<NpgsqlParameter>().Select(static x => x.Value).Should().Contain("a",
            "a value the visitor typed is a parameter, never text in the statement");
        statement.DocumentTypes.Should().Equal(typeof(LinqOrder));
    }

    [Fact]
    public void Marten_binds_the_sessions_tenant_into_its_own_tenant_filter()
    {
        using DocumentStore store = LinqTestStore.Create(static options => options.Schema.For<LinqOrder>().MultiTenanted());
        using IDocumentSession session = store.LightweightSession(SessionOptions.ForDatabase("acme", store.Storage.Database));

        MartenLinqStatement statement = MartenLinqCommand.Build(session.Query<LinqOrder>(), session.TenantId);

        statement.Command.CommandText.Should().Contain("tenant_id");
        statement.Command.Parameters.Cast<NpgsqlParameter>().Select(static x => x.Value).Should().Contain("acme");
    }

    [Fact]
    public void AnyTenant_takes_Marten_off_the_tenant_and_nothing_a_predicate_can_spell_does()
    {
        using DocumentStore store = LinqTestStore.Create(static options => options.Schema.For<LinqOrder>().MultiTenanted());
        using IDocumentSession session = store.LightweightSession(SessionOptions.ForDatabase("acme", store.Storage.Database));

        MartenLinqStatement statement = MartenLinqCommand.Build(session.Query<LinqOrder>().Where(static x => x.AnyTenant()), session.TenantId);

        statement.Command.Parameters.Cast<NpgsqlParameter>().Select(static x => x.Value).Should().NotContain("acme",
            "the studio's own AnyTenant() - applied only when no tenant is in scope - is what lifts the filter");
    }

    /// <summary>
    /// Why the studio does not call <c>ToCommand</c>: on a store that may create its schema, <c>ToCommand</c> reaches for
    /// the database to make sure the table exists - here, a host that does not resolve - where the studio's builder
    /// does not.
    /// </summary>
    [Fact]
    public void ToCommand_reaches_for_the_database_to_create_the_table_and_the_studios_builder_does_not()
    {
        using DocumentStore store = LinqTestStore.Create(static options => options.AutoCreateSchemaObjects = AutoCreate.CreateOrUpdate);
        using IDocumentSession session = store.LightweightSession(SessionOptions.ForDatabase(store.Storage.Database));

        IQueryable<LinqOrder> query = session.Query<LinqOrder>().Where(x => x.Total > 1m);

        Action toCommand = () => query.ToCommand();
        toCommand.Should().Throw<Exception>("EnsureStorageExists opens a connection to run the migration");

        MartenLinqCommand.Build(query, session.TenantId).Command.CommandText.Should().Contain("mt_doc_linqorder");
    }

    [Fact]
    public void Where_ToCommand_creates_nothing_it_builds_the_very_same_statement()
    {
        using DocumentStore store = LinqTestStore.Create(static options => options.AutoCreateSchemaObjects = AutoCreate.None);
        using IDocumentSession session = store.LightweightSession(SessionOptions.ForDatabase(store.Storage.Database));

        IQueryable<LinqOrder> query = session.Query<LinqOrder>()
            .Where(x => x.Name.StartsWith("A") && x.Lines.Any(l => l.Quantity > 5))
            .OrderBy(x => x.Total)
            .Skip(50)
            .Take(51);

        MartenLinqCommand.Build(query, session.TenantId).Command.CommandText.Should().Be(query.ToCommand().CommandText);
    }

    /// <summary>
    /// 1.1: <c>QueryRawEvents()</c> with no argument is the session's own <c>Query&lt;IEvent&gt;()</c>, so Marten builds the
    /// same statement for both - with no database, and reading the one document type the events are.
    /// </summary>
    [Fact]
    public void QueryRawEvents_with_no_argument_builds_the_statement_Query_of_IEvent_builds_with_no_database()
    {
        using DocumentStore store = LinqEventTestSupport.ConjoinedStore();
        using IDocumentSession session = store.LightweightSession(SessionOptions.ForDatabase("acme", store.Storage.Database));

        MartenLinqStatement raw = MartenLinqCommand.Build(
            ((JasperFx.Events.IReadOnlyEventStore) session.Events).QueryRawEvents().Where(static x => x.Version > 1), session.TenantId);
        MartenLinqStatement direct = MartenLinqCommand.Build(session.Query<JasperFx.Events.IEvent>().Where(static x => x.Version > 1), session.TenantId);

        raw.Command.CommandText.Should().Be(direct.Command.CommandText).And.Contain(LinqTestStore.Schema + ".mt_events as d");
        raw.DocumentTypes.Should().Equal(typeof(JasperFx.Events.IEvent));
        raw.Command.Parameters.Cast<NpgsqlParameter>().Select(static x => x.Value).Should().Contain("acme",
            "a conjoined store binds the session's tenant into Marten's own tenant filter");
    }

    [Fact]
    public void A_single_tenanted_event_store_has_no_tenant_term()
    {
        using DocumentStore store = LinqTestStore.Create();
        using IDocumentSession session = store.LightweightSession(SessionOptions.ForDatabase("acme", store.Storage.Database));

        MartenLinqStatement raw = MartenLinqCommand.Build(((JasperFx.Events.IReadOnlyEventStore) session.Events).QueryRawEvents(), session.TenantId);

        raw.Command.CommandText.Should().NotContain("d.tenant_id");
    }

    [Fact]
    public void A_query_another_session_type_made_is_refused()
    {
        Action build = () => MartenLinqCommand.Build(new[] { new LinqOrder() }.AsQueryable(), "*DEFAULT*");

        build.Should().Throw<InvalidOperationException>().WithMessage("*Marten's own session*");
    }
}
