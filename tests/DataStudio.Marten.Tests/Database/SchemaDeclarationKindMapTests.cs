using DataStudio.Marten.Services.Configuration;
using Marten;

using DataStudio.Database.Services.Schema;
using DataStudio.Marten.Services.Schema;

using static DataStudio.Marten.Tests.Database.DatabaseTestStores;

namespace DataStudio.Marten.Tests.Database;

/// <summary>
/// The per-object kind map <c>SchemaDeclarationReader</c> grew for the database browser, still from
/// <c>StoreOptions</c> alone - and the fail-closed entry point beside the forgiving one.
/// </summary>
public class SchemaDeclarationKindMapTests
{
    [Fact]
    public void Every_kind_is_mapped_from_the_options_alone()
    {
        SchemaDeclarations declarations = SchemaDeclarationReader.Read(DefaultStore(), IsVisible);

        declarations.ObjectsFailure.Should().BeNull();

        Kind(declarations, DocumentSchema, "mt_doc_dbcustomer").Should().Be(new StoreDeclaredObject(
            DocumentSchema, "mt_doc_dbcustomer", StoreObjectKind.DocumentTable, "dbcustomer", Visible: true));

        Kind(declarations, DocumentSchema, "mt_doc_dbsecret").Should().Be(new StoreDeclaredObject(
            DocumentSchema, "mt_doc_dbsecret", StoreObjectKind.DocumentTable, Alias: null, Visible: false),
            "a hidden type's alias is exactly what it must not show");

        Kind(declarations, EventSchema, "mt_events")!.Kind.Should().Be(StoreObjectKind.EventTable);
        Kind(declarations, EventSchema, "mt_streams")!.Kind.Should().Be(StoreObjectKind.EventTable);
        Kind(declarations, EventSchema, "mt_event_progression")!.Kind.Should().Be(StoreObjectKind.EventTable);
        Kind(declarations, EventSchema, "mt_quick_append_events")!.Kind.Should().Be(StoreObjectKind.Function);

        Kind(declarations, ReportingSchema, "flat_orders")!.Kind.Should().Be(StoreObjectKind.ProjectionOrExtendedTable);
        Kind(declarations, ReportingSchema, "ef_things")!.Kind.Should().Be(StoreObjectKind.ProjectionOrExtendedTable);
        Kind(declarations, ReportingSchema, "ext_touch")!.Kind.Should().Be(StoreObjectKind.Function);
        Kind(declarations, ReportingSchema, "ext_numbers")!.Kind.Should().Be(StoreObjectKind.Sequence);

        Kind(declarations, DocumentSchema, "mt_jsonb_patch")!.Kind.Should().Be(StoreObjectKind.Function);
        Kind(declarations, DocumentSchema, "mt_hilo")!.Kind.Should().Be(StoreObjectKind.Infrastructure);
    }

    /// <summary>
    /// Marten 9.52's projection-floor table (#5740) is the event store's own: an <c>EventTable</c> because its type lives
    /// in Marten's assembly - so the database browser never reads it raw - and a managed table, so the Schema screen and
    /// the table health checks see it through the feature schema they already read. Below 9.52 nothing declares it.
    /// </summary>
    [Fact]
    public void The_projection_floors_table_is_the_event_stores_own_from_9_52()
    {
        SchemaDeclarations declarations = SchemaDeclarationReader.Read(DefaultStore(), IsVisible);
        bool declared = DataStudio.Marten.Services.Configuration.MartenRuntime.Current
            .VersionOf(DataStudio.StoreKit.Services.Configuration.RuntimePackage.Marten) >= new Version(9, 52, 0);

        if (!declared)
        {
            Kind(declarations, EventSchema, "mt_event_projection_floors").Should().BeNull("Marten below 9.52 declares no such table");
            return;
        }

        Kind(declarations, EventSchema, "mt_event_projection_floors")!.Kind.Should().Be(StoreObjectKind.EventTable);
        declarations.ManagedTables.Should().Contain(EventSchema + ".mt_event_projection_floors");
    }

    /// <summary>
    /// The feature schemas' <c>Sequence</c> objects, which the Schema screen has never listed, are in the
    /// map now: <c>mt_events_sequence</c> is Marten's.
    /// </summary>
    [Fact]
    public void The_event_stores_sequence_is_in_the_map()
    {
        SchemaDeclarations declarations = SchemaDeclarationReader.Read(DefaultStore(), IsVisible);

        Kind(declarations, EventSchema, "mt_events_sequence")!.Kind.Should().Be(StoreObjectKind.Sequence);
    }

    [Fact]
    public void The_flat_tables_upsert_function_is_declared_too()
    {
        SchemaDeclarations declarations = SchemaDeclarationReader.Read(DefaultStore(), IsVisible);

        declarations.Objects.Keys.Should().Contain(
            x => x.StartsWith(ReportingSchema + ".mt_upsert_flat_orders", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// An <c>ExtendedSchemaObjects</c> table is a managed table - Marten yields the list as a feature of its
    /// own, so an apply migrates it, drop index included (DB-7) - and a sequence is still not a function.
    /// </summary>
    [Fact]
    public void An_extended_table_is_managed_and_a_sequence_is_not_a_function()
    {
        SchemaDeclarations declarations = SchemaDeclarationReader.Read(DefaultStore(), IsVisible);

        declarations.ManagedTables.Should().Contain(ReportingSchema + ".ef_things",
            "an apply migrates ExtendedSchemaObjects like Marten's own tables");
        declarations.Functions.Should().NotContain(ReportingSchema + ".ext_touch");
        declarations.Functions.Should().NotContain(EventSchema + ".mt_events_sequence");
        declarations.ManagedTables.Should().Contain(EventSchema + ".mt_events");
    }

    /// <summary>
    /// XSO: every entry carries the schema and name its key was built from, so nothing has to split a key back
    /// against <see cref="SchemaDeclarations.Schemas" /> - which an <c>ExtendedSchemaObjects</c> object in a
    /// schema of its own is deliberately not in.
    /// </summary>
    [Fact]
    public void Every_entry_carries_the_schema_and_name_its_key_was_built_from()
    {
        SchemaDeclarations declarations = SchemaDeclarationReader.Read(
            DefaultStore(static options => options.Storage.ExtendedSchemaObjects.Add(
                new Weasel.Postgresql.Tables.Table(Name("ext_own", "ext_vacuumed")))),
            IsVisible);

        declarations.Objects.Should().NotBeEmpty().And.OnlyContain(static x => x.Key == x.Value.Key && x.Value.Key == x.Value.Schema + "." + x.Value.Name);

        declarations.Objects["ext_own.ext_vacuumed"].Should().Be(
            new StoreDeclaredObject("ext_own", "ext_vacuumed", StoreObjectKind.ProjectionOrExtendedTable));
        declarations.Objects[EventSchema + ".mt_events"].Should().Be(
            new StoreDeclaredObject(EventSchema, "mt_events", StoreObjectKind.EventTable));

        declarations.Schemas.Should().NotContain("ext_own",
            "Schemas is the store's own schemas (D27): handing Marten a table to manage does not hand every visitor its schema");
        declarations.Schemas.Should().Equal(SchemaDeclarationReader.Read(DefaultStore(), IsVisible).Schemas,
            "an extended object in a schema of its own changes nothing about the list");
        declarations.ManagedTables.Should().Contain("ext_own.ext_vacuumed", "an apply still migrates it");
    }

    [Fact]
    public void The_classification_read_succeeds_with_the_same_map()
    {
        SchemaDeclarationRead read = SchemaDeclarationReader.ReadForClassification(DefaultStore(), IsVisible, DeclarationFailure);

        read.Succeeded.Should().BeTrue(read.Failure);
        read.Failure.Should().BeNull();
        read.Declarations!.Objects.Should().ContainKey(DocumentSchema + ".mt_doc_dbcustomer");
    }

    /// <summary>
    /// Acceptance 4, fail closed: a configuration that throws while it is being read is a failure, never
    /// an empty map - an empty map would call every Marten table "Other".
    /// </summary>
    [Fact]
    public void A_declaration_read_that_throws_fails_closed_rather_than_answering_an_empty_map()
    {
        IReadOnlyStoreOptions options = DefaultStore();

        SchemaDeclarationRead read = SchemaDeclarationReader.ReadForClassification(
            options,
            static _ => throw new InvalidOperationException("the visibility delegate blew up"),
            DeclarationFailure);

        read.Succeeded.Should().BeFalse();
        read.Declarations.Should().BeNull();
        read.Failure.Should().Be("InvalidOperationException", "the reader says an exception in the words its caller chose, never in the exception's own");

        // The forgiving helper the Schema screen uses keeps its own fallback, unchanged.
        SchemaDeclarationReader.SchemaNames(options).Should().Contain(DocumentSchema);
    }

    private static StoreDeclaredObject? Kind(SchemaDeclarations declarations, string schema, string name) =>
        declarations.Objects.GetValueOrDefault(SchemaKey.For(schema, name));
}
