using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Schema;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Database;
using DataStudio.Fisher.Tests.Support;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// Which tables of a SQLite file are a Fisher store's (D27), judged against real files Fisher made with the option variety of its schema: what the options declare against what the file holds,
/// under the default schema name and a named one, with a flat table, a full-text index, a left-over document table of a removed type, and a table of the application's own beside them.
/// </summary>
public sealed class FisherClassificationTests
{
    private static FisherObjectClassifier ClassifierOf(ClassifiedFisherFile file)
    {
        FisherStoreShape shape = FisherStoreShapeReader.Read(file.Store);

        return new FisherObjectClassifier([new StoreDeclarations("default", shape.Declarations)], [shape.Prefix]);
    }

    private static DatabaseObjectOwnership Owner(FisherObjectClassifier classifier, (string Type, string Name, string Table) item) =>
        (item.Type == "trigger" ? classifier.ClassifyTrigger("main", item.Table, item.Name) : classifier.ClassifyRelation("main", item.Name))!;

    [Theory]
    [InlineData(null)]
    [InlineData("app")]
    public async Task Every_object_Fisher_made_is_the_stores_and_the_one_the_application_made_is_not(string? schema)
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync(schema);
        FisherObjectClassifier classifier = ClassifierOf(file);
        string p = file.Prefix;

        List<(string Type, string Name, string Table)> objects = file.Objects();

        // The list MAP-P401 §1.1 gives, made by a real store: each object, and who owns it.
        Dictionary<string, DatabaseObjectOwner> expected = new(StringComparer.Ordinal)
        {
            [p + "events"] = DatabaseObjectOwner.StoreEventStore,
            [p + "streams"] = DatabaseObjectOwner.StoreEventStore,
            [p + "doc_customer"] = DatabaseObjectOwner.StoreDocument,
            [p + "doc_shipment"] = DatabaseObjectOwner.StoreDocument,
            [p + "doc_article"] = DatabaseObjectOwner.StoreDocument,
            [p + "doc_animal"] = DatabaseObjectOwner.StoreDocument,
            [p + "doc_counter"] = DatabaseObjectOwner.StoreDocument,
            [p + "doc_booking"] = DatabaseObjectOwner.StoreDocument,
            [p + "event_progression"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "dead_letters"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "event_tag_basket"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "natural_key_booking"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "parked_identities"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "projection_floors"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "event_range_marks"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "rebuild_plan"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "rebuild_queue"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "dcb_tag_version"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "dcb_tag_version_sequence"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "hilo"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "fts_article"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "fts_article_config"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "fts_article_data"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "fts_article_docsize"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "fts_article_idx"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "fts_article_src"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "fts_article_ai"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "fts_article_ad"] = DatabaseObjectOwner.StoreInfrastructure,
            [p + "fts_article_au"] = DatabaseObjectOwner.StoreInfrastructure,
            [file.FlatTable] = DatabaseObjectOwner.StoreProjectionOrExtended,
            [ClassifiedFisherFile.ApplicationTable] = DatabaseObjectOwner.Other,
        };

        string[] names = [.. objects.Select(static x => x.Name)];
        names.Should().Contain(expected.Keys, "the file holds every object the classification is pinned against");

        foreach ((string type, string name, string table) in objects)
        {
            DatabaseObjectOwnership owner = Owner(classifier, (type, name, table));

            if (expected.TryGetValue(name, out DatabaseObjectOwner want))
            {
                owner.Owner.Should().Be(want, name);
            }
            else
            {
                // Whatever else Fisher made (an index's table, a slice index) has the store's prefix and is bookkeeping, never the application's.
                owner.Owner.Should().NotBe(DatabaseObjectOwner.Other, name + " was made by Fisher");
            }
        }

        classifier.ClassifyRelation("main", p + "doc_customer")!.Alias.Should().Be("customer");
        classifier.ClassifyRelation("main", p + "DOC_CUSTOMER")!.Owner.Should().Be(DatabaseObjectOwner.StoreDocument, "SQLite names ignore case");
        classifier.ClassifyRelation("main", file.FlatTable)!.IsStore.Should().BeTrue("a flat table is the store's, though no prefix finds it");
        classifier.ClassifyRelation("main", "sqlite_stat1")!.Owner.Should().Be(DatabaseObjectOwner.Other, "SQLite's own tables are not Fisher's");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("app")]
    public async Task The_declarations_are_the_files_objects_and_nothing_else(string? schema)
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync(schema, leftOver: true);
        FisherStoreShape shape = FisherStoreShapeReader.Read(file.Store);

        string[] declared = [.. shape.Declarations.Objects.Values.Select(static x => x.Name).Order(StringComparer.Ordinal)];
        string[] inFile =
        [
            .. file.Objects().Select(static x => x.Name)
                .Where(x => x != ClassifiedFisherFile.ApplicationTable && !x.Contains("_doc_ghost", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
        ];

        declared.Should().Equal(inFile, "the options declare every table, view and trigger the file holds, and the shadow tables of a full-text index");
        shape.Declarations.Objects.Values.Should().OnlyContain(static x => x.Schema == "main");
        shape.Declarations.Schemas.Should().Equal("main");

        shape.Tables.Select(static x => x.Name).Should().Contain(file.Prefix + "events");
        shape.Tables.Single(x => x.Name == file.Prefix + "doc_shipment").Table.ForeignKeys.Should().ContainSingle(static x => x.LinkedTable!.Name.EndsWith("doc_customer", StringComparison.Ordinal));
        shape.Tables.Single(x => x.Name == file.Prefix + "event_tag_basket").Table.ForeignKeys.Should().ContainSingle(x => x.LinkedTable!.Name == file.Prefix + "events");
        shape.Tables.Single(x => x.Name == file.FlatTable).Kind.Should().Be(StoreObjectKind.ProjectionOrExtendedTable);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("app")]
    public async Task A_document_table_no_configuration_declares_any_more_is_left_over_and_never_read_raw(string? schema)
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync(schema, leftOver: true);
        FisherObjectClassifier classifier = ClassifierOf(file);
        string ghost = file.Prefix + "doc_ghost";

        file.Objects().Select(static x => x.Name).Should().Contain(ghost, "the file still holds it");

        DatabaseObjectOwnership owner = classifier.ClassifyRelation("main", ghost)!;
        owner.Owner.Should().Be(DatabaseObjectOwner.StoreInfrastructure, "it is the store's, whatever the configuration says now");
        owner.RecognisedAs.Should().Be(FisherWords.LeftOverByRemovedType);
        classifier.IsUndeclaredDocumentTable("main", ghost).Should().BeTrue();
        classifier.IsUndeclaredDocumentTable("main", file.Prefix + "doc_customer").Should().BeFalse();
        classifier.DeclaresDocumentTableNamed(file.Prefix + "doc_customer").Should().BeTrue();
        classifier.DeclaresDocumentTableNamed(ghost).Should().BeFalse();
    }

    [Fact]
    public void A_name_with_a_registered_stores_prefix_is_the_stores_and_one_with_nobodys_is_not()
    {
        FisherObjectClassifier alone = new([], []);
        FisherObjectClassifier both = new([], ["reports_fi_"]);

        alone.ClassifyRelation("main", "fi_tenants")!.Owner.Should().Be(DatabaseObjectOwner.StoreInfrastructure, "the tenant registry holds connection strings");
        alone.ClassifyRelation("main", "reports_fi_events")!.Owner.Should().Be(DatabaseObjectOwner.Other, "no registered store has that schema name");
        both.ClassifyRelation("main", "reports_fi_events")!.Owner.Should().Be(DatabaseObjectOwner.StoreInfrastructure);
        both.ClassifyRelation("main", "customers")!.Owner.Should().Be(DatabaseObjectOwner.Other);
        both.ClassifyRelation("main", "wifi_notes")!.Owner.Should().Be(DatabaseObjectOwner.Other, "the prefix is at the start of the name");
        both.ClassifyTrigger("main", "orders", "orders_audit")!.Owner.Should().Be(DatabaseObjectOwner.Other, "a trigger the host put on a table is the host's");
        both.ClassifyRoutine("main", "fi_anything")!.Owner.Should().Be(DatabaseObjectOwner.Other);
        both.ClassifyType("main", "fi_anything").Owner.Should().Be(DatabaseObjectOwner.Other);
        both.MayHideDocumentTypes.Should().BeFalse();
        both.HiddenTables.Should().BeEmpty();
    }
}
