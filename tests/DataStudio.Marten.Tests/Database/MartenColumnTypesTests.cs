using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Schema;
using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services;
using DataStudio.Marten.Services.Schema;
using DataStudio.Marten.Tests.Sql;
using DataStudio.Postgres.Services.Database;

using Marten;
using Marten.Schema;
using Marten.Schema.Identity;

namespace DataStudio.Marten.Tests.Database;

/// <summary>
/// CT-3: what the store's configuration says of a column - how Marten fills a document table's id, and that a duplicated field declared with no size has none -
/// read from <c>StoreOptions</c> alone, and carried by <c>SchemaDeclarationReader</c> to the database browser.
/// </summary>
public class MartenColumnTypesTests
{
    private const string Schema = "ct3_notes";

    private static IDocumentType TypeOf<T>(Action<StoreOptions>? configure = null)
    {
        using IDocumentStore store = DocumentStore.For(options =>
        {
            options.Connection(SqlTestStore.Unreachable);
            options.DatabaseSchemaName = Schema;
            options.Schema.For<T>();
            configure?.Invoke(options);
        });

        return store.Options.AllKnownDocumentTypes().Single(x => x.DocumentType == typeof(T));
    }

    [Fact]
    public void A_settable_Guid_id_is_filled_sequentially_by_default()
    {
        IDocumentType type = TypeOf<NoteSequential>();

        type.IdStrategy.Should().BeOfType<SequentialGuidIdGeneration>();

        ColumnTypeNote note = MartenColumnTypes.IdNote(type)!;
        note.Label.Should().Be("sequential").And.Be(MartenColumnTypeText.SequentialIdLabel);
        note.Title.Should().Be(MartenColumnTypeText.SequentialIdTitle);
    }

    [Fact]
    public void A_Guid_id_under_GuidIdGeneration_is_version_4()
    {
        IDocumentType type = TypeOf<NoteRandom>(options => options.Schema.For<NoteRandom>().IdStrategy(new GuidIdGeneration()));

        type.IdStrategy.Should().BeOfType<GuidIdGeneration>();

        ColumnTypeNote note = MartenColumnTypes.IdNote(type)!;
        note.Label.Should().Be("v4");
        note.Title.Should().Be(MartenColumnTypeText.RandomIdTitle);
    }

    [Fact]
    public void A_Guid_id_nobody_can_set_has_no_note_because_Marten_fills_nothing()
    {
        IDocumentType type = TypeOf<NoteAssigned>();

        type.IdStrategy.Should().BeOfType<NoOpIdGeneration>();
        MartenColumnTypes.IdNote(type).Should().BeNull();
    }

    [Fact]
    public void A_string_id_and_an_int_id_have_no_note_and_nor_has_a_type_the_studio_was_not_given()
    {
        MartenColumnTypes.IdNote(TypeOf<NoteString>()).Should().BeNull();
        MartenColumnTypes.IdNote(TypeOf<NoteInt>()).Should().BeNull();
        MartenColumnTypes.IdNote(null).Should().BeNull();
    }

    [Theory]
    [InlineData("varchar", "any length", false)]
    [InlineData("Character Varying", "any length", false)]
    [InlineData("  VARCHAR  ", "any length", false)]
    [InlineData("varchar[]", "any length", true)]
    [InlineData("decimal", "any precision", false)]
    [InlineData("NUMERIC", "any precision", false)]
    [InlineData("numeric[]", "any precision", true)]
    [InlineData("decimal[]", "any precision", true)]
    public void A_declared_type_with_no_size_is_noted(string pgType, string label, bool elements)
    {
        ColumnTypeNote note = MartenColumnTypes.DeclaredTypeNote(pgType)!;

        note.Label.Should().Be(label);

        string expected = (label, elements) switch
        {
            ("any length", false) => PostgresTypeWords.AnyLengthTitle,
            ("any length", true) => PostgresTypeWords.AnyLengthElementsTitle,
            (_, false) => PostgresTypeWords.AnyPrecisionTitle,
            _ => PostgresTypeWords.AnyPrecisionElementsTitle,
        };

        note.Title.Should().Be(expected);
    }

    [Theory]
    [InlineData("varchar(100)")]
    [InlineData("numeric(10,2)")]
    [InlineData("uuid")]
    [InlineData("jsonb")]
    [InlineData("")]
    [InlineData(null)]
    public void A_declared_size_or_any_other_type_has_no_note(string? pgType) =>
        MartenColumnTypes.DeclaredTypeNote(pgType).Should().BeNull();

    /// <summary>The metadata panel spells an id column's type as the catalog does, for every type the studio binds an id for.</summary>
    [Theory]
    [InlineData("Uuid", "uuid")]
    [InlineData("Int4", "integer")]
    [InlineData("Int8", "bigint")]
    [InlineData("Text", "text")]
    [InlineData("Varchar", "character varying")]
    [InlineData("Unknown", null)]
    public void An_id_columns_type_is_spelled_as_the_catalog_spells_it(string type, string? spelling) =>
        DocumentIdColumnTypes.Spelling(Enum.Parse<DocumentIdColumnType>(type)).Should().Be(spelling);

    [Fact]
    public void The_declarations_carry_the_id_note_of_each_visible_document_table_and_none_for_a_hidden_one()
    {
        IDocumentStore store = DocumentStore.For(options =>
        {
            options.Connection(SqlTestStore.Unreachable);
            options.DatabaseSchemaName = Schema;
            options.Schema.For<NoteSequential>();
            options.Schema.For<NoteRandom>().IdStrategy(new GuidIdGeneration());
            options.Schema.For<NoteHidden>();
            options.Schema.For<NoteString>();
        });

        SchemaDeclarations declarations = SchemaDeclarationReader.Read(store.Options, static type => type != typeof(NoteHidden));

        declarations.ColumnNotes.Should().HaveCount(2);
        string TableOf<T>() => store.Options.FindOrResolveDocumentType(typeof(T)).TableName.Name;

        declarations.ColumnNotes[SchemaKey.For(Schema, TableOf<NoteSequential>(), DocumentTableInfo.IdColumn)].Label.Should().Be("sequential");
        declarations.ColumnNotes[SchemaKey.For(Schema, TableOf<NoteRandom>(), DocumentTableInfo.IdColumn)].Label.Should().Be("v4");
        declarations.ColumnNotes.Keys.Should().NotContain(key => key.Contains("notehidden", StringComparison.OrdinalIgnoreCase));
    }

    public class NoteSequential
    {
        public Guid Id { get; set; }
    }

    public class NoteRandom
    {
        public Guid Id { get; set; }
    }

    public class NoteHidden
    {
        public Guid Id { get; set; }
    }

    public class NoteAssigned
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    public class NoteString
    {
        public string Id { get; set; } = string.Empty;
    }

    public class NoteInt
    {
        public int Id { get; set; }
    }
}
