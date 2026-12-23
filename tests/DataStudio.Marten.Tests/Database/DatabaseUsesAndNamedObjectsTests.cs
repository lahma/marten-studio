using DataStudio.Database.Services.Database;

using static DataStudio.Marten.Tests.Database.DatabaseTestStores;

namespace DataStudio.Marten.Tests.Database;

/// <summary>
/// What the gate does with the two kinds and the one answer the kit learned for an engine that has them: packages and exceptions are listed
/// like any other object, an object in "Uses" is named only when its own list would name it, and an engine may keep a relation's rows closed.
/// </summary>
public class DatabaseUsesAndNamedObjectsTests
{
    private static readonly DatabaseGate Open = Gate(capability: true);

    private static readonly DatabaseGate Closed = Gate(capability: false);

    [Fact]
    public void A_dependency_the_visitor_may_not_see_is_counted_and_never_named()
    {
        DatabaseUses uses = DatabaseObjectAssembler.Uses(Open, new CatalogUses(
            new CatalogList<CatalogDependency>(
                [
                    new(DatabaseObjectKind.Table, "legacy", "orders", "id", "trigger orders_audit"),
                    new(DatabaseObjectKind.Table, DocumentSchema, "mt_doc_dbsecret", "data", "view v"),
                    new(DatabaseObjectKind.Package, "tenants", "billing", "charge"),
                ],
                false),
            new CatalogList<CatalogDependency>([new(DatabaseObjectKind.View, "quartz", "v_due", null)], true)));

        uses.Uses.Should().HaveCount(3);
        uses.Uses[0].Should().Be(new DatabaseDependencyInfo(DatabaseObjectKind.Table, "legacy", "orders", "id", "trigger orders_audit", null, true));
        uses.Uses[1].Should().Be(new DatabaseDependencyInfo(DatabaseObjectKind.Table, null, null, null, null, null, false), "a hidden document type's table is not named, and neither is what uses it");
        uses.Uses[2].Should().Be(new DatabaseDependencyInfo(DatabaseObjectKind.Package, null, null, null, null, null, false), "its schema is not one this visitor browses");
        uses.UsedBy.Should().ContainSingle().Which.Name.Should().Be("v_due");
        uses.Truncated.Should().BeTrue("one of the two lists was cut");
    }

    [Fact]
    public void Packages_and_exceptions_are_listed_where_their_schema_is_and_an_exception_s_message_goes_with_its_definition()
    {
        CatalogSnapshot snapshot = CatalogSnapshot.Empty with
        {
            Packages = new CatalogList<CatalogPackage>([new("legacy", "billing", true, "Charges."), new("tenants", "other", false, null)], false),
            Exceptions = new CatalogList<CatalogException>([new("legacy", "no_stock", 7, "Out of stock", null), new("tenants", "hidden", 8, "x", null)], false),
        };

        DatabasePackageSummary package = DatabaseObjectAssembler.Summaries(Open, snapshot, DatabaseObjectCategory.Packages)
            .Should().ContainSingle().Which.Should().BeOfType<DatabasePackageSummary>().Which;
        package.Name.Should().Be("billing");
        package.HasBody.Should().BeTrue();
        package.DefinitionAvailable.Should().BeTrue();

        DatabaseExceptionSummary shown = DatabaseObjectAssembler.Summaries(Open, snapshot, DatabaseObjectCategory.Exceptions)
            .Should().ContainSingle().Which.Should().BeOfType<DatabaseExceptionSummary>().Which;
        (shown.Number, shown.Message).Should().Be((7, "Out of stock"));

        DatabaseObjectAssembler.Summaries(Closed, snapshot, DatabaseObjectCategory.Exceptions)
            .OfType<DatabaseExceptionSummary>()
            .Should().OnlyContain(static x => x.Message == null && !x.DefinitionAvailable, "the message is what the definition says, and it is not shown here");
    }

    [Fact]
    public void A_relation_whose_engine_keeps_its_rows_closed_says_the_engine_s_sentence()
    {
        CatalogRelation relation = new(null, "legacy", "external_orders", DatabaseObjectKind.Table, null, null, false, true, false, true, 0, null, null, false)
        {
            Storage = new RelationStorage(true, false, null, null, false) { RowsRefusal = "These rows are in a file." },
        };

        DatabaseObjectDetail detail = DatabaseObjectAssembler.Detail(Open, new CatalogRelationDetail(
            relation, [], [], [], [], CatalogList<CatalogForeignKey>.Empty, CatalogList<CatalogViewDependency>.Empty));

        detail.Relation!.Rows.Allowed.Should().BeFalse();
        detail.Relation.Rows.Refusal.Should().Be(DatabaseRefusal.NotApplicable);
        detail.Relation.Rows.Reason.Should().Be("These rows are in a file.");
    }

    private static DatabaseGate Gate(bool capability) =>
        new(StoreSchemas(), LiveSchemas(), ["legacy", "quartz"], capability, false, capability ? true : null, Classifier(),
            DataStudio.Marten.Services.MartenText.Instance, DataStudio.Postgres.Services.Database.PostgresEngine.ForRole(), null, readOnlyOption: "MartenOptions.ReadOnly");
}
